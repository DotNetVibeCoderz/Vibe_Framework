using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace System.Text.Json;

internal enum Kind
{
    Object, Any, String, Char, Bool, SByte, Byte, Int16, UInt16, Int32, UInt32, Int64, UInt64, Single, Double, Decimal,
    DateTime, DateTimeOffset, DateOnly, TimeOnly, TimeSpan, Guid, Uri, Version, Bytes, Enum, Nullable, List, Dictionary, Pair,
    Element, Document, Node,
}

/// <summary>
/// What a collection is built into. The runtime erases a List&lt;int&gt; to a
/// List, so the typed work is done by a class of ours that keeps its T.
/// </summary>
internal enum Target
{
    List, Array, HashSet, Queue, Stack, Custom,
}

internal abstract class Items
{
    internal abstract void Add(object? item);
    internal abstract object Finish(Target target, Type type);
    internal abstract IEnumerator Each(object collection);
}

internal sealed class Items<T> : Items
{
    private readonly List<T> _items = [];

    internal override void Add(object? item) => _items.Add((T)item!);

    internal override object Finish(Target target, Type type)
    {
        switch (target)
        {
            case Target.List: return _items;
            case Target.Array: return _items.ToArray();
            case Target.HashSet: return new HashSet<T>(_items);
            case Target.Queue: return new Queue<T>(_items);
            case Target.Stack: return new Stack<T>(_items);
        }
        var made = (ICollection<T>)Activator.CreateInstance(type)!;
        foreach (var item in _items) made.Add(item);
        return made;
    }

    internal override IEnumerator Each(object collection)
    {
        foreach (var item in (IEnumerable<T>)collection) yield return item;
    }
}

internal abstract class Entries
{
    internal abstract void Begin(Type? custom);
    internal abstract void Set(object key, object? value);
    internal abstract object Result { get; }
    internal abstract IEnumerator<(object Key, object? Value)> Each(object dictionary);
    internal abstract object Pair(object? key, object? value);
    internal abstract (object? Key, object? Value) Split(object pair);
}

internal sealed class Entries<TKey, TValue> : Entries where TKey : notnull
{
    private IDictionary<TKey, TValue> _entries = null!;

    internal override void Begin(Type? custom) =>
        _entries = custom is null ? new Dictionary<TKey, TValue>() : (IDictionary<TKey, TValue>)Activator.CreateInstance(custom)!;

    internal override void Set(object key, object? value) => _entries[(TKey)key] = (TValue)value!;
    internal override object Result => _entries;

    internal override IEnumerator<(object Key, object? Value)> Each(object dictionary)
    {
        foreach (var entry in (IEnumerable<KeyValuePair<TKey, TValue>>)dictionary) yield return (entry.Key, entry.Value);
    }

    internal override object Pair(object? key, object? value) => new KeyValuePair<TKey, TValue>((TKey)key!, (TValue)value!);

    internal override (object? Key, object? Value) Split(object pair)
    {
        var typed = (KeyValuePair<TKey, TValue>)pair;
        return (typed.Key, typed.Value);
    }
}

internal sealed class Member
{
    internal required string ClrName;
    internal required string Name;
    internal required Type Type;
    internal PropertyInfo? Property;
    internal FieldInfo? Field;
    internal bool CanGet;
    internal bool CanSet;
    internal bool Required;
    internal int Order;
    internal int Parameter = -1;
    internal JsonIgnoreCondition Ignore;
    internal JsonNumberHandling Numbers;
    internal object? Default;
    internal JsonConverter? OwnConverter;
    private TypeShape? _shape;

    internal TypeShape Shape(JsonSerializerOptions options) =>
        _shape ??= OwnConverter is null ? TypeShape.Of(Type, options) : TypeShape.With(OwnConverter, Type, options);

    internal object? Get(object from) => Property is not null ? Property.GetValue(from) : Field!.GetValue(from);

    internal void Set(object on, object? value)
    {
        if (Property is not null) Property.SetValue(on, value);
        else Field!.SetValue(on, value);
    }
}

