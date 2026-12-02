using System.ComponentModel;
using System.Reflection;
using Microsoft.AspNetCore.Components.Rendering;
using Rustzor.Interop;

namespace Microsoft.AspNetCore.Components;

/// <summary>
/// Keeps an app's state across a rebuild under <c>rustzor serve</c>: before the
/// page reloads, the fields of every live component and service of the app's
/// own assemblies are written down; after it, a component of the same type in
/// the same place, and a service of the same type, gets them back once it has
/// initialised.
/// </summary>
/// <remarks>
/// What is kept: fields of numbers, text, enums, dates, <c>Guid</c>s, and arrays,
/// lists, dictionaries and plain classes of those, including the backing
/// fields of properties. Not kept: parameters (the parent gives them again),
/// injected services, delegates, element and component references, and a
/// field whose type changed in the rebuild. A field that cannot be read back
/// keeps the value the new code gave it.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class HotReload
{
    private static Dictionary<string, JsonValue>? _components;
    private static Dictionary<string, JsonValue>? _services;

    /// <summary>Called by the development server's page script before it reloads.</summary>
    public static string Capture()
    {
        var w = new JsonWriter();
        w.BeginObject().Name("components").BeginObject();
        var renderer = Renderer.CurrentOrNull;
        if (renderer is not null)
        {
            foreach (var state in renderer.LiveComponents)
                if (IsAppType(state.Component.GetType())) Write(w.Name(state.HotKey), state.Component);
        }
        w.EndObject().Name("services").BeginObject();
        if (renderer is not null)
        {
            foreach (var service in renderer.Services.CreatedInstances())
                if (IsAppType(service.GetType())) Write(w.Name(service.GetType().FullName!), service);
        }
        w.EndObject().EndObject();
        return w.ToString();
    }

    /// <summary>Called before <c>Main</c> after a reload, with what <see cref="Capture"/> wrote.</summary>
    public static string? Restore(string json)
    {
        var all = JsonValue.Parse(json);
        _components = Entries(all["components"]);
        _services = Entries(all["services"]);
        return (_components.Count + _services.Count).ToString();
    }

    /// <summary>Gives a component what it had before, once. True if it got anything.</summary>
    internal static bool Apply(ComponentState state)
    {
        if (_components is null || !_components.Remove(state.HotKey, out var saved)) return false;
        return Read(saved, state.Component);
    }

    internal static void ApplyService(object instance)
    {
        if (_services is null || !IsAppType(instance.GetType())) return;
        if (_services.Remove(instance.GetType().FullName!, out var saved)) Read(saved, instance);
    }

    private static Dictionary<string, JsonValue> Entries(JsonValue v)
    {
        var map = new Dictionary<string, JsonValue>();
        if (v.Kind == JsonKind.Object)
            foreach (var key in v.Keys) map[key] = v[key];
        return map;
    }

    /// <summary>{ "type": full name, "fields": { name: [field type, value] } }</summary>
    private static void Write(JsonWriter w, object target)
    {
        w.BeginObject().Prop("type", target.GetType().FullName).Name("fields").BeginObject();
        foreach (var f in Fields(target.GetType()))
        {
            string json;
            try
            {
                json = Json.Serialize(f.GetValue(target));
            }
            catch
            {
                continue;
            }
            w.Name(f.DeclaringType!.Name + "." + f.Name).BeginArray().String(f.FieldType.FullName).Raw(json).EndArray();
        }
        w.EndObject().EndObject();
    }

    private static bool Read(JsonValue saved, object target)
    {
        if (saved["type"].AsString() != target.GetType().FullName) return false;
        var fields = saved["fields"];
        var any = false;
        foreach (var f in Fields(target.GetType()))
        {
            var entry = fields[f.DeclaringType!.Name + "." + f.Name];
            if (entry.Kind != JsonKind.Array || entry[0].AsString() != f.FieldType.FullName) continue;
            try
            {
                var value = entry[1];
                f.SetValue(target, value.Kind == JsonKind.Null ? null : Json.FromJson(value, f.FieldType));
                any = true;
            }
            catch
            {
                // The new code's value stays.
            }
        }
        return any;
    }

    /// <summary>The app's own assemblies, not the framework's.</summary>
    private static bool IsAppType(Type type)
    {
        var name = type.Assembly.GetName().Name ?? "";
        return !(name.StartsWith("Microsoft.", StringComparison.Ordinal) || name.StartsWith("System", StringComparison.Ordinal)
            || name.StartsWith("Rustzor.", StringComparison.Ordinal) || name.StartsWith("RustBCL", StringComparison.Ordinal)
            || name is "mscorlib" or "netstandard");
    }

    private static readonly Dictionary<Type, List<FieldInfo>> FieldCache = new();

    private static List<FieldInfo> Fields(Type type)
    {
        if (FieldCache.TryGetValue(type, out var list)) return list;
        list = new List<FieldInfo>();
        for (var t = type; t is not null && IsAppType(t); t = t.BaseType)
        {
            foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if (Keeps(f)) list.Add(f);
        }
        return FieldCache[type] = list;
    }

    private static bool Keeps(FieldInfo f)
    {
        if (f.IsLiteral || !Plain(f.FieldType, 0)) return false;
        // `<Name>k__BackingField`: the property says whether it is a parameter.
        if (f.Name.StartsWith('<'))
        {
            var end = f.Name.IndexOf('>');
            var property = end > 1 ? f.DeclaringType!.GetProperty(f.Name[1..end], BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) : null;
            if (property is not null && property.GetCustomAttributes(true).Any(a =>
                    a is ParameterAttribute or CascadingParameterAttribute or InjectAttribute or SupplyParameterFromQueryAttribute))
                return false;
        }
        return true;
    }

    /// <summary>Whether values of a type can be written as JSON and read back.</summary>
    private static bool Plain(Type t, int depth)
    {
        if (depth > 4) return false;
        var inner = Nullable.GetUnderlyingType(t);
        if (inner is not null) return Plain(inner, depth);
        if (t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal) || t == typeof(DateTime)
            || t == typeof(DateTimeOffset) || t == typeof(TimeSpan) || t == typeof(Guid))
            return true;
        if (t.IsArray) return t.GetArrayRank() == 1 && Plain(t.GetElementType()!, depth + 1);
        if (t.IsGenericType)
        {
            var open = t.GetGenericTypeDefinition();
            var args = t.GetGenericArguments();
            if (open == typeof(List<>)) return Plain(args[0], depth + 1);
            if (open == typeof(Dictionary<,>)) return args[0] == typeof(string) && Plain(args[1], depth + 1);
            return false;
        }
        // A plain class or struct of the app's: its public properties are what
        // JSON keeps, so its type must have nothing else that matters to it.
        if (!IsAppType(t) || typeof(Delegate).IsAssignableFrom(t) || typeof(IComponent).IsAssignableFrom(t)) return false;
        if (!t.IsValueType && t.GetConstructor(Type.EmptyTypes) is null) return false;
        foreach (var p in t.GetProperties(BindingFlags.Instance | BindingFlags.Public))
            if (p.GetIndexParameters().Length == 0 && !Plain(p.PropertyType, depth + 1)) return false;
        return true;
    }
}
