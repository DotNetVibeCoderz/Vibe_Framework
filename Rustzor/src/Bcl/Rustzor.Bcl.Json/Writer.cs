using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;

namespace System.Text.Encodings.Web
{
    /// <summary>Which characters of a JSON string are written as they are.</summary>
    public abstract class JavaScriptEncoder
    {
        // .NET's default escapes everything that could matter inside HTML, and everything past ASCII.
        private sealed class Rule(bool html, bool ascii) : JavaScriptEncoder
        {
            internal override bool Allows(char c)
            {
                if (c < ' ' || c is '"' or '\\' or '\u007f') return false;
                if (html && c is '<' or '>' or '&' or '\'' or '+' or '`') return false;
                if (c < 128) return true;
                return !ascii && c is not ('\u2028' or '\u2029' or '\uFEFF') && !char.IsSurrogate(c);
            }

            internal override bool ShortQuote => !html;
        }

        public static JavaScriptEncoder Default { get; } = new Rule(true, true);
        public static JavaScriptEncoder UnsafeRelaxedJsonEscaping { get; } = new Rule(false, false);

        /// <summary>The ranges are not told apart: any range lets every letter through.</summary>
        public static JavaScriptEncoder Create(params System.Text.Unicode.UnicodeRange[] allowedRanges) => new Rule(true, false);

        internal abstract bool Allows(char c);

        /// <summary>Whether a quote is <c>\"</c> rather than <c>"</c>.</summary>
        internal abstract bool ShortQuote { get; }

        public string Encode(string value)
        {
            var b = new StringBuilder();
            AppendTo(b, value);
            return b.ToString();
        }

        internal void AppendTo(StringBuilder b, string value)
        {
            var from = 0;
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                // Letters, digits and spaces are most of any text.
                if (c is >= 'a' and <= 'z' or ' ' or >= 'A' and <= 'Z' or >= '0' and <= '9' || Allows(c)) continue;
                if (i > from) b.Append(value, from, i - from);
                from = i + 1;
                switch (c)
                {
                    case '\n': b.Append("\\n"); break;
                    case '\r': b.Append("\\r"); break;
                    case '\t': b.Append("\\t"); break;
                    case '\b': b.Append("\\b"); break;
                    case '\f': b.Append("\\f"); break;
                    case '\\': b.Append("\\\\"); break;
                    case '"' when ShortQuote: b.Append("\\\""); break;
                    default: b.Append("\\u").Append(((int)c).ToString("X4")); break;
                }
            }
            if (from == 0) b.Append(value);
            else if (from < value.Length) b.Append(value, from, value.Length - from);
        }
    }
}

namespace System.Text.Unicode
{
    public sealed class UnicodeRange(int firstCodePoint, int length)
    {
        public int FirstCodePoint { get; } = firstCodePoint;
        public int Length { get; } = length;
    }

    public static class UnicodeRanges
    {
        public static UnicodeRange All { get; } = new(0, 0x10000);
        public static UnicodeRange BasicLatin { get; } = new(0, 0x80);
        public static UnicodeRange Latin1Supplement { get; } = new(0x80, 0x80);
        public static UnicodeRange Cyrillic { get; } = new(0x400, 0x100);
        public static UnicodeRange Arabic { get; } = new(0x600, 0x100);
        public static UnicodeRange CjkUnifiedIdeographs { get; } = new(0x4E00, 0x5200);
    }
}

namespace System.Text.Json
{
    public struct JsonWriterOptions
    {
        private bool _spaced;
        private int _size;
        private char _character;

        public bool Indented { get; set; }
        public JavaScriptEncoder? Encoder { get; set; }
        public bool SkipValidation { get; set; }
        public int MaxDepth { get; set; }
        public string? NewLine { get; set; }

        public int IndentSize
        {
            readonly get => _spaced ? _size : 2;
            set
            {
                _spaced = true;
                _size = value;
            }
        }

        public char IndentCharacter { readonly get => _character == '\0' ? ' ' : _character; set => _character = value; }
    }

