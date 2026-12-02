using System.Collections;
using System.Globalization;

namespace System.Text.Json.Nodes;

public struct JsonNodeOptions
{
    public bool PropertyNameCaseInsensitive { get; set; }
}

public abstract class JsonNode
{
    private protected JsonNode()
    {
    }

    public JsonNode? Parent { get; internal set; }
    public JsonNodeOptions? Options { get; internal set; }

    public JsonNode Root
    {
        get
        {
            var node = this;
            while (node.Parent is not null) node = node.Parent;
            return node;
        }
    }

    internal void Adopt(JsonNode? child)
    {
        if (child is null) return;
        if (child.Parent is not null) throw new InvalidOperationException("The node already has a parent.");
        for (var n = this; n is not null; n = n.Parent)
            if (ReferenceEquals(n, child)) throw new InvalidOperationException("A node cycle was detected.");
        child.Parent = this;
    }

    // -- as ----------------------------------------------------------------

    public JsonObject AsObject() => this as JsonObject ?? throw Not("JsonObject");
    public JsonArray AsArray() => this as JsonArray ?? throw Not("JsonArray");
    public JsonValue AsValue() => this as JsonValue ?? throw Not("JsonValue");

    private InvalidOperationException Not(string type) => new($"The node must be of type '{type}'.");

    public virtual T GetValue<T>() => throw Not("JsonValue");

    public virtual JsonNode? this[int index] { get => AsArray()[index]; set => AsArray()[index] = value; }
    public virtual JsonNode? this[string propertyName] { get => AsObject()[propertyName]; set => AsObject()[propertyName] = value; }

    public abstract JsonValueKind GetValueKind();
    public abstract JsonNode DeepClone();
    public abstract void WriteTo(Utf8JsonWriter writer, JsonSerializerOptions? options = null);

    public int GetElementIndex() => (Parent as JsonArray ?? throw Not("JsonArray")).IndexOf(this);

    public string GetPropertyName()
    {
        if (Parent is JsonObject o)
            foreach (var (name, value) in o)
                if (ReferenceEquals(value, this)) return name;
        throw Not("JsonObject");
    }

    public string GetPath() => Parent switch
    {
        null => "$",
        JsonArray a => a.GetPath() + "[" + GetElementIndex() + "]",
        _ => Parent.GetPath() + "." + GetPropertyName(),
    };

    public void ReplaceWith<T>(T value)
    {
        var node = value as JsonNode ?? JsonValue.Create(value);
        if (Parent is JsonArray a) a[GetElementIndex()] = node;
        else if (Parent is JsonObject o) o[GetPropertyName()] = node;
    }

    public static bool DeepEquals(JsonNode? node1, JsonNode? node2) =>
        node1 is null || node2 is null ? node1 is null && node2 is null
            : JsonElement.DeepEquals(JsonDocument.Parse(node1.ToJsonString()).RootElement, JsonDocument.Parse(node2.ToJsonString()).RootElement);

    // -- text --------------------------------------------------------------

    public string ToJsonString(JsonSerializerOptions? options = null)
    {
        var writer = new Utf8JsonWriter(options?.WriterOptions ?? default);
        WriteTo(writer, options);
        return writer.Text;
    }

    public override string ToString()
    {
        if (this is JsonValue && GetValueKind() == JsonValueKind.String) return GetValue<string>();
        var writer = new Utf8JsonWriter(new JsonWriterOptions { Indented = true, Encoder = Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        WriteTo(writer);
        return writer.Text;
    }

    public static JsonNode? Parse(string json, JsonNodeOptions? nodeOptions = null, JsonDocumentOptions documentOptions = default) =>
        From(JsonDocument.Parse(json, documentOptions).RootElement, nodeOptions);

    public static JsonNode? Parse(ReadOnlySpan<byte> utf8Json, JsonNodeOptions? nodeOptions = null, JsonDocumentOptions documentOptions = default) =>
        Parse(Encoding.UTF8.GetString(utf8Json.ToArray()), nodeOptions, documentOptions);

    public static JsonNode? Parse(Stream utf8Json, JsonNodeOptions? nodeOptions = null, JsonDocumentOptions documentOptions = default) =>
        From(JsonDocument.Parse(utf8Json, documentOptions).RootElement, nodeOptions);

    public static JsonNode? Parse(ref Utf8JsonReader reader, JsonNodeOptions? nodeOptions = null) => From(JsonDocument.ParseValue(ref reader).RootElement, nodeOptions);

    internal static JsonNode? From(Scanner scanner) => From(JsonDocument.ParseValue(scanner).RootElement, null);

    internal static JsonNode? From(JsonElement element, JsonNodeOptions? options)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Null or JsonValueKind.Undefined: return null;
            case JsonValueKind.Object:
                var o = new JsonObject(options);
                foreach (var p in element.EnumerateObject()) o[p.Name] = From(p.Value, options);
                return o;
            case JsonValueKind.Array:
                var a = new JsonArray(options);
                foreach (var item in element.EnumerateArray()) a.Add(From(item, options));
                return a;
            default: return new JsonValue<JsonElement>(element) { Options = options };
        }
    }

