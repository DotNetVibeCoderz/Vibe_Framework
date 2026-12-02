using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace System.Text.Json;

/// <summary>
/// The reflection-based serializer. The overloads that take a JsonTypeInfo or
/// a JsonSerializerContext are not here: they need generated code that writes
/// against .NET's internals.
/// </summary>
public static class JsonSerializer
{
    public static bool IsReflectionEnabledByDefault => true;

    // -- writing -----------------------------------------------------------

    public static string Serialize<TValue>(TValue value, JsonSerializerOptions? options = null) => Write(value, typeof(TValue), options);
    public static string Serialize(object? value, Type inputType, JsonSerializerOptions? options = null) => Write(value, inputType, options);
    public static void Serialize<TValue>(Utf8JsonWriter writer, TValue value, JsonSerializerOptions? options = null) => WriteTo(writer, value, typeof(TValue), options);
    public static void Serialize(Utf8JsonWriter writer, object? value, Type inputType, JsonSerializerOptions? options = null) => WriteTo(writer, value, inputType, options);
    public static byte[] SerializeToUtf8Bytes<TValue>(TValue value, JsonSerializerOptions? options = null) => Encoding.UTF8.GetBytes(Write(value, typeof(TValue), options));
    public static byte[] SerializeToUtf8Bytes(object? value, Type inputType, JsonSerializerOptions? options = null) => Encoding.UTF8.GetBytes(Write(value, inputType, options));

    public static void Serialize<TValue>(Stream utf8Json, TValue value, JsonSerializerOptions? options = null)
    {
        var bytes = SerializeToUtf8Bytes(value, options);
        utf8Json.Write(bytes, 0, bytes.Length);
    }

    public static void Serialize(Stream utf8Json, object? value, Type inputType, JsonSerializerOptions? options = null)
    {
        var bytes = SerializeToUtf8Bytes(value, inputType, options);
        utf8Json.Write(bytes, 0, bytes.Length);
    }

    public static Task SerializeAsync<TValue>(Stream utf8Json, TValue value, JsonSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        var bytes = SerializeToUtf8Bytes(value, options);
        return utf8Json.WriteAsync(bytes, 0, bytes.Length, cancellationToken);
    }

    public static Task SerializeAsync(Stream utf8Json, object? value, Type inputType, JsonSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        var bytes = SerializeToUtf8Bytes(value, inputType, options);
        return utf8Json.WriteAsync(bytes, 0, bytes.Length, cancellationToken);
    }

    public static JsonDocument SerializeToDocument<TValue>(TValue value, JsonSerializerOptions? options = null) => JsonDocument.Parse(Write(value, typeof(TValue), options, true));
    public static JsonElement SerializeToElement<TValue>(TValue value, JsonSerializerOptions? options = null) => SerializeToDocument(value, options).RootElement;
    public static JsonElement SerializeToElement(object? value, Type inputType, JsonSerializerOptions? options = null) => JsonDocument.Parse(Write(value, inputType, options, true)).RootElement;
    public static JsonNode? SerializeToNode<TValue>(TValue value, JsonSerializerOptions? options = null) => JsonNode.Parse(Write(value, typeof(TValue), options, true));
    public static JsonNode? SerializeToNode(object? value, Type inputType, JsonSerializerOptions? options = null) => JsonNode.Parse(Write(value, inputType, options, true));

    private static string Write(object? value, Type type, JsonSerializerOptions? options, bool compact = false)
    {
        options ??= JsonSerializerOptions.Default;
        var writer = new Utf8JsonWriter(compact ? default : options.WriterOptions);
        WriteTo(writer, value, type, options);
        return writer.Text;
    }

    private static void WriteTo(Utf8JsonWriter writer, object? value, Type type, JsonSerializerOptions? options)
    {
        options ??= JsonSerializerOptions.Default;
        new Writing(writer, options).Value(value, TypeShape.Of(type, options), options.NumberHandling);
    }

    // -- reading -----------------------------------------------------------

