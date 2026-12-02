using System.Buffers;
using System.Globalization;
using System.Text;

namespace System.Text.Json;

public enum JsonTokenType : byte
{
    None = 0, StartObject = 1, EndObject = 2, StartArray = 3, EndArray = 4, PropertyName = 5, Comment = 6,
    String = 7, Number = 8, True = 9, False = 10, Null = 11,
}

public enum JsonCommentHandling : byte
{
    Disallow = 0, Skip = 1, Allow = 2,
}

public struct JsonReaderOptions
{
    public JsonCommentHandling CommentHandling { get; set; }
    public int MaxDepth { get; set; }
    public bool AllowTrailingCommas { get; set; }
    public bool AllowMultipleValues { get; set; }
}

public class JsonException : Exception
{
    private readonly string? _message;

    public JsonException()
    {
    }

    public JsonException(string? message) : base(message) => _message = message;

    public JsonException(string? message, Exception? innerException) : base(message, innerException) => _message = message;

    public JsonException(string? message, string? path, long? lineNumber, long? bytePositionInLine) : this(message, path, lineNumber, bytePositionInLine, null)
    {
    }

    public JsonException(string? message, string? path, long? lineNumber, long? bytePositionInLine, Exception? innerException) : base(message, innerException)
    {
        _message = message;
        Path = path;
        LineNumber = lineNumber;
        BytePositionInLine = bytePositionInLine;
    }

    public string? Path { get; internal set; }
    public long? LineNumber { get; internal set; }
    public long? BytePositionInLine { get; internal set; }

    /// <summary>The serializer names the place once, as the exception leaves it.</summary>
    internal bool Placed;

    /// <summary>Whether the place belongs in the message: not for a converter's own words.</summary>
    internal bool Describes;

    internal string? Words => _message;

    public override string Message =>
        _message is null ? "Exception of type 'System.Text.Json.JsonException' was thrown."
        : !Describes ? _message
        : Placed ? _message + $" Path: {Path} | LineNumber: {LineNumber} | BytePositionInLine: {BytePositionInLine}."
        : LineNumber is null ? _message : _message + $" LineNumber: {LineNumber} | BytePositionInLine: {BytePositionInLine}.";
}

/// <summary>
/// The tokens of a JSON text. The text is a string rather than UTF-8 bytes:
/// strings are what a browser hands over, and IndexOf on one is native code.
/// </summary>
internal sealed class Scanner
{
    internal readonly string Text;
    private readonly bool _comments;
    private readonly bool _trailingCommas;
    private readonly int _maxDepth;

    internal int Position;
    internal JsonTokenType Token;
    internal int Start;
    internal int End;
    internal bool Escaped;
    internal int Depth;

    // For the serializer: where it is, and what it was about to make.
    internal readonly List<string> Path = [];
    internal Type? Wanted;

    // One bool per open container: true for an object.
    private readonly List<bool> _open = [];
    private bool _afterName;
    private bool _afterValue;
    private bool _afterComma;

    internal Scanner(string text, bool comments, bool trailingCommas, int maxDepth)
    {
        Text = text;
        _comments = comments;
        _trailingCommas = trailingCommas;
        _maxDepth = maxDepth <= 0 ? 64 : maxDepth;
        if (text.Length > 0 && text[0] == '\uFEFF') Position = 1;
    }

    internal JsonException Error(string message)
    {
        var line = 0;
        var from = 0;
        while (true)
        {
            var next = Text.IndexOf('\n', from);
            if (next < 0 || next >= Position) break;
            line++;
            from = next + 1;
        }
        return new JsonException(message, null, line, Encoding.UTF8.GetByteCount(Text.Substring(from, Math.Min(Position, Text.Length) - from))) { Describes = true };
    }

    private void SkipSpace()
    {
        var text = Text;
        while (Position < text.Length)
        {
            var c = text[Position];
            if (c is ' ' or '\n' or '\r' or '\t')
            {
                Position++;
            }
            else if (c == '/' && _comments && Position + 1 < text.Length && text[Position + 1] is '/' or '*')
            {
                var block = text[Position + 1] == '*';
                var end = block ? text.IndexOf("*/", Position + 2, StringComparison.Ordinal) : text.IndexOf('\n', Position);
                if (end < 0 && block) throw Error("Expected end of comment, but instead reached end of data.");
                Position = end < 0 ? text.Length : block ? end + 2 : end + 1;
            }
            else
            {
                return;
            }
        }
    }