    // -- conversions -------------------------------------------------------

    public static implicit operator JsonNode(bool value) => JsonValue.Create(value);
    public static implicit operator JsonNode?(bool? value) => JsonValue.Create(value);
    public static implicit operator JsonNode(int value) => JsonValue.Create(value);
    public static implicit operator JsonNode?(int? value) => JsonValue.Create(value);
    public static implicit operator JsonNode(long value) => JsonValue.Create(value);
    public static implicit operator JsonNode?(long? value) => JsonValue.Create(value);
    public static implicit operator JsonNode(double value) => JsonValue.Create(value);
    public static implicit operator JsonNode?(double? value) => JsonValue.Create(value);
    public static implicit operator JsonNode(float value) => JsonValue.Create(value);
    public static implicit operator JsonNode(decimal value) => JsonValue.Create(value);
    public static implicit operator JsonNode?(decimal? value) => JsonValue.Create(value);
    public static implicit operator JsonNode(DateTime value) => JsonValue.Create(value);
    public static implicit operator JsonNode(DateTimeOffset value) => JsonValue.Create(value);
    public static implicit operator JsonNode(Guid value) => JsonValue.Create(value);
    public static implicit operator JsonNode?(string? value) => JsonValue.Create(value);

    public static explicit operator bool(JsonNode value) => value.GetValue<bool>();
    public static explicit operator int(JsonNode value) => value.GetValue<int>();
    public static explicit operator int?(JsonNode? value) => value?.GetValue<int>();
    public static explicit operator long(JsonNode value) => value.GetValue<long>();
    public static explicit operator double(JsonNode value) => value.GetValue<double>();
    public static explicit operator double?(JsonNode? value) => value?.GetValue<double>();
    public static explicit operator float(JsonNode value) => value.GetValue<float>();
    public static explicit operator decimal(JsonNode value) => value.GetValue<decimal>();
    public static explicit operator DateTime(JsonNode value) => value.GetValue<DateTime>();
    public static explicit operator Guid(JsonNode value) => value.GetValue<Guid>();
    public static explicit operator string?(JsonNode? value) => value?.GetValue<string>();
}

public abstract class JsonValue : JsonNode
{
    private protected JsonValue()
    {
    }

    public static JsonValue Create(bool value, JsonNodeOptions? options = null) => new JsonValue<bool>(value);
    public static JsonValue? Create(bool? value, JsonNodeOptions? options = null) => value is null ? null : Create(value.Value);
    public static JsonValue Create(int value, JsonNodeOptions? options = null) => new JsonValue<int>(value);
    public static JsonValue? Create(int? value, JsonNodeOptions? options = null) => value is null ? null : Create(value.Value);
    public static JsonValue Create(long value, JsonNodeOptions? options = null) => new JsonValue<long>(value);
    public static JsonValue? Create(long? value, JsonNodeOptions? options = null) => value is null ? null : Create(value.Value);
    public static JsonValue Create(double value, JsonNodeOptions? options = null) => new JsonValue<double>(value);
    public static JsonValue? Create(double? value, JsonNodeOptions? options = null) => value is null ? null : Create(value.Value);
    public static JsonValue Create(float value, JsonNodeOptions? options = null) => new JsonValue<float>(value);
    public static JsonValue Create(decimal value, JsonNodeOptions? options = null) => new JsonValue<decimal>(value);
    public static JsonValue? Create(decimal? value, JsonNodeOptions? options = null) => value is null ? null : Create(value.Value);
    public static JsonValue Create(DateTime value, JsonNodeOptions? options = null) => new JsonValue<DateTime>(value);
    public static JsonValue Create(DateTimeOffset value, JsonNodeOptions? options = null) => new JsonValue<DateTimeOffset>(value);
    public static JsonValue Create(Guid value, JsonNodeOptions? options = null) => new JsonValue<Guid>(value);
    public static JsonValue? Create(string? value, JsonNodeOptions? options = null) => value is null ? null : new JsonValue<string>(value);
    public static JsonValue? Create(JsonElement value, JsonNodeOptions? options = null) => value.ValueKind == JsonValueKind.Null ? null : new JsonValue<JsonElement>(value);
    public static JsonValue? Create<T>(T? value, JsonNodeOptions? options = null) => value is null ? null : new JsonValue<T>(value);

