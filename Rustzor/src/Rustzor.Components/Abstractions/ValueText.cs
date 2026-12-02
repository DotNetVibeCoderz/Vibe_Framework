using System.Globalization;

namespace Microsoft.AspNetCore.Components;

/// <summary>Values as the browser writes them: in an input, a route or a query string. Always invariant.</summary>
internal static class ValueText
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>The type to parse as: the <c>T</c> of a <c>T?</c>.</summary>
    public static Type Underlying(Type type) => Nullable.GetUnderlyingType(type) ?? type;

    public static bool AllowsNull(Type type) => !type.IsValueType || Nullable.GetUnderlyingType(type) is not null;

    /// <summary>What a property of this type is when nothing was given.</summary>
    public static object? Default(Type type) => AllowsNull(type) ? null : Activator.CreateInstance(type);

    /// <summary>Reads <paramref name="text"/> as a <paramref name="type"/>. False when it is not one, or the type is not known here.</summary>
    public static bool TryParse(string text, Type type, string? format, out object? value)
    {
        type = Underlying(type);
        value = null;
        if (type.IsArray) return TryParseMany([text], type, out value);
        if (type == typeof(string) || type == typeof(object))
        {
            value = text;
            return true;
        }
        text = text.Trim();
        if (text.Length == 0) return false;
        if (type == typeof(int)) return Is(int.TryParse(text, NumberStyles.Integer, Invariant, out var i), i, out value);
        if (type == typeof(long)) return Is(long.TryParse(text, NumberStyles.Integer, Invariant, out var l), l, out value);
        if (type == typeof(short)) return Is(short.TryParse(text, NumberStyles.Integer, Invariant, out var s), s, out value);
        if (type == typeof(byte)) return Is(byte.TryParse(text, NumberStyles.Integer, Invariant, out var b), b, out value);
        if (type == typeof(double)) return Is(double.TryParse(text, NumberStyles.Float, Invariant, out var d) && double.IsFinite(d), d, out value);
        if (type == typeof(float)) return Is(float.TryParse(text, NumberStyles.Float, Invariant, out var f) && float.IsFinite(f), f, out value);
        if (type == typeof(decimal)) return Is(decimal.TryParse(text, NumberStyles.Number, Invariant, out var m), m, out value);
        if (type == typeof(bool))
        {
            if (text is "on" or "True" or "true") value = true;
            else if (text is "off" or "False" or "false") value = false;
            return value is not null;
        }
        if (type == typeof(Guid)) return Is(Guid.TryParse(text, out var g), g, out value);
        if (type == typeof(DateTime))
        {
            if (format is not null && DateTime.TryParseExact(text, format, Invariant, DateTimeStyles.None, out var exact)) return Is(true, exact, out value);
            return Is(DateTime.TryParse(text, Invariant, DateTimeStyles.None, out var date), date, out value);
        }
        if (type == typeof(DateTimeOffset)) return Is(DateTimeOffset.TryParse(text, Invariant, DateTimeStyles.None, out var at), at, out value);
        if (type == typeof(DateOnly))
        {
            // <input type="month"> gives "2026-12".
            return Is(DateOnly.TryParse(text.Length == 7 ? text + "-01" : text, Invariant, DateTimeStyles.None, out var day), day, out value);
        }
        if (type == typeof(TimeOnly)) return Is(TimeOnly.TryParse(text, Invariant, DateTimeStyles.None, out var time), time, out value);
        if (type == typeof(TimeSpan)) return Is(TimeSpan.TryParse(text, Invariant, out var span), span, out value);
        if (type == typeof(char)) return Is(text.Length == 1, text[0], out value);
        if (type.IsEnum) return Enum.TryParse(type, text, true, out value);
        return false;
    }

    /// <summary>An event's value: text, a checkbox's bool, or the choices of a select that takes several.</summary>
    public static bool TryConvert(object? given, Type type, string? format, out object? value)
    {
        if (given is string[] many && type.IsArray) return TryParseMany(many, type, out value);
        return TryParse(given switch { null => "", bool b => b ? "true" : "false", _ => given.ToString() ?? "" }, type, format, out value);
    }

    public static bool TryParseMany(IReadOnlyList<string> texts, Type type, out object? value)
    {
        var element = type.GetElementType()!;
        var items = Array.CreateInstance(element, texts.Count);
        value = items;
        for (var i = 0; i < texts.Count; i++)
        {
            if (!TryParse(texts[i], element, null, out var item)) return false;
            items.SetValue(item, i);
        }
        return true;
    }

    private static bool Is<T>(bool parsed, T result, out object? value)
    {
        value = parsed ? result : null;
        return parsed;
    }

    /// <summary>A value as an input's <c>value</c> takes it.</summary>
    public static string? Format(object? value, string? format = null) => value switch
    {
        null => null,
        string s => s,
        bool b => b ? "true" : "false",
        DateTime d => d.ToString(format ?? "yyyy-MM-dd", Invariant),
        DateTimeOffset d => d.ToString(format ?? "yyyy-MM-dd", Invariant),
        DateOnly d => d.ToString(format ?? "yyyy-MM-dd", Invariant),
        TimeOnly t => t.ToString(format ?? "HH:mm:ss", Invariant),
        Array many => Many(many),
        IFormattable f and not Enum => f.ToString(format, Invariant),
        _ => value.ToString(),
    };

    /// <summary>For a select that takes several: rustzor.js reads a JSON array.</summary>
    private static string Many(Array items)
    {
        var w = new Rustzor.Interop.JsonWriter().BeginArray();
        foreach (var item in items) w.String(Format(item));
        return w.EndArray().ToString();
    }
}
