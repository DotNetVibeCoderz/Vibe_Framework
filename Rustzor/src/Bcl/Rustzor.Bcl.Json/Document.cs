using System.Collections;
using System.Globalization;

namespace System.Text.Json;

public enum JsonValueKind : byte
{
    Undefined = 0, Object = 1, Array = 2, String = 3, Number = 4, True = 5, False = 6, Null = 7,
}

public struct JsonDocumentOptions
{
    public JsonCommentHandling CommentHandling { get; set; }
    public int MaxDepth { get; set; }
    public bool AllowTrailingCommas { get; set; }
    public bool AllowDuplicateProperties { get; set; }

    internal readonly Scanner Scan(string json) => new(json, CommentHandling != JsonCommentHandling.Disallow, AllowTrailingCommas, MaxDepth);
}

/// <summary>One value of a document: where it is in the text, and what it holds.</summary>
internal sealed class Part
{
    internal required string Text;
    internal JsonValueKind Kind;
    internal int Start;
    internal int End;
    internal string? Value;
    internal string? Name;
    internal List<Part>? Children;

    internal static Part Read(Scanner scanner)
    {
        var part = new Part { Text = scanner.Text, Start = scanner.Start };
        switch (scanner.Token)
        {
            case JsonTokenType.String:
                part.Kind = JsonValueKind.String;
                part.Start--;
                part.Value = scanner.Value();
                break;
            case JsonTokenType.Number:
                part.Kind = JsonValueKind.Number;
                part.Value = scanner.Value();
                break;
            case JsonTokenType.True: part.Kind = JsonValueKind.True; break;
            case JsonTokenType.False: part.Kind = JsonValueKind.False; break;
            case JsonTokenType.Null: part.Kind = JsonValueKind.Null; break;
            case JsonTokenType.StartArray:
                part.Kind = JsonValueKind.Array;
                part.Children = [];
                while (true)
                {
                    scanner.Read();
                    if (scanner.Token == JsonTokenType.EndArray) break;
                    part.Children.Add(Read(scanner));
                }
                break;
            case JsonTokenType.StartObject:
                part.Kind = JsonValueKind.Object;
                part.Children = [];
                while (true)
                {
                    scanner.Read();
                    if (scanner.Token == JsonTokenType.EndObject) break;
                    var name = scanner.Value();
                    scanner.Read();
                    var child = Read(scanner);
                    child.Name = name;
                    part.Children.Add(child);
                }
                break;
            default: throw scanner.Error("A JSON value was expected.");
        }
        part.End = scanner.Position;
        return part;
    }
}

public sealed class JsonDocument : IDisposable
{
    private JsonDocument(Part root) => RootElement = new JsonElement(root);

    public JsonElement RootElement { get; }

    public static JsonDocument Parse(string json, JsonDocumentOptions options = default)
    {
        var scanner = options.Scan(json);
        scanner.Read();
        var root = Part.Read(scanner);
        scanner.Read();
        return new JsonDocument(root);
    }

    public static JsonDocument Parse(ReadOnlyMemory<char> json, JsonDocumentOptions options = default) => Parse(json.ToString(), options);
    public static JsonDocument Parse(ReadOnlyMemory<byte> utf8Json, JsonDocumentOptions options = default) => Parse(Encoding.UTF8.GetString(utf8Json.ToArray()), options);

    public static JsonDocument Parse(Stream utf8Json, JsonDocumentOptions options = default)
    {
        using var copy = new MemoryStream();
        utf8Json.CopyTo(copy);
        return Parse(Encoding.UTF8.GetString(copy.ToArray()), options);
    }

    public static async Task<JsonDocument> ParseAsync(Stream utf8Json, JsonDocumentOptions options = default, CancellationToken cancellationToken = default) =>
        Parse(await JsonSerializer.ReadAllAsync(utf8Json, cancellationToken), options);

    public static JsonDocument ParseValue(ref Utf8JsonReader reader) => ParseValue(reader.Scanner);

    internal static JsonDocument ParseValue(Scanner scanner)
    {
        if (scanner.Token is JsonTokenType.None or JsonTokenType.PropertyName) scanner.Read();
        return new JsonDocument(Part.Read(scanner));
    }

    public void WriteTo(Utf8JsonWriter writer) => RootElement.WriteTo(writer);

    public void Dispose()
    {
    }
}

public readonly struct JsonProperty
{
    private readonly Part _part;

    internal JsonProperty(Part part) => _part = part;

    public string Name => _part.Name!;
    public JsonElement Value => new(_part);

    public bool NameEquals(string? text) => Name == text;
    public bool NameEquals(ReadOnlySpan<char> text) => Name == text.ToString();

    public void WriteTo(Utf8JsonWriter writer)
    {
        writer.WritePropertyName(Name);
        Value.WriteTo(writer);
    }

    public override string ToString() => "\"" + Name + "\":" + Value.GetRawText();
}