    public static TValue? Deserialize<TValue>(string json, JsonSerializerOptions? options = null) => (TValue?)Read(json, typeof(TValue), options);
    public static TValue? Deserialize<TValue>(ReadOnlySpan<char> json, JsonSerializerOptions? options = null) => (TValue?)Read(json.ToString(), typeof(TValue), options);
    public static TValue? Deserialize<TValue>(ReadOnlySpan<byte> utf8Json, JsonSerializerOptions? options = null) => (TValue?)Read(Encoding.UTF8.GetString(utf8Json.ToArray()), typeof(TValue), options);
    public static TValue? Deserialize<TValue>(Stream utf8Json, JsonSerializerOptions? options = null) => (TValue?)Read(ReadAll(utf8Json), typeof(TValue), options);
    public static object? Deserialize(string json, Type returnType, JsonSerializerOptions? options = null) => Read(json, returnType, options);
    public static object? Deserialize(ReadOnlySpan<char> json, Type returnType, JsonSerializerOptions? options = null) => Read(json.ToString(), returnType, options);
    public static object? Deserialize(ReadOnlySpan<byte> utf8Json, Type returnType, JsonSerializerOptions? options = null) => Read(Encoding.UTF8.GetString(utf8Json.ToArray()), returnType, options);
    public static object? Deserialize(Stream utf8Json, Type returnType, JsonSerializerOptions? options = null) => Read(ReadAll(utf8Json), returnType, options);
    public static TValue? Deserialize<TValue>(this JsonElement element, JsonSerializerOptions? options = null) => (TValue?)Read(element.GetRawText(), typeof(TValue), options);
    public static object? Deserialize(this JsonElement element, Type returnType, JsonSerializerOptions? options = null) => Read(element.GetRawText(), returnType, options);
    public static TValue? Deserialize<TValue>(this JsonDocument document, JsonSerializerOptions? options = null) => document.RootElement.Deserialize<TValue>(options);
    public static object? Deserialize(this JsonDocument document, Type returnType, JsonSerializerOptions? options = null) => document.RootElement.Deserialize(returnType, options);
    public static TValue? Deserialize<TValue>(this JsonNode? node, JsonSerializerOptions? options = null) => (TValue?)Read(node?.ToJsonString() ?? "null", typeof(TValue), options);
    public static object? Deserialize(this JsonNode? node, Type returnType, JsonSerializerOptions? options = null) => Read(node?.ToJsonString() ?? "null", returnType, options);

    public static TValue? Deserialize<TValue>(ref Utf8JsonReader reader, JsonSerializerOptions? options = null) => (TValue?)ReadFrom(reader.Scanner, typeof(TValue), options);
    public static object? Deserialize(ref Utf8JsonReader reader, Type returnType, JsonSerializerOptions? options = null) => ReadFrom(reader.Scanner, returnType, options);