    internal bool Read()
    {
        SkipSpace();
        if (Position >= Text.Length)
        {
            if (Depth > 0 || _afterName)
                throw Error("Expected depth to be zero at the end of the JSON payload. There is an open JSON object or array that should be closed.");
            if (Token == JsonTokenType.None)
                throw Error("The input does not contain any JSON tokens. Expected the input to start with a valid JSON token, when isFinalBlock is true.");
            return false;
        }
        var c = Text[Position];
        if (Depth == 0 && _afterValue) throw Error($"'{c}' is invalid after a single JSON value. Expected end of data.");
        var inObject = Depth > 0 && _open[Depth - 1];

        if (_afterValue)
        {
            if (c == ',')
            {
                Position++;
                SkipSpace();
                if (Position >= Text.Length) throw Error("Expected a value after a comma, but reached the end of data.");
                c = Text[Position];
                _afterValue = false;
                _afterComma = true;
            }
            else if (c != '}' && c != ']')
            {
                throw Error($"'{c}' is invalid after a value. Expected either ',', '}}', or ']'.");
            }
        }

        Start = Position;
        Escaped = false;
        if (c is '}' or ']')
        {
            if (Depth == 0 || inObject != (c == '}') || _afterName) throw Error($"'{c}' is invalid without a matching open.");
            if (_afterComma && !_trailingCommas)
                throw Error("The JSON " + (inObject ? "object" : "array") + " contains a trailing comma at the end which is not supported in this mode. Change the reader options.");
            Position++;
            Depth--;
            Finish(c == '}' ? JsonTokenType.EndObject : JsonTokenType.EndArray);
            return true;
        }
        _afterComma = false;

        if (inObject && !_afterName)
        {
            if (c != '"') throw Error($"'{c}' is an invalid start of a property name. Expected a '\"'.");
            ReadString();
            SkipSpace();
            if (Position >= Text.Length || Text[Position] != ':')
                throw Error((Position < Text.Length ? $"'{Text[Position]}'" : "The end of data") + " is invalid after a property name. Expected a ':'.");
            Position++;
            Token = JsonTokenType.PropertyName;
            _afterName = true;
            return true;
        }

        switch (c)
        {
            case '{':
            case '[':
                if (Depth >= _maxDepth) throw Error($"The maximum configured depth of {_maxDepth} has been exceeded. Cannot read next JSON {(c == '{' ? "object" : "array")}.");
                Position++;
                if (_open.Count == Depth) _open.Add(c == '{');
                else _open[Depth] = c == '{';
                Depth++;
                _afterName = _afterValue = false;
                Token = c == '{' ? JsonTokenType.StartObject : JsonTokenType.StartArray;
                return true;
            case '"':
                ReadString();
                Finish(JsonTokenType.String);
                return true;
            case 't':
                Literal("true");
                Finish(JsonTokenType.True);
                return true;
            case 'f':
                Literal("false");
                Finish(JsonTokenType.False);
                return true;
            case 'n':
                Literal("null");
                Finish(JsonTokenType.Null);
                return true;
            default:
                if (c != '-' && c is < '0' or > '9') throw Error($"'{c}' is an invalid start of a value.");
                ReadNumber();
                Finish(JsonTokenType.Number);
                return true;
        }
    }

    private void Finish(JsonTokenType token)
    {
        Token = token;
        _afterName = false;
        _afterValue = true;
        _afterComma = false;
    }

    private void Literal(string word)
    {
        if (string.CompareOrdinal(Text, Position, word, 0, word.Length) != 0) throw Error($"'{Text[Position]}' is an invalid start of a value.");
        Position += word.Length;
        End = Position;
    }

    private void ReadString()
    {
        Start = Position + 1;
        var from = Start;
        while (true)
        {
            var quote = Text.IndexOf('"', from);
            if (quote < 0) throw Error("Expected end of string, but instead reached end of data.");
            var slashes = 0;
            while (quote - 1 - slashes >= Start && Text[quote - 1 - slashes] == '\\') slashes++;
            if (slashes > 0) Escaped = true;
            if (slashes % 2 == 0)
            {
                End = quote;
                Position = quote + 1;
                break;
            }
            from = quote + 1;
        }
        if (!Escaped && End > Start) Escaped = Text.IndexOf('\\', Start, End - Start) >= 0;
    }