/// <summary>How one type is written and read under one set of options.</summary>
internal sealed class TypeShape
{
    private static readonly Dictionary<Type, Kind> Simple = new()
    {
        [typeof(object)] = Kind.Any, [typeof(string)] = Kind.String, [typeof(char)] = Kind.Char, [typeof(bool)] = Kind.Bool,
        [typeof(sbyte)] = Kind.SByte, [typeof(byte)] = Kind.Byte, [typeof(short)] = Kind.Int16, [typeof(ushort)] = Kind.UInt16,
        [typeof(int)] = Kind.Int32, [typeof(uint)] = Kind.UInt32, [typeof(long)] = Kind.Int64, [typeof(ulong)] = Kind.UInt64,
        [typeof(float)] = Kind.Single, [typeof(double)] = Kind.Double, [typeof(decimal)] = Kind.Decimal,
        [typeof(DateTime)] = Kind.DateTime, [typeof(DateTimeOffset)] = Kind.DateTimeOffset, [typeof(DateOnly)] = Kind.DateOnly,
        [typeof(TimeOnly)] = Kind.TimeOnly, [typeof(TimeSpan)] = Kind.TimeSpan, [typeof(Guid)] = Kind.Guid,
        [typeof(Uri)] = Kind.Uri, [typeof(Version)] = Kind.Version, [typeof(byte[])] = Kind.Bytes,
        [typeof(JsonElement)] = Kind.Element, [typeof(JsonDocument)] = Kind.Document, [typeof(JsonNode)] = Kind.Node,
        [typeof(JsonObject)] = Kind.Node, [typeof(JsonArray)] = Kind.Node, [typeof(JsonValue)] = Kind.Node,
    };

    internal readonly Type Type;
    internal readonly JsonSerializerOptions Options;
    internal Kind Kind;
    internal JsonConverter? Converter;
    internal bool TakesNull;

    // A collection: its items, and what it is made into.
    internal Type? ItemType;
    internal Type? KeyType;
    internal Target Target;
    internal Type? CustomType;
    internal bool CanBuild = true;
    private Type? _maker;
    private Items? _items;
    private Entries? _entries;
    private TypeShape? _item;
    private TypeShape? _asObject;
    private HashSet<string>? _ignored;

    // An object.
    private List<Member>? _members;
    private Dictionary<string, Member>? _byName;
    internal ConstructorInfo? Constructor;
    internal object?[]? Arguments;
    internal Member? Extension;
    internal bool Disallow;
    internal string Discriminator = "$type";
    internal bool IgnoreUnknownTypes;
    internal List<JsonDerivedTypeAttribute>? Derived;

    private TypeShape(Type type, JsonSerializerOptions options)
    {
        Type = type;
        Options = options;
        TakesNull = !type.IsValueType;
    }

    internal static TypeShape With(JsonConverter converter, Type type, JsonSerializerOptions options)
    {
        var shape = new TypeShape(type, options);
        var inner = Nullable.GetUnderlyingType(type);
        if (inner is not null && !converter.CanConvert(type))
        {
            shape.Kind = Kind.Nullable;
            shape.TakesNull = true;
            shape._item = With(converter, inner, options);
            return shape;
        }
        if (converter is JsonConverterFactory factory)
            converter = factory.CreateConverter(type, options) ?? throw new InvalidOperationException($"The converter '{factory.GetType()}' cannot return a null value.");
        shape.Converter = converter;
        return shape;
    }

    internal static TypeShape Of(Type type, JsonSerializerOptions options)
    {
        // A list asked for its own type answers with the open List<>, which
        // equals every List<T>: it must neither find their shape nor be found.
        if (type.IsGenericTypeDefinition)
        {
            var open = new TypeShape(type, options);
            open.Describe();
            return open;
        }
        if (options.Shapes.TryGetValue(type, out var known)) return known;
        var shape = Make(type, options);
        options.Shapes[type] = shape;
        return shape;
    }

    private static TypeShape Make(Type type, JsonSerializerOptions options)
    {
        foreach (var converter in options.Converters)
            if (converter.CanConvert(type)) return With(converter, type, options);
        var own = type.GetCustomAttribute<JsonConverterAttribute>();
        if (own is not null) return With(FromAttribute(own, type), type, options);
        var shape = new TypeShape(type, options);
        shape.Describe();
        return shape;
    }