    public static async ValueTask<TValue?> DeserializeAsync<TValue>(Stream utf8Json, JsonSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        (TValue?)Read(await ReadAllAsync(utf8Json, cancellationToken), typeof(TValue), options);

    public static async ValueTask<object?> DeserializeAsync(Stream utf8Json, Type returnType, JsonSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        Read(await ReadAllAsync(utf8Json, cancellationToken), returnType, options);

    /// <summary>The whole array is read before the first item comes out.</summary>
    public static async IAsyncEnumerable<TValue?> DeserializeAsyncEnumerable<TValue>(Stream utf8Json, JsonSerializerOptions? options = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var text = await ReadAllAsync(utf8Json, cancellationToken);
        foreach (var item in (List<TValue>)Read(text, typeof(List<TValue>), options)!) yield return item;
    }

    private static string ReadAll(Stream stream)
    {
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return Encoding.UTF8.GetString(copy.ToArray());
    }

    internal static async Task<string> ReadAllAsync(Stream stream, CancellationToken cancel)
    {
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy, cancel);
        return Encoding.UTF8.GetString(copy.ToArray());
    }

    private static object? Read(string json, Type type, JsonSerializerOptions? options)
    {
        ArgumentNullException.ThrowIfNull(json);
        options ??= JsonSerializerOptions.Default;
        var scanner = options.Scan(json);
        var value = ReadFrom(scanner, type, options, true);
        return value;
    }

    private static object? ReadFrom(Scanner scanner, Type type, JsonSerializerOptions? options, bool whole = false)
    {
        options ??= JsonSerializerOptions.Default;
        var reading = new Reading(scanner, options);
        if (scanner.Path.Count > 0 || !whole)
        {
            // Inside a converter: whoever started names the place of an error.
            if (scanner.Token is JsonTokenType.None or JsonTokenType.PropertyName) scanner.Read();
            return reading.Value(TypeShape.Of(type, options), options.NumberHandling);
        }
        try
        {
            scanner.Read();
            var value = reading.Value(TypeShape.Of(type, options), options.NumberHandling);
            scanner.Read();
            return value;
        }
        catch (JsonException e) when (!e.Placed && (e.Path is null))
        {
            throw Placed(scanner, e, e);
        }
        catch (FormatException e)
        {
            throw Placed(scanner, e, null);
        }
        catch (InvalidOperationException e) when (e.Message.StartsWith("Cannot get the value of a token type", StringComparison.Ordinal))
        {
            throw Placed(scanner, e, null);
        }
    }

    private static JsonException Placed(Scanner scanner, Exception cause, JsonException? json)
    {
        var place = json is { LineNumber: not null } ? json : scanner.Error("");
        var path = "$" + string.Concat(scanner.Path);
        // An exception of a converter's own keeps its words; .NET adds nothing to them.
        var own = json is { Words.Length: > 0 };
        var message = own ? json!.Words : $"The JSON value could not be converted to {scanner.Wanted}.";
        return new JsonException(message, path, place.LineNumber, place.BytePositionInLine, cause) { Placed = true, Describes = !own || json!.Describes };
    }
}

internal sealed class Writing(Utf8JsonWriter writer, JsonSerializerOptions options)
{
    private readonly int _maxDepth = options.MaxDepth <= 0 ? 64 : options.MaxDepth;
    private readonly List<object>? _above = options.ReferenceHandler is null ? null : [];

    internal void Value(object? value, TypeShape shape, JsonNumberHandling numbers)
    {
        if (shape.Converter is { } converter)
        {
            if (value is null && !converter.TakesNull) writer.WriteNullValue();
            else converter.WriteAny(writer, value, options);
            return;
        }
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }
        switch (shape.Kind)
        {
            case Kind.Any:
                var actual = value.GetType();
                if (actual != typeof(object))
                {
                    Value(value, TypeShape.Of(actual, options).AsObject, numbers);
                    return;
                }
                writer.WriteStartObject();
                writer.WriteEndObject();
                return;
            case Kind.Nullable: Value(value, shape.Item, numbers); return;
            case Kind.String: writer.WriteStringValue((string)value); return;
            case Kind.Char: writer.WriteStringValue(((char)value).ToString()); return;
            case Kind.Bool: writer.WriteBooleanValue((bool)value); return;
            case Kind.Int32: Number(((int)value).ToString(CultureInfo.InvariantCulture), numbers); return;
            case Kind.Int64: Number(((long)value).ToString(CultureInfo.InvariantCulture), numbers); return;
            case Kind.SByte: Number(((sbyte)value).ToString(CultureInfo.InvariantCulture), numbers); return;
            case Kind.Byte: Number(((byte)value).ToString(CultureInfo.InvariantCulture), numbers); return;
            case Kind.Int16: Number(((short)value).ToString(CultureInfo.InvariantCulture), numbers); return;
            case Kind.UInt16: Number(((ushort)value).ToString(CultureInfo.InvariantCulture), numbers); return;
            case Kind.UInt32: Number(((uint)value).ToString(CultureInfo.InvariantCulture), numbers); return;
            case Kind.UInt64: Number(((ulong)value).ToString(CultureInfo.InvariantCulture), numbers); return;
            case Kind.Decimal: Number(((decimal)value).ToString(CultureInfo.InvariantCulture), numbers); return;
            case Kind.Single:
                var single = (float)value;
                Float(single, single.ToString(CultureInfo.InvariantCulture), numbers);
                return;
            case Kind.Double:
                var number = (double)value;
                Float(number, number.ToString(CultureInfo.InvariantCulture), numbers);
                return;
            case Kind.DateTime: writer.WriteStringValue((DateTime)value); return;
            case Kind.DateTimeOffset: writer.WriteStringValue((DateTimeOffset)value); return;
            case Kind.DateOnly: writer.WriteStringValue(((DateOnly)value).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)); return;
            case Kind.TimeOnly: writer.WriteStringValue(((TimeOnly)value).ToTimeSpan().ToString("c", CultureInfo.InvariantCulture)); return;
            case Kind.TimeSpan: writer.WriteStringValue(((TimeSpan)value).ToString("c", CultureInfo.InvariantCulture)); return;
            case Kind.Guid: writer.WriteStringValue((Guid)value); return;
            case Kind.Uri: writer.WriteStringValue(((Uri)value).OriginalString); return;
            case Kind.Version: writer.WriteStringValue(value.ToString()); return;
            case Kind.Bytes: writer.WriteStringValue(Convert.ToBase64String((byte[])value)); return;
            case Kind.Enum: Number(Integer(value), numbers); return;
            case Kind.Element: ((JsonElement)value).WriteTo(writer); return;
            case Kind.Document: ((JsonDocument)value).WriteTo(writer); return;
            case Kind.Node: ((JsonNode)value).WriteTo(writer, options); return;
        }