    public abstract bool TryGetValue<T>(out T? value);

    public override T GetValue<T>() => TryGetValue<T>(out var value) ? value!
        : throw new InvalidOperationException($"An element of type '{GetValueKind()}' cannot be converted to a '{typeof(T)}'.");
}

internal sealed class JsonValue<TValue>(TValue value) : JsonValue
{
    public override bool TryGetValue<T>(out T? result) where T : default
    {
        if (value is T same)
        {
            result = same;
            return true;
        }
        // A parsed number can be any number; one that was given is what it was given as.
        if (value is JsonElement element)
        {
            try
            {
                if (element.Deserialize(typeof(T)) is T read && !(typeof(T) == typeof(object)))
                {
                    result = read;
                    return true;
                }
            }
            catch (JsonException)
            {
            }
        }
        result = default;
        return false;
    }

    public override JsonValueKind GetValueKind() => value is JsonElement element ? element.ValueKind : JsonDocument.Parse(ToJsonString()).RootElement.ValueKind;
    public override JsonNode DeepClone() => new JsonValue<TValue>(value) { Options = Options };

    public override void WriteTo(Utf8JsonWriter writer, JsonSerializerOptions? options = null)
    {
        if (value is JsonElement element) element.WriteTo(writer);
        else JsonSerializer.Serialize(writer, value, options);
    }
}

public sealed class JsonArray : JsonNode, IList<JsonNode?>
{
    private readonly List<JsonNode?> _items = [];

    public JsonArray(JsonNodeOptions? options = null) => Options = options;

    public JsonArray(params JsonNode?[] items)
    {
        foreach (var item in items) Add(item);
    }

    public JsonArray(params ReadOnlySpan<JsonNode?> items)
    {
        for (int n = 0; n < items.Length; n++) Add(items[n]);
    }

    public static JsonArray? Create(JsonElement element, JsonNodeOptions? options = null) => From(element, options) as JsonArray;

    public int Count => _items.Count;
    bool ICollection<JsonNode?>.IsReadOnly => false;

    public override JsonNode? this[int index]
    {
        get => _items[index];
        set
        {
            var old = _items[index];
            if (ReferenceEquals(old, value)) return;
            Adopt(value);
            if (old is not null) old.Parent = null;
            _items[index] = value;
        }
    }

    public void Add(JsonNode? item)
    {
        Adopt(item);
        _items.Add(item);
    }

    public void Add<T>(T? value) => Add(value as JsonNode ?? JsonValue.Create(value));

    public void Insert(int index, JsonNode? item)
    {
        Adopt(item);
        _items.Insert(index, item);
    }

    public bool Remove(JsonNode? item)
    {
        var index = _items.IndexOf(item);
        if (index < 0) return false;
        RemoveAt(index);
        return true;
    }

    public void RemoveAt(int index)
    {
        var old = _items[index];
        if (old is not null) old.Parent = null;
        _items.RemoveAt(index);
    }

    public void Clear()
    {
        foreach (var item in _items)
            if (item is not null) item.Parent = null;
        _items.Clear();
    }

    public bool Contains(JsonNode? item) => _items.Contains(item);
    public int IndexOf(JsonNode? item) => _items.IndexOf(item);
    void ICollection<JsonNode?>.CopyTo(JsonNode?[] array, int index) => _items.CopyTo(array, index);
    public IEnumerator<JsonNode?> GetEnumerator() => _items.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public IEnumerable<T> GetValues<T>()
    {
        foreach (var item in _items) yield return item is null ? default! : item.GetValue<T>();
    }

    public override JsonValueKind GetValueKind() => JsonValueKind.Array;

    public override JsonNode DeepClone()
    {
        var copy = new JsonArray(Options);
        foreach (var item in _items) copy.Add(item?.DeepClone());
        return copy;
    }