    private void Digits()
    {
        var first = Position;
        while (Position < Text.Length && Text[Position] is >= '0' and <= '9') Position++;
        if (Position == first) throw Error((Position < Text.Length ? $"'{Text[Position]}'" : "The end of data") + " is invalid within a number. Expected a digit ('0'-'9').");
    }

    private void ReadNumber()
    {
        if (Text[Position] == '-') Position++;
        var first = Position;
        Digits();
        if (Position - first > 1 && Text[first] == '0') throw Error("Invalid leading zero before '" + Text[first + 1] + "'.");
        if (Position < Text.Length && Text[Position] == '.')
        {
            Position++;
            Digits();
        }
        if (Position < Text.Length && Text[Position] is 'e' or 'E')
        {
            Position++;
            if (Position < Text.Length && Text[Position] is '+' or '-') Position++;
            Digits();
        }
        End = Position;
        if (Position < Text.Length && Text[Position] is not (',' or '}' or ']' or ' ' or '\n' or '\r' or '\t' or '/'))
            throw Error($"'{Text[Position]}' is an invalid end of a number. Expected a delimiter.");
    }

    /// <summary>The text of a string, a name or a number.</summary>
    internal string Value()
    {
        var raw = Text.Substring(Start, End - Start);
        return Escaped ? Unescape(raw) : raw;
    }