        if (writer.CurrentDepth >= _maxDepth)
            throw new JsonException($"A possible object cycle was detected. This can either be due to a cycle or if the object depth is larger than the maximum allowed depth of {_maxDepth}. Consider using ReferenceHandler.Preserve on JsonSerializerOptions to support cycles.");
        if (_above is not null && !shape.Type.IsValueType)
        {
            foreach (var one in _above)
            {
                if (!ReferenceEquals(one, value)) continue;
                writer.WriteNullValue();
                return;
            }
            _above.Add(value);
        }
        switch (shape.Kind)
        {
            case Kind.List:
                writer.WriteStartArray();
                var item = shape.Item;
                var each = shape.SharedItems.Each(value);
                while (each.MoveNext()) Value(each.Current, item, numbers);
                writer.WriteEndArray();
                break;
            case Kind.Dictionary:
                writer.WriteStartObject();
                Entries(value, shape, numbers);
                writer.WriteEndObject();
                break;
            case Kind.Pair:
                var (key, paired) = shape.SharedEntries.Split(value);
                writer.WriteStartObject();
                writer.WritePropertyName(options.PropertyNamingPolicy?.ConvertName("Key") ?? "Key");
                Value(key, TypeShape.Of(shape.KeyType!, options), numbers);
                writer.WritePropertyName(options.PropertyNamingPolicy?.ConvertName("Value") ?? "Value");
                Value(paired, shape.Item, numbers);
                writer.WriteEndObject();
                break;
            default:
                Object(value, shape);
                break;
        }
        if (_above is not null && !shape.Type.IsValueType) _above.RemoveAt(_above.Count - 1);
    }

    private static string Integer(object value) =>
        Enum.GetUnderlyingType(value.GetType()) == typeof(ulong) ? Convert.ToUInt64(value).ToString(CultureInfo.InvariantCulture) : Convert.ToInt64(value).ToString(CultureInfo.InvariantCulture);

    private void Number(string text, JsonNumberHandling numbers)
    {
        if ((numbers & JsonNumberHandling.WriteAsString) != 0) writer.WriteStringValue(text);
        else writer.WriteRawValue(text, true);
    }

    private void Float(double value, string text, JsonNumberHandling numbers)
    {
        if (!double.IsNaN(value) && !double.IsInfinity(value)) Number(text, numbers);
        else if ((numbers & JsonNumberHandling.AllowNamedFloatingPointLiterals) != 0) writer.WriteStringValue(double.IsNaN(value) ? "NaN" : value > 0 ? "Infinity" : "-Infinity");
        else writer.WriteNumberValue(value);
    }

    private void Entries(object dictionary, TypeShape shape, JsonNumberHandling numbers)
    {
        var item = shape.Item;
        var each = shape.SharedEntries.Each(dictionary);
        while (each.MoveNext())
        {
            var (key, value) = each.Current;
            var name = KeyText(key);
            writer.WritePropertyName(options.DictionaryKeyPolicy?.ConvertName(name) ?? name);
            Value(value, item, numbers);
        }
    }

    private static string KeyText(object key) => key switch
    {
        string s => s,
        bool b => b ? "True" : "False",
        DateTime d => Utf8JsonWriter.Iso(d),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        _ when key.GetType().IsEnum => key.ToString()!,
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => key.ToString()!,
    };

    private void Object(object value, TypeShape shape)
    {
        var declared = shape;
        object? tag = null;
        _ = shape.Members;
        if (shape.Derived is not null)
        {
            var actual = value.GetType();
            for (var t = actual; t is not null && tag is null; t = t.BaseType)
            {
                foreach (var d in shape.Derived)
                {
                    if (d.DerivedType != t) continue;
                    tag = d.TypeDiscriminator;
                    if (t != shape.Type) shape = TypeShape.Of(t, options);
                    goto found;
                }
                if (t == shape.Type) break;
            }
            if (actual != declared.Type)
                throw new NotSupportedException($"Runtime type '{actual}' is not supported by polymorphic type '{declared.Type}'.");
        found:;
        }
        writer.WriteStartObject();
        if (tag is int number) writer.WriteNumber(declared.Discriminator, number);
        else if (tag is string text) writer.WriteString(declared.Discriminator, text);
        foreach (var member in shape.Members)
        {
            if (!member.CanGet) continue;
            var inner = member.Get(value);
            if (inner is null ? member.Ignore is JsonIgnoreCondition.WhenWritingNull or JsonIgnoreCondition.WhenWritingDefault
                : member.Default is not null && member.Default.Equals(inner)) continue;
            writer.WritePropertyName(member.Name);
            Value(inner, member.Shape(options), member.Numbers);
        }
        if (shape.Extension is { } extension && extension.Get(value) is { } rest)
        {
            if (rest is JsonObject node)
            {
                foreach (var (name, child) in node)
                {
                    writer.WritePropertyName(name);
                    if (child is null) writer.WriteNullValue();
                    else child.WriteTo(writer, options);
                }
            }
            else
            {
                Entries(rest, extension.Shape(options), options.NumberHandling);
            }
        }
        writer.WriteEndObject();
    }
}