    private static JsonConverter FromAttribute(JsonConverterAttribute attribute, Type type)
    {
        var converter = attribute.ConverterType is null ? attribute.CreateConverter(type) : (JsonConverter?)Activator.CreateInstance(attribute.ConverterType);
        return converter ?? throw new InvalidOperationException($"The converter specified on '{type}' does not derive from JsonConverter or have a public parameterless constructor.");
    }

    /// <summary>
    /// What a value of this type is written as where <c>object</c> is declared:
    /// its nearest base type that names derived types, so the discriminator is kept.
    /// </summary>
    internal TypeShape AsObject => _asObject ??= FindAsObject();

    private TypeShape FindAsObject()
    {
        if (Kind != Kind.Object || Converter is not null || Type.IsValueType) return this;
        _ = Members;
        if (Derived is not null) return this;
        for (var above = Type.BaseType; above is not null && above != typeof(object); above = above.BaseType)
        {
            if (!above.IsDefined(typeof(JsonDerivedTypeAttribute), false)) continue;
            var shape = Of(above, Options);
            _ = shape.Members;
            if (shape.Derived?.Exists(d => d.DerivedType == Type) == true) return shape;
        }
        return this;
    }

    /// <summary>Whether a property of this name is there but not for JSON: it is not extension data.</summary>
    internal bool Ignored(string name) => _ignored?.Contains(name) == true;

    internal TypeShape Item => _item ??= Of(ItemType!, Options);

    // Runs the typed part. A new one per collection being read: they nest.
    internal Items NewItems() => (Items)Activator.CreateInstance(_maker ??= typeof(Items<>).MakeGenericType(ItemType!))!;
    internal Items SharedItems => _items ??= NewItems();
    internal Entries NewEntries() => (Entries)Activator.CreateInstance(_maker ??= typeof(Entries<,>).MakeGenericType(KeyType!, ItemType!))!;
    internal Entries SharedEntries => _entries ??= NewEntries();

    private void Describe()
    {
        var type = Type;
        if (!type.IsGenericTypeDefinition && Simple.TryGetValue(type, out var kind))
        {
            Kind = kind;
            return;
        }
        if (type.IsEnum)
        {
            Kind = Kind.Enum;
            return;
        }
        if (type.IsArray)
        {
            Kind = Kind.List;
            Target = Target.Array;
            ItemType = type.GetElementType() ?? typeof(object);
            return;
        }
        var inner = Nullable.GetUnderlyingType(type);
        if (inner is not null)
        {
            Kind = Kind.Nullable;
            TakesNull = true;
            ItemType = inner;
            return;
        }
        if (type.IsGenericType && Framework(type)) return;
        if (Inherited(type)) return;
        Kind = Kind.Object;
    }

    private static Type Argument(Type type, int index)
    {
        if (type.IsGenericTypeDefinition) return typeof(object);
        return type.GetGenericArguments()[index];
    }

    private bool Framework(Type type)
    {
        var ns = type.Namespace;
        if (ns is null || !ns.StartsWith("System", StringComparison.Ordinal)) return false;
        switch (type.Name)
        {
            case "KeyValuePair`2":
                Kind = Kind.Pair;
                break;
            case "Dictionary`2" or "IDictionary`2" or "IReadOnlyDictionary`2":
                Kind = Kind.Dictionary;
                break;
            case "SortedDictionary`2" or "SortedList`2" or "ConcurrentDictionary`2":
                Kind = Kind.Dictionary;
                CustomType = type;
                break;
            case "ReadOnlyDictionary`2" or "ImmutableDictionary`2" or "ImmutableSortedDictionary`2":
                Kind = Kind.Dictionary;
                CanBuild = false;
                break;
            case "List`1" or "IList`1" or "ICollection`1" or "IEnumerable`1" or "IReadOnlyList`1" or "IReadOnlyCollection`1":
                Kind = Kind.List;
                Target = Target.List;
                break;
            case "HashSet`1" or "ISet`1" or "IReadOnlySet`1":
                Kind = Kind.List;
                Target = Target.HashSet;
                break;
            case "Queue`1":
                Kind = Kind.List;
                Target = Target.Queue;
                break;
            case "Stack`1":
                Kind = Kind.List;
                Target = Target.Stack;
                break;
            case "SortedSet`1" or "Collection`1" or "ObservableCollection`1":
                Kind = Kind.List;
                Target = Target.Custom;
                break;
            default:
                return false;
        }
        if (Kind is Kind.Pair or Kind.Dictionary)
        {
            KeyType = Argument(type, 0);
            ItemType = Argument(type, 1);
        }
        else
        {
            ItemType = Argument(type, 0);
        }
        return true;
    }