public readonly struct JsonElement
{
    private readonly Part? _part;

    internal JsonElement(Part part) => _part = part;

    private Part Of(JsonValueKind kind)
    {
        if (_part is null) throw new InvalidOperationException("Operation is not valid due to the current state of the object.");
        return _part.Kind == kind ? _part : throw new InvalidOperationException($"The requested operation requires an element of type '{kind}', but the target element has type '{_part.Kind}'.");
    }

    public JsonValueKind ValueKind => _part?.Kind ?? JsonValueKind.Undefined;

    public JsonElement this[int index]
    {
        get
        {
            var children = Of(JsonValueKind.Array).Children!;
            return index >= 0 && index < children.Count ? new JsonElement(children[index]) : throw new IndexOutOfRangeException();
        }
    }

    public static JsonElement Parse(string json, JsonDocumentOptions options = default) => JsonDocument.Parse(json, options).RootElement;
    public static JsonElement ParseValue(ref Utf8JsonReader reader) => JsonDocument.ParseValue(ref reader).RootElement;

    public int GetArrayLength() => Of(JsonValueKind.Array).Children!.Count;
    public int GetPropertyCount() => Of(JsonValueKind.Object).Children!.Count;

    public bool TryGetProperty(string propertyName, out JsonElement value)
    {
        // The last of two with one name counts, as it does when a class is filled.
        var children = Of(JsonValueKind.Object).Children!;
        for (var i = children.Count - 1; i >= 0; i--)
        {
            if (children[i].Name != propertyName) continue;
            value = new JsonElement(children[i]);
            return true;
        }
        value = default;
        return false;
    }

    public bool TryGetProperty(ReadOnlySpan<char> propertyName, out JsonElement value) => TryGetProperty(propertyName.ToString(), out value);
    public JsonElement GetProperty(string propertyName) => TryGetProperty(propertyName, out var value) ? value : throw new KeyNotFoundException("The given key was not present in the dictionary.");
    public JsonElement GetProperty(ReadOnlySpan<char> propertyName) => GetProperty(propertyName.ToString());

    public string? GetString() => _part?.Kind == JsonValueKind.Null ? null : Of(JsonValueKind.String).Value;

    public bool GetBoolean() => ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw new InvalidOperationException($"The requested operation requires an element of type 'Boolean', but the target element has type '{ValueKind}'."),
    };

    private string Number => Of(JsonValueKind.Number).Value!;

    private static FormatException Bad() => new("One of the identified items was in an invalid format.");

    public bool TryGetInt32(out int value) => int.TryParse(Number, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    public bool TryGetInt64(out long value) => long.TryParse(Number, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    public bool TryGetUInt32(out uint value) => uint.TryParse(Number, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    public bool TryGetUInt64(out ulong value) => ulong.TryParse(Number, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    public bool TryGetDouble(out double value) => double.TryParse(Number, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    public bool TryGetSingle(out float value)
    {
        var ok = TryGetDouble(out var d);
        value = (float)d;
        return ok;
    }

    public bool TryGetDecimal(out decimal value) => decimal.TryParse(Number, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    public bool TryGetInt16(out short value)
    {
        var ok = TryGetInt32(out var n) && n is >= short.MinValue and <= short.MaxValue;
        value = ok ? (short)n : (short)0;
        return ok;
    }

    public bool TryGetByte(out byte value)
    {
        var ok = TryGetInt32(out var n) && n is >= 0 and <= 255;
        value = ok ? (byte)n : (byte)0;
        return ok;
    }

    public bool TryGetDateTime(out DateTime value) => DateTime.TryParse(Of(JsonValueKind.String).Value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out value);
    public bool TryGetDateTimeOffset(out DateTimeOffset value) => DateTimeOffset.TryParse(Of(JsonValueKind.String).Value, out value);
    public bool TryGetGuid(out Guid value) => Guid.TryParse(Of(JsonValueKind.String).Value, out value);

    public bool TryGetBytesFromBase64(out byte[]? value)
    {
        try
        {
            value = Convert.FromBase64String(Of(JsonValueKind.String).Value!);
            return true;
        }
        catch (FormatException)
        {
            value = null;
            return false;
        }
    }

    public int GetInt32() => TryGetInt32(out var v) ? v : throw Bad();
    public long GetInt64() => TryGetInt64(out var v) ? v : throw Bad();
    public uint GetUInt32() => TryGetUInt32(out var v) ? v : throw Bad();
    public ulong GetUInt64() => TryGetUInt64(out var v) ? v : throw Bad();
    public short GetInt16() => TryGetInt16(out var v) ? v : throw Bad();
    public byte GetByte() => TryGetByte(out var v) ? v : throw Bad();
    public double GetDouble() => TryGetDouble(out var v) ? v : throw Bad();
    public float GetSingle() => TryGetSingle(out var v) ? v : throw Bad();
    public decimal GetDecimal() => TryGetDecimal(out var v) ? v : throw Bad();
    public DateTime GetDateTime() => TryGetDateTime(out var v) ? v : throw Bad();
    public DateTimeOffset GetDateTimeOffset() => TryGetDateTimeOffset(out var v) ? v : throw Bad();
    public Guid GetGuid() => TryGetGuid(out var v) ? v : throw Bad();
    public byte[] GetBytesFromBase64() => TryGetBytesFromBase64(out var v) ? v! : throw Bad();

    public bool ValueEquals(string? text) => GetString() == text;

    public string GetRawText() => _part is null ? throw new InvalidOperationException("Operation is not valid due to the current state of the object.") : _part.Text.Substring(_part.Start, _part.End - _part.Start);

    /// <summary>A document does not own pooled memory here, so there is nothing to copy.</summary>
    public JsonElement Clone() => this;

    public void WriteTo(Utf8JsonWriter writer)
    {
        switch (ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in EnumerateObject()) property.WriteTo(writer);
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in EnumerateArray()) item.WriteTo(writer);
                writer.WriteEndArray();
                break;
            case JsonValueKind.String: writer.WriteStringValue(_part!.Value); break;
            case JsonValueKind.Undefined: throw new InvalidOperationException("Operation is not valid due to the current state of the object.");
            default: writer.WriteRawValue(GetRawText(), true); break;
        }
    }

    public static bool DeepEquals(JsonElement element1, JsonElement element2)
    {
        if (element1.ValueKind != element2.ValueKind) return false;
        switch (element1.ValueKind)
        {
            case JsonValueKind.String: return element1.GetString() == element2.GetString();
            case JsonValueKind.Number:
                return element1.Number == element2.Number || (element1.TryGetDecimal(out var a) && element2.TryGetDecimal(out var b) ? a == b : element1.GetDouble() == element2.GetDouble());
            case JsonValueKind.Array:
                if (element1.GetArrayLength() != element2.GetArrayLength()) return false;
                for (var i = 0; i < element1.GetArrayLength(); i++)
                    if (!DeepEquals(element1[i], element2[i])) return false;
                return true;
            case JsonValueKind.Object:
                if (element1.GetPropertyCount() != element2.GetPropertyCount()) return false;
                foreach (var p in element1.EnumerateObject())
                    if (!element2.TryGetProperty(p.Name, out var other) || !DeepEquals(p.Value, other)) return false;
                return true;
            default: return true;
        }
    }

    public override string ToString() => ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null => "",
        JsonValueKind.True => "True",
        JsonValueKind.False => "False",
        JsonValueKind.String => _part!.Value!,
        _ => GetRawText(),
    };

    public ArrayEnumerator EnumerateArray() => new(Of(JsonValueKind.Array).Children!);
    public ObjectEnumerator EnumerateObject() => new(Of(JsonValueKind.Object).Children!);

    public struct ArrayEnumerator : IEnumerable<JsonElement>, IEnumerator<JsonElement>
    {
        private readonly List<Part> _parts;
        private int _at;

        internal ArrayEnumerator(List<Part> parts)
        {
            _parts = parts;
            _at = -1;
        }

        public JsonElement Current => _at >= 0 && _at < _parts.Count ? new JsonElement(_parts[_at]) : default;
        object IEnumerator.Current => Current;
        public bool MoveNext() => ++_at < _parts.Count;
        public void Reset() => _at = -1;
        public void Dispose() => _at = _parts.Count;
        public ArrayEnumerator GetEnumerator() => new(_parts);
        IEnumerator<JsonElement> IEnumerable<JsonElement>.GetEnumerator() => GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public struct ObjectEnumerator : IEnumerable<JsonProperty>, IEnumerator<JsonProperty>
    {
        private readonly List<Part> _parts;
        private int _at;

        internal ObjectEnumerator(List<Part> parts)
        {
            _parts = parts;
            _at = -1;
        }

        public JsonProperty Current => _at >= 0 && _at < _parts.Count ? new JsonProperty(_parts[_at]) : default;
        object IEnumerator.Current => Current;
        public bool MoveNext() => ++_at < _parts.Count;
        public void Reset() => _at = -1;
        public void Dispose() => _at = _parts.Count;
        public ObjectEnumerator GetEnumerator() => new(_parts);
        IEnumerator<JsonProperty> IEnumerable<JsonProperty>.GetEnumerator() => GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