internal sealed class Reading(Scanner scanner, JsonSerializerOptions options)
{
    private JsonException Wrong(TypeShape shape)
    {
        scanner.Wanted = shape.Type;
        return Described($"The JSON value could not be converted to {shape.Type}.");
    }

    private static JsonException Described(string message) => new(message) { Describes = true };

    internal object? Value(TypeShape shape, JsonNumberHandling numbers)
    {
        if (shape.Converter is { } converter)
        {
            if (scanner.Token == JsonTokenType.Null && shape.TakesNull && !converter.TakesNull) return null;
            scanner.Wanted = shape.Type;
            var reader = new Utf8JsonReader(scanner);
            var depth = scanner.Depth;
            var container = scanner.Token is JsonTokenType.StartObject or JsonTokenType.StartArray;
            var read = converter.ReadAny(ref reader, shape.Type, options);
            if (container ? scanner.Depth != depth - 1 : scanner.Depth != depth)
                throw Described($"The converter '{converter.GetType()}' read too much or not enough.");
            return read;
        }
        var token = scanner.Token;
        if (token == JsonTokenType.Null)
        {
            if (shape.Kind == Kind.Element) return JsonDocument.ParseValue(scanner).RootElement;
            return shape.TakesNull ? null : throw Wrong(shape);
        }
        switch (shape.Kind)
        {
            case Kind.Nullable: return Value(shape.Item, numbers);
            case Kind.Any or Kind.Element: return JsonDocument.ParseValue(scanner).RootElement;
            case Kind.Document: return JsonDocument.ParseValue(scanner);
            case Kind.Node:
                var node = JsonNode.From(scanner);
                return shape.Type.IsInstanceOfType(node) ? node : throw Wrong(shape);
            case Kind.Bool: return token switch { JsonTokenType.True => true, JsonTokenType.False => false, _ => throw Wrong(shape) };
            case Kind.List: return List(shape, numbers);
            case Kind.Dictionary: return Dictionary(shape, numbers);
            case Kind.Pair: return Pair(shape, numbers);
            case Kind.Object: return Object(shape);
        }
        if (shape.Kind is >= Kind.SByte and <= Kind.Decimal or Kind.Enum)
        {
            if (token == JsonTokenType.String && shape.Kind != Kind.Enum && (numbers & (JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals)) != 0)
            {
                var quoted = scanner.Value();
                if (quoted is "NaN" or "Infinity" or "-Infinity")
                {
                    if ((numbers & JsonNumberHandling.AllowNamedFloatingPointLiterals) == 0) throw Wrong(shape);
                    var named = quoted == "NaN" ? double.NaN : quoted == "Infinity" ? double.PositiveInfinity : double.NegativeInfinity;
                    return shape.Kind == Kind.Double ? named : shape.Kind == Kind.Single ? (float)named : throw Wrong(shape);
                }
                if ((numbers & JsonNumberHandling.AllowReadingFromString) == 0) throw Wrong(shape);
                return Parse(quoted, shape) ?? throw Wrong(shape);
            }
            if (token != JsonTokenType.Number) throw Wrong(shape);
            return Parse(scanner.Value(), shape) ?? throw Wrong(shape);
        }
        if (token != JsonTokenType.String) throw Wrong(shape);
        return Parse(scanner.Value(), shape) ?? throw Wrong(shape);
    }