    // A class derived from a collection, or one that enumerates.
    private bool Inherited(Type type)
    {
        for (var t = type.BaseType; t is not null && t != typeof(object); t = t.BaseType)
        {
            if (!t.IsGenericType || !Framework(t)) continue;
            if (Kind == Kind.Dictionary) CustomType = type;
            else Target = Target.Custom;
            return true;
        }
        if (!typeof(IEnumerable).IsAssignableFrom(type)) return false;
        Type? items = null;
        foreach (var face in type.GetInterfaces())
        {
            if (!face.IsGenericType) continue;
            if (face.Name == "IDictionary`2")
            {
                Kind = Kind.Dictionary;
                KeyType = Argument(face, 0);
                ItemType = Argument(face, 1);
                CustomType = type;
                return true;
            }
            if (face.Name == "ICollection`1") Target = Target.Custom;
            if (face.Name == "IEnumerable`1") items = Argument(face, 0);
        }
        Kind = Kind.List;
        ItemType = items ?? typeof(object);
        CanBuild = Target == Target.Custom || type == typeof(IEnumerable) || type == typeof(ICollection) || type == typeof(IList);
        return true;
    }

    internal List<Member> Members
    {
        get
        {
            if (_members is null) FindMembers();
            return _members!;
        }
    }

    internal Member? Find(string name)
    {
        if (_members is null) FindMembers();
        return _byName!.TryGetValue(name, out var member) ? member : null;
    }