    public sealed class Utf8JsonWriter : IDisposable, IAsyncDisposable
    {
        private readonly StringBuilder _out = new();
        private readonly Stream? _stream;
        private readonly IBufferWriter<byte>? _buffer;
        private readonly JavaScriptEncoder _encoder;
        private readonly string? _indent;
        private readonly string _newLine = "\n";
        private bool _first = true;
        private bool _named;

        internal Utf8JsonWriter(JsonWriterOptions options)
        {
            Options = options;
            _encoder = options.Encoder ?? JavaScriptEncoder.Default;
            if (!options.Indented) return;
            _indent = new string(options.IndentCharacter, options.IndentSize);
            _newLine = options.NewLine ?? Environment.NewLine;
        }

        public Utf8JsonWriter(Stream utf8Json, JsonWriterOptions options = default) : this(options) => _stream = utf8Json;

        public Utf8JsonWriter(IBufferWriter<byte> bufferWriter, JsonWriterOptions options = default) : this(options) => _buffer = bufferWriter;

        public JsonWriterOptions Options { get; }
        public int CurrentDepth { get; private set; }
        public long BytesCommitted { get; private set; }
        public int BytesPending => Encoding.UTF8.GetByteCount(_out.ToString());

        internal string Text => _out.ToString();

        // What goes before a value or a name.
        private void Separate()
        {
            if (_named)
            {
                _named = false;
                return;
            }
            if (!_first) _out.Append(',');
            _first = false;
            if (_indent is not null && CurrentDepth > 0) Break(CurrentDepth);
        }

        private void Break(int depth)
        {
            _out.Append(_newLine);
            for (var i = 0; i < depth; i++) _out.Append(_indent);
        }

        private void Open(char bracket)
        {
            Separate();
            _out.Append(bracket);
            CurrentDepth++;
            _first = true;
        }

        private void Close(char bracket)
        {
            if (CurrentDepth == 0) throw new InvalidOperationException($"Cannot write the end of an object or an array that was not started ('{bracket}').");
            CurrentDepth--;
            if (_indent is not null && !_first) Break(CurrentDepth);
            _out.Append(bracket);
            _first = false;
        }

        private void Raw(string text)
        {
            Separate();
            _out.Append(text);
        }

        public void WriteStartObject() => Open('{');
        public void WriteEndObject() => Close('}');
        public void WriteStartArray() => Open('[');
        public void WriteEndArray() => Close(']');

        public void WritePropertyName(string propertyName)
        {
            Separate();
            _out.Append('"');
            _encoder.AppendTo(_out, propertyName);
            _out.Append(_indent is null ? "\":" : "\": ");
            _named = true;
        }

        public void WritePropertyName(ReadOnlySpan<char> propertyName) => WritePropertyName(propertyName.ToString());
        public void WritePropertyName(ReadOnlySpan<byte> utf8PropertyName) => WritePropertyName(Encoding.UTF8.GetString(utf8PropertyName.ToArray()));

        public void WriteStringValue(string? value)
        {
            if (value is null)
            {
                WriteNullValue();
                return;
            }
            Separate();
            _out.Append('"');
            _encoder.AppendTo(_out, value);
            _out.Append('"');
        }

        public void WriteStringValue(ReadOnlySpan<char> value) => WriteStringValue(value.ToString());
        public void WriteStringValue(ReadOnlySpan<byte> utf8Value) => WriteStringValue(Encoding.UTF8.GetString(utf8Value.ToArray()));
        public void WriteStringValue(DateTime value) => Raw("\"" + Iso(value) + "\"");
        public void WriteStringValue(DateTimeOffset value) => Raw("\"" + Iso(value.DateTime) + value.ToString("zzz", CultureInfo.InvariantCulture) + "\"");
        public void WriteStringValue(Guid value) => WriteStringValue(value.ToString());
        public void WriteNumberValue(int value) => Raw(value.ToString(CultureInfo.InvariantCulture));
        public void WriteNumberValue(uint value) => Raw(value.ToString(CultureInfo.InvariantCulture));
        public void WriteNumberValue(long value) => Raw(value.ToString(CultureInfo.InvariantCulture));
        public void WriteNumberValue(ulong value) => Raw(value.ToString(CultureInfo.InvariantCulture));
        public void WriteNumberValue(decimal value) => Raw(value.ToString(CultureInfo.InvariantCulture));