    /// <summary>A string, a number or a dictionary key as a simple type; null when it is not one.</summary>
    private static object? Parse(string text, TypeShape shape)
    {
        var invariant = CultureInfo.InvariantCulture;
        const NumberStyles Whole = NumberStyles.AllowLeadingSign;
        switch (shape.Kind)
        {
            case Kind.String or Kind.Any: return text;
            case Kind.Char: return text.Length == 1 ? text[0] : null;
            case Kind.Bool: return text is "true" or "True" ? true : text is "false" or "False" ? false : null;
            case Kind.Int32: return int.TryParse(text, Whole, invariant, out var i32) ? i32 : null;
            case Kind.Int64: return long.TryParse(text, Whole, invariant, out var i64) ? i64 : null;
            case Kind.UInt32: return uint.TryParse(text, Whole, invariant, out var u32) ? u32 : null;
            case Kind.UInt64: return ulong.TryParse(text, Whole, invariant, out var u64) ? u64 : null;
            case Kind.SByte: return int.TryParse(text, Whole, invariant, out var i8) && i8 is >= -128 and <= 127 ? (sbyte)i8 : null;
            case Kind.Byte: return int.TryParse(text, Whole, invariant, out var u8) && u8 is >= 0 and <= 255 ? (byte)u8 : null;
            case Kind.Int16: return int.TryParse(text, Whole, invariant, out var i16) && i16 is >= -32768 and <= 32767 ? (short)i16 : null;
            case Kind.UInt16: return int.TryParse(text, Whole, invariant, out var u16) && u16 is >= 0 and <= 65535 ? (ushort)u16 : null;
            case Kind.Single: return float.TryParse(text, NumberStyles.Float, invariant, out var f32) ? f32 : null;
            case Kind.Double: return double.TryParse(text, NumberStyles.Float, invariant, out var f64) ? f64 : null;
            case Kind.Decimal:
                if (text.IndexOf('e') < 0 && text.IndexOf('E') < 0) return decimal.TryParse(text, NumberStyles.Float, invariant, out var dec) ? dec : null;
                return double.TryParse(text, NumberStyles.Float, invariant, out var wide) && Math.Abs(wide) < 7.9e28 ? (decimal)wide : null;
            case Kind.Enum:
                if (long.TryParse(text, Whole, invariant, out var member)) return Enum.ToObject(shape.Type, member);
                return Enum.TryParse(shape.Type, text, true, out var named) ? named : null;
            case Kind.DateTime: return Dated(text) && DateTime.TryParse(text, invariant, DateTimeStyles.RoundtripKind, out var time) ? time : null;
            case Kind.DateTimeOffset: return Dated(text) && DateTimeOffset.TryParse(text, out var offset) ? offset : null;
            case Kind.DateOnly: return text.Length == 10 && DateOnly.TryParse(text, invariant, DateTimeStyles.None, out var day) ? day : null;
            case Kind.TimeOnly: return TimeSpan.TryParse(text, invariant, out var clock) && clock >= TimeSpan.Zero && clock.Days == 0 ? TimeOnly.FromTimeSpan(clock) : null;
            case Kind.TimeSpan: return TimeSpan.TryParse(text, invariant, out var span) ? span : null;
            case Kind.Guid: return text.Length == 36 && Guid.TryParse(text, out var guid) ? guid : null;
            case Kind.Uri: return Uri.TryCreate(text, UriKind.RelativeOrAbsolute, out var uri) ? uri : null;
            case Kind.Version: return Version.TryParse(text, out var version) ? version : null;
            case Kind.Bytes:
                try
                {
                    return Convert.FromBase64String(text);
                }
                catch (FormatException)
                {
                    return null;
                }
            case Kind.Nullable: return Parse(text, shape.Item);
            default: throw new NotSupportedException($"The type '{shape.Type}' is not a supported dictionary key.");
        }
    }