    public override void WriteTo(Utf8JsonWriter writer, JsonSerializerOptions? options = null)
    {
        writer.WriteStartArray();
        foreach (var item in _items)
        {
            if (item is null) writer.WriteNullValue();
            else item.WriteTo(writer, options);
        }
        writer.WriteEndArray();
    }
}

public sealed class JsonObject : JsonNode, IDictionary<string, JsonNode?>
{
    // In the order they were added, and by name.
    private readonly List<string> _names = [];
    private readonly Dictionary<string, JsonNode?> _values;

    public JsonObject(JsonNodeOptions? options = null)
    {
        Options = options;
        _values = new Dictionary<string, JsonNode?>(options?.PropertyNameCaseInsensitive == true ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }

    public JsonObject(IEnumerable<KeyValuePair<string, JsonNode?>> properties, JsonNodeOptions? options = null) : this(options)
    {
        foreach (var (name, value) in properties) Add(name, value);
    }

    public static JsonObject? Create(JsonElement element, JsonNodeOptions? options = null) => From(element, options) as JsonObject;

    public int Count => _names.Count;
    bool ICollection<KeyValuePair<string, JsonNode?>>.IsReadOnly => false;
    ICollection<string> IDictionary<string, JsonNode?>.Keys => _names;
    ICollection<JsonNode?> IDictionary<string, JsonNode?>.Values => _names.ConvertAll(n => _values[n]);

    public override JsonNode? this[string propertyName]
    {
        get => _values.TryGetValue(propertyName, out var value) ? value : null;
        set
        {
            if (_values.TryGetValue(propertyName, out var old))
            {
                if (ReferenceEquals(old, value)) return;
                Adopt(value);
                if (old is not null) old.Parent = null;
            }
            else
            {
                Adopt(value);
                _names.Add(propertyName);
            }
            _values[propertyName] = value;
        }
    }

    public void Add(string propertyName, JsonNode? value)
    {
        if (_values.ContainsKey(propertyName)) throw new ArgumentException($"An item with the same key has already been added. Key: {propertyName}");
        this[propertyName] = value;
    }

    public void Add(KeyValuePair<string, JsonNode?> property) => Add(property.Key, property.Value);

    public bool Remove(string propertyName)
    {
        if (!_values.TryGetValue(propertyName, out var old)) return false;
        if (old is not null) old.Parent = null;
        _values.Remove(propertyName);
        _names.RemoveAll(n => _values.Comparer.Equals(n, propertyName));
        return true;
    }

    bool ICollection<KeyValuePair<string, JsonNode?>>.Remove(KeyValuePair<string, JsonNode?> item) => _values.TryGetValue(item.Key, out var v) && ReferenceEquals(v, item.Value) && Remove(item.Key);
    bool ICollection<KeyValuePair<string, JsonNode?>>.Contains(KeyValuePair<string, JsonNode?> item) => _values.TryGetValue(item.Key, out var v) && ReferenceEquals(v, item.Value);

    void ICollection<KeyValuePair<string, JsonNode?>>.CopyTo(KeyValuePair<string, JsonNode?>[] array, int index)
    {
        foreach (var entry in this) array[index++] = entry;
    }

    public void Clear()
    {
        foreach (var value in _values.Values)
            if (value is not null) value.Parent = null;
        _values.Clear();
        _names.Clear();
    }

    public bool ContainsKey(string propertyName) => _values.ContainsKey(propertyName);
    public bool TryGetPropertyValue(string propertyName, out JsonNode? jsonNode) => _values.TryGetValue(propertyName, out jsonNode);
    bool IDictionary<string, JsonNode?>.TryGetValue(string propertyName, out JsonNode? value) => _values.TryGetValue(propertyName, out value);

    public IEnumerator<KeyValuePair<string, JsonNode?>> GetEnumerator()
    {
        foreach (var name in _names) yield return new KeyValuePair<string, JsonNode?>(name, _values[name]);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public override JsonValueKind GetValueKind() => JsonValueKind.Object;

    public override JsonNode DeepClone()
    {
        var copy = new JsonObject(Options);
        foreach (var name in _names) copy[name] = _values[name]?.DeepClone();
        return copy;
    }

    public override void WriteTo(Utf8JsonWriter writer, JsonSerializerOptions? options = null)
    {
        writer.WriteStartObject();
        foreach (var name in _names)
        {
            writer.WritePropertyName(name);
            if (_values[name] is { } value) value.WriteTo(writer, options);
            else writer.WriteNullValue();
        }
        writer.WriteEndObject();
    }
}