        public void WriteNumberValue(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                throw new ArgumentException(".NET number values such as positive and negative infinity cannot be written as valid JSON. To make it work when using 'JsonSerializer', consider specifying 'JsonNumberHandling.AllowNamedFloatingPointLiterals' (see https://learn.microsoft.com/dotnet/api/system.text.json.serialization.jsonnumberhandling).");
            Raw(value.ToString(CultureInfo.InvariantCulture));
        }

        public void WriteNumberValue(float value) => Raw(value.ToString(CultureInfo.InvariantCulture));
        public void WriteBooleanValue(bool value) => Raw(value ? "true" : "false");
        public void WriteNullValue() => Raw("null");
        public void WriteBase64StringValue(ReadOnlySpan<byte> bytes) => WriteStringValue(Convert.ToBase64String(bytes.ToArray()));
        public void WriteRawValue(string json, bool skipInputValidation = false) => Raw(json);

        public void WriteStartObject(string propertyName) { WritePropertyName(propertyName); WriteStartObject(); }
        public void WriteStartArray(string propertyName) { WritePropertyName(propertyName); WriteStartArray(); }
        public void WriteString(string propertyName, string? value) { WritePropertyName(propertyName); WriteStringValue(value); }
        public void WriteString(string propertyName, DateTime value) { WritePropertyName(propertyName); WriteStringValue(value); }
        public void WriteString(string propertyName, DateTimeOffset value) { WritePropertyName(propertyName); WriteStringValue(value); }
        public void WriteString(string propertyName, Guid value) { WritePropertyName(propertyName); WriteStringValue(value); }
        public void WriteNumber(string propertyName, int value) { WritePropertyName(propertyName); WriteNumberValue(value); }
        public void WriteNumber(string propertyName, long value) { WritePropertyName(propertyName); WriteNumberValue(value); }
        public void WriteNumber(string propertyName, double value) { WritePropertyName(propertyName); WriteNumberValue(value); }
        public void WriteNumber(string propertyName, float value) { WritePropertyName(propertyName); WriteNumberValue(value); }
        public void WriteNumber(string propertyName, decimal value) { WritePropertyName(propertyName); WriteNumberValue(value); }
        public void WriteBoolean(string propertyName, bool value) { WritePropertyName(propertyName); WriteBooleanValue(value); }
        public void WriteNull(string propertyName) { WritePropertyName(propertyName); WriteNullValue(); }

        /// <summary>The shortest ISO 8601 form: no fraction when it is zero.</summary>
        internal static string Iso(DateTime value)
        {
            var text = value.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            var fraction = value.Ticks % TimeSpan.TicksPerSecond;
            if (fraction != 0) text += "." + fraction.ToString("D7", CultureInfo.InvariantCulture).TrimEnd('0');
            return value.Kind switch
            {
                DateTimeKind.Utc => text + "Z",
                DateTimeKind.Local => text + new DateTimeOffset(value).ToString("zzz", CultureInfo.InvariantCulture),
                _ => text,
            };
        }

        public void Flush()
        {
            if (_out.Length == 0 || (_stream is null && _buffer is null)) return;
            var bytes = Encoding.UTF8.GetBytes(_out.ToString());
            _out.Clear();
            BytesCommitted += bytes.Length;
            if (_stream is not null) _stream.Write(bytes, 0, bytes.Length);
            else _buffer!.Write(bytes);
        }

        public Task FlushAsync(CancellationToken cancellationToken = default)
        {
            Flush();
            return Task.CompletedTask;
        }

        public void Reset()
        {
            _out.Clear();
            CurrentDepth = 0;
            _first = true;
            _named = false;
        }

        public void Dispose() => Flush();

        public ValueTask DisposeAsync()
        {
            Flush();
            return ValueTask.CompletedTask;
        }
    }
}