    // Only ISO 8601: 2026-12-02, and with T and a time.
    private static bool Dated(string text) => text.Length >= 10 && text[4] == '-' && text[7] == '-' && (text.Length == 10 || text[10] == 'T');

    private object List(TypeShape shape, JsonNumberHandling numbers)
    {
        if (scanner.Token != JsonTokenType.StartArray) throw Wrong(shape);
        if (!shape.CanBuild) throw new NotSupportedException($"The collection type '{shape.Type}' is abstract, an interface, or is read only, and could not be instantiated and populated.");
        var items = shape.NewItems();
        var item = shape.Item;
        var path = scanner.Path;
        var index = 0;
        path.Add("");
        while (true)
        {
            path[^1] = "[" + index++ + "]";
            scanner.Read();
            if (scanner.Token == JsonTokenType.EndArray) break;
            items.Add(Value(item, numbers));
        }
        path.RemoveAt(path.Count - 1);
        return items.Finish(shape.Target, shape.Type);
    }

    private object Dictionary(TypeShape shape, JsonNumberHandling numbers)
    {
        if (scanner.Token != JsonTokenType.StartObject) throw Wrong(shape);
        if (!shape.CanBuild) throw new NotSupportedException($"The collection type '{shape.Type}' is abstract, an interface, or is read only, and could not be instantiated and populated.");
        var entries = shape.NewEntries();
        entries.Begin(shape.CustomType);
        Fill(entries, shape, numbers);
        return entries.Result;
    }

    private void Fill(Entries entries, TypeShape shape, JsonNumberHandling numbers)
    {
        var item = shape.Item;
        var key = TypeShape.Of(shape.KeyType!, options);
        var path = scanner.Path;
        while (true)
        {
            scanner.Read();
            if (scanner.Token == JsonTokenType.EndObject) return;
            var name = scanner.Value();
            path.Add(Step(name));
            var parsed = Parse(name, key) ?? throw Wrong(key);
            scanner.Read();
            entries.Set(parsed, Value(item, numbers));
            path.RemoveAt(path.Count - 1);
        }
    }

    private static string Step(string name)
    {
        foreach (var c in name)
            if (!char.IsLetterOrDigit(c) && c != '_') return "['" + name + "']";
        return "." + name;
    }

    private object Pair(TypeShape shape, JsonNumberHandling numbers)
    {
        if (scanner.Token != JsonTokenType.StartObject) throw Wrong(shape);
        object? key = null, value = null;
        var comparison = options.PropertyNameCaseInsensitive ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        while (true)
        {
            scanner.Read();
            if (scanner.Token == JsonTokenType.EndObject) break;
            var name = scanner.Value();
            scanner.Read();
            if (string.Equals(name, options.PropertyNamingPolicy?.ConvertName("Key") ?? "Key", comparison)) key = Value(TypeShape.Of(shape.KeyType!, options), numbers);
            else if (string.Equals(name, options.PropertyNamingPolicy?.ConvertName("Value") ?? "Value", comparison)) value = Value(shape.Item, numbers);
            else scanner.Skip();
        }
        return shape.SharedEntries.Pair(key, value);
    }