    private void FindMembers()
    {
        _members = [];
        _byName = new Dictionary<string, Member>(Options.PropertyNameCaseInsensitive ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        Disallow = (Type.GetCustomAttribute<JsonUnmappedMemberHandlingAttribute>()?.UnmappedMemberHandling ?? Options.UnmappedMemberHandling) == JsonUnmappedMemberHandling.Disallow;
        var numbers = Type.GetCustomAttribute<JsonNumberHandlingAttribute>()?.Handling ?? Options.NumberHandling;

        var derived = new List<JsonDerivedTypeAttribute>();
        foreach (var a in Type.GetCustomAttributes(typeof(JsonDerivedTypeAttribute), false)) derived.Add((JsonDerivedTypeAttribute)a);
        if (derived.Count > 0) Derived = derived;
        var polymorphic = Type.GetCustomAttribute<JsonPolymorphicAttribute>();
        if (polymorphic is not null)
        {
            Discriminator = polymorphic.TypeDiscriminatorPropertyName ?? Discriminator;
            IgnoreUnknownTypes = polymorphic.IgnoreUnrecognizedTypeDiscriminators;
        }

        const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        var seen = new HashSet<string>();
        // An interface inherits without having a base type.
        var levels = new List<Type>();
        for (var t = Type; t is not null && t != typeof(object) && t != typeof(ValueType); t = t.BaseType) levels.Add(t);
        if (Type.IsInterface) levels.AddRange(Type.GetInterfaces());
        foreach (var level in levels)
        {
            foreach (var property in level.GetProperties(Declared))
            {
                if (property.GetIndexParameters().Length > 0) continue;
                var getter = property.GetMethod;
                var setter = property.SetMethod;
                if (getter is { IsStatic: true } || setter is { IsStatic: true }) continue;
                var included = property.IsDefined(typeof(JsonIncludeAttribute), false);
                var get = getter is not null && (getter.IsPublic || included);
                var set = setter is not null && (setter.IsPublic || included);
                if (!get && !set) continue;
                if (!seen.Add(property.Name)) continue;
                Include(property, property.PropertyType, numbers, member =>
                {
                    member.Property = property;
                    member.CanGet = get && !(Options.IgnoreReadOnlyProperties && setter is null && !included);
                    member.CanSet = set;
                });
            }
            foreach (var field in level.GetFields(Declared))
            {
                if (field.Name.StartsWith('<') || field.IsStatic) continue;
                var included = field.IsDefined(typeof(JsonIncludeAttribute), false);
                if (!included && !(Options.IncludeFields && field.IsPublic)) continue;
                if (!seen.Add(field.Name)) continue;
                Include(field, field.FieldType, numbers, member =>
                {
                    member.Field = field;
                    member.CanGet = true;
                    member.CanSet = !field.IsInitOnly;
                });
            }
        }
        var ordered = false;
        foreach (var m in _members) ordered |= m.Order != 0;
        if (ordered) _members = _members.OrderBy(m => m.Order).ToList();
        foreach (var m in _members)
            if (!_byName.TryAdd(m.Name, m))
                throw new InvalidOperationException($"The JSON property name for '{Type}.{m.ClrName}' collides with another property.");
        FindConstructor();
    }

    private void Include(MemberInfo info, Type type, JsonNumberHandling numbers, Action<Member> fill)
    {
        var ignore = info.GetCustomAttribute<JsonIgnoreAttribute>();
        if (ignore?.Condition == JsonIgnoreCondition.Always)
        {
            (_ignored ??= []).Add(info.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? Options.PropertyNamingPolicy?.ConvertName(info.Name) ?? info.Name);
            return;
        }
        var converter = info.GetCustomAttribute<JsonConverterAttribute>();
        var member = new Member
        {
            ClrName = info.Name,
            Name = info.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? Options.PropertyNamingPolicy?.ConvertName(info.Name) ?? info.Name,
            Type = type,
            Ignore = ignore?.Condition ?? Options.DefaultIgnoreCondition,
            Order = info.GetCustomAttribute<JsonPropertyOrderAttribute>()?.Order ?? 0,
            Numbers = info.GetCustomAttribute<JsonNumberHandlingAttribute>()?.Handling ?? numbers,
            Required = info.IsDefined(typeof(JsonRequiredAttribute), false) || info.IsDefined(typeof(RequiredMemberAttribute), false),
            OwnConverter = converter is null ? null : FromAttribute(converter, type),
        };
        fill(member);
        if (member.Ignore == JsonIgnoreCondition.WhenWriting) member.CanGet = false;
        if (member.Ignore == JsonIgnoreCondition.WhenReading) member.CanSet = false;
        if (member.Ignore == JsonIgnoreCondition.WhenWritingDefault && type.IsValueType && Nullable.GetUnderlyingType(type) is null)
            member.Default = Activator.CreateInstance(type);
        if (info.IsDefined(typeof(JsonExtensionDataAttribute), false)) Extension = member;
        else _members!.Add(member);
    }

    private void FindConstructor()
    {
        if (Type.IsInterface || Type.IsAbstract) return;
        ConstructorInfo? only = null;
        var count = 0;
        foreach (var c in Type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
        {
            if (c.IsDefined(typeof(JsonConstructorAttribute), false))
            {
                only = c;
                count = 1;
                break;
            }
            if (!c.IsPublic) continue;
            if (c.GetParameters().Length == 0)
            {
                only = null;
                count = 0;
                if (!Array.Exists(Type.GetConstructors(), x => x.IsDefined(typeof(JsonConstructorAttribute), false))) return;
                continue;
            }
            only = c;
            count++;
        }
        if (Type.IsValueType && only?.IsDefined(typeof(JsonConstructorAttribute), false) != true) return;
        if (count != 1)
        {
            CanBuild = false;
            return;
        }
        Constructor = only;
        var parameters = only!.GetParameters();
        Arguments = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            var p = parameters[i];
            Arguments[i] = p.HasDefaultValue ? p.DefaultValue
                : p.ParameterType.IsValueType && Nullable.GetUnderlyingType(p.ParameterType) is null ? Activator.CreateInstance(p.ParameterType) : null;
            var member = _members!.Find(m => string.Equals(m.ClrName, p.Name, StringComparison.OrdinalIgnoreCase));
            if (member is null)
                throw new InvalidOperationException($"Each parameter in the deserialization constructor on type '{Type}' must bind to an object property or field on deserialization. Each parameter name must match with a property or field on the object. Fields are only considered when 'JsonSerializerOptions.IncludeFields' is enabled. The match can be case-insensitive.");
            member.Parameter = i;
        }
    }
}