    private string Unescape(string raw)
    {
        var b = new StringBuilder();
        var at = 0;
        while (true)
        {
            var slash = raw.IndexOf('\\', at);
            if (slash < 0) return b.Append(raw, at, raw.Length - at).ToString();
            b.Append(raw, at, slash - at);
            var c = raw[slash + 1];
            at = slash + 2;
            switch (c)
            {
                case 'n': b.Append('\n'); break;
                case 't': b.Append('\t'); break;
                case 'r': b.Append('\r'); break;
                case 'b': b.Append('\b'); break;
                case 'f': b.Append('\f'); break;
                case '"' or '\\' or '/': b.Append(c); break;
                case 'u':
                    if (at + 4 > raw.Length || !int.TryParse(raw.Substring(at, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                        throw Error("'\\u' is followed by something that is not four hexadecimal digits.");
                    b.Append((char)code);
                    at += 4;
                    break;
                default: throw Error($"'{c}' is an invalid escapable character within a JSON string. The string should be correctly escaped.");
            }
        }
    }

    /// <summary>From the first token of a value to its last.</summary>
    internal void Skip()
    {
        if (Token == JsonTokenType.PropertyName) Read();
        if (Token is not (JsonTokenType.StartObject or JsonTokenType.StartArray)) return;
        var depth = Depth;
        while (Depth >= depth) Read();
    }
}

public ref struct Utf8JsonReader
{
    internal readonly Scanner Scanner;

    internal Utf8JsonReader(Scanner scanner) => Scanner = scanner;

    public Utf8JsonReader(ReadOnlySpan<byte> jsonData, JsonReaderOptions options = default) =>
        Scanner = new Scanner(Encoding.UTF8.GetString(jsonData.ToArray()), options.CommentHandling != JsonCommentHandling.Disallow, options.AllowTrailingCommas, options.MaxDepth);

    public readonly JsonTokenType TokenType => Scanner.Token;
    public readonly int CurrentDepth => Scanner.Token is JsonTokenType.StartObject or JsonTokenType.StartArray ? Scanner.Depth - 1 : Scanner.Depth;
    public readonly long BytesConsumed => Encoding.UTF8.GetByteCount(Scanner.Text.Substring(0, Scanner.Position));
    public readonly long TokenStartIndex => Encoding.UTF8.GetByteCount(Scanner.Text.Substring(0, Scanner.Token is JsonTokenType.String or JsonTokenType.PropertyName ? Scanner.Start - 1 : Scanner.Start));
    public readonly bool IsFinalBlock => true;
    public readonly bool HasValueSequence => false;
    public readonly ReadOnlySpan<byte> ValueSpan => Encoding.UTF8.GetBytes(Scanner.Text.Substring(Scanner.Start, Scanner.End - Scanner.Start));

    public bool Read() => Scanner.Read();
    public void Skip() => Scanner.Skip();

    public bool TrySkip()
    {
        Scanner.Skip();
        return true;
    }

    private readonly InvalidOperationException Wrong(string wanted) => new($"Cannot get the value of a token type '{TokenType}' as {wanted}.");

    private readonly string Number(string wanted) => TokenType == JsonTokenType.Number ? Scanner.Value() : throw Wrong(wanted);
    private readonly string Quoted(string wanted) => TokenType == JsonTokenType.String ? Scanner.Value() : throw Wrong(wanted);

    private static FormatException Format(string type) => new(type == "Number"
        ? "Either the JSON value is not in a supported format, or is out of bounds for the number type."
        : $"The JSON value is not in a supported {type} format.");

    public readonly string? GetString() => TokenType switch
    {
        JsonTokenType.String or JsonTokenType.PropertyName => Scanner.Value(),
        JsonTokenType.Null => null,
        _ => throw Wrong("a string"),
    };

    public readonly string GetComment() => throw Wrong("a comment");

    public readonly bool GetBoolean() => TokenType switch
    {
        JsonTokenType.True => true,
        JsonTokenType.False => false,
        _ => throw Wrong("a boolean"),
    };

    public readonly bool ValueTextEquals(string? text) => Scanner.Value() == text;
    public readonly bool ValueTextEquals(ReadOnlySpan<char> text) => Scanner.Value() == text.ToString();
    public readonly bool ValueTextEquals(ReadOnlySpan<byte> utf8Text) => Scanner.Value() == Encoding.UTF8.GetString(utf8Text.ToArray());

    public readonly bool TryGetInt32(out int value) => int.TryParse(Number("a number"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    public readonly bool TryGetInt64(out long value) => long.TryParse(Number("a number"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    public readonly bool TryGetUInt32(out uint value) => uint.TryParse(Number("a number"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    public readonly bool TryGetUInt64(out ulong value) => ulong.TryParse(Number("a number"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    public readonly bool TryGetDouble(out double value) => double.TryParse(Number("a number"), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    public readonly bool TryGetSingle(out float value)
    {
        var ok = TryGetDouble(out var d);
        value = (float)d;
        return ok;
    }

    public readonly bool TryGetDecimal(out decimal value)
    {
        var text = Number("a number");
        if (text.IndexOf('e') < 0 && text.IndexOf('E') < 0) return decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        var ok = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d);
        value = ok ? (decimal)d : 0;
        return ok;
    }

    public readonly bool TryGetInt16(out short value)
    {
        var ok = TryGetInt32(out var n) && n is >= short.MinValue and <= short.MaxValue;
        value = ok ? (short)n : (short)0;
        return ok;
    }

    public readonly bool TryGetByte(out byte value)
    {
        var ok = TryGetInt32(out var n) && n is >= 0 and <= 255;
        value = ok ? (byte)n : (byte)0;
        return ok;
    }

    public readonly bool TryGetDateTime(out DateTime value) => DateTime.TryParse(Quoted("a string"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out value);
    public readonly bool TryGetDateTimeOffset(out DateTimeOffset value) => DateTimeOffset.TryParse(Quoted("a string"), out value);
    public readonly bool TryGetGuid(out Guid value) => Guid.TryParse(Quoted("a string"), out value);

    public readonly int GetInt32() => TryGetInt32(out var v) ? v : throw Format("Number");
    public readonly long GetInt64() => TryGetInt64(out var v) ? v : throw Format("Number");
    public readonly uint GetUInt32() => TryGetUInt32(out var v) ? v : throw Format("Number");
    public readonly ulong GetUInt64() => TryGetUInt64(out var v) ? v : throw Format("Number");
    public readonly short GetInt16() => TryGetInt16(out var v) ? v : throw Format("Number");
    public readonly byte GetByte() => TryGetByte(out var v) ? v : throw Format("Number");
    public readonly double GetDouble() => TryGetDouble(out var v) ? v : throw Format("Number");
    public readonly float GetSingle() => TryGetSingle(out var v) ? v : throw Format("Number");
    public readonly decimal GetDecimal() => TryGetDecimal(out var v) ? v : throw Format("Number");
    public readonly DateTime GetDateTime() => TryGetDateTime(out var v) ? v : throw Format("DateTime");
    public readonly DateTimeOffset GetDateTimeOffset() => TryGetDateTimeOffset(out var v) ? v : throw Format("DateTimeOffset");
    public readonly Guid GetGuid() => TryGetGuid(out var v) ? v : throw Format("Guid");
    public readonly byte[] GetBytesFromBase64() => Convert.FromBase64String(Quoted("a string"));
}