    private object Object(TypeShape shape)
    {
        if (scanner.Token != JsonTokenType.StartObject) throw Wrong(shape);
        _ = shape.Members;
        scanner.Read();
        if (shape.Derived is not null && scanner.Token == JsonTokenType.PropertyName && scanner.Value() == shape.Discriminator)
        {
            scanner.Path.Add("." + shape.Discriminator);
            scanner.Read();
            var tag = scanner.Token is JsonTokenType.String or JsonTokenType.Number ? scanner.Value() : throw Described("The metadata property is either not supported by the type or is not the first property in the deserialized JSON object.");
            TypeShape? derived = null;
            foreach (var d in shape.Derived)
                if (d.TypeDiscriminator is not null && d.TypeDiscriminator.ToString() == tag && d.TypeDiscriminator is string == (scanner.Token == JsonTokenType.String)) derived = d.DerivedType == shape.Type ? shape : TypeShape.Of(d.DerivedType, options);
            scanner.Path.RemoveAt(scanner.Path.Count - 1);
            if (derived is null && !shape.IgnoreUnknownTypes)
            {
                scanner.Read();
                throw Described($"Read unrecognized type discriminator id '{tag}'.");
            }
            shape = derived ?? shape;
            _ = shape.Members;
            scanner.Read();
        }
        if (shape.Type.IsAbstract || shape.Type.IsInterface || !shape.CanBuild)
            throw new NotSupportedException($"Deserialization of types without a parameterless constructor, a singular parameterized constructor, or a parameterized constructor annotated with 'JsonConstructorAttribute' is not supported. Type '{shape.Type}'.");

        object? made = null;
        object?[]? arguments = null;
        List<(Member Member, object? Value)>? later = null;
        if (shape.Constructor is null) made = Activator.CreateInstance(shape.Type)!;
        else arguments = (object?[])shape.Arguments!.Clone();
        Entries? extra = null;
        JsonObject? extraNode = null;
        HashSet<Member>? seen = null;
        var path = scanner.Path;

        while (scanner.Token != JsonTokenType.EndObject)
        {
            var name = scanner.Value();
            path.Add(Step(name));
            var member = shape.Find(name);
            scanner.Read();
            if (member is null)
            {
                if (shape.Ignored(name))
                {
                    scanner.Skip();
                }
                else if (shape.Extension is { } extension)
                {
                    if (extension.Type == typeof(JsonObject))
                    {
                        (extraNode ??= new JsonObject())[name] = JsonNode.From(scanner);
                    }
                    else
                    {
                        var entries = extension.Shape(options);
                        if (extra is null) (extra = entries.NewEntries()).Begin(null);
                        extra.Set(name, Value(entries.Item, options.NumberHandling));
                    }
                }
                else if (shape.Disallow)
                {
                    throw new JsonException($"The JSON property '{name}' could not be mapped to any .NET member contained in type '{shape.Type}'.");
                }
                else
                {
                    scanner.Skip();
                }
            }
            else if (!member.CanSet && member.Parameter < 0)
            {
                scanner.Skip();
            }
            else
            {
                var value = Value(member.Shape(options), member.Numbers);
                if (member.Required) (seen ??= []).Add(member);
                if (member.Parameter >= 0) arguments![member.Parameter] = value;
                else if (made is not null) member.Set(made, value);
                else (later ??= []).Add((member, value));
            }
            path.RemoveAt(path.Count - 1);
            scanner.Read();
        }

        var missing = "";
        foreach (var member in shape.Members)
            if (member.Required && seen?.Contains(member) != true) missing += (missing == "" ? "'" : ", '") + member.Name + "'";
        if (missing != "") throw new JsonException($"JSON deserialization for type '{shape.Type}' was missing required properties including: {missing}.");

        made ??= shape.Constructor!.Invoke(arguments);
        if (later is not null)
            foreach (var (member, value) in later) member.Set(made, value);
        if (extra is not null) shape.Extension!.Set(made, extra.Result);
        if (extraNode is not null) shape.Extension!.Set(made, extraNode);
        return made;
    }
}
