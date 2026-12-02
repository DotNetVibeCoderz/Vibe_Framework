using System.Text;

namespace Rustzor.Build.Aot;

/// <summary>The faults compiled code reports, as the runtime numbers them.</summary>
internal static class Faults
{
    public const int Index = 1, DivideByZero = 2, Overflow = 3, Null = 4, StackOverflow = 5, Clamp = 6, Unexpected = 7;
    public const int FirstThrow = 100;
}

/// <summary>
/// How the runtime lays a value out in memory. Written next to the runtime by
/// <c>scripts/build-runtime.sh</c>, which asks the runtime itself.
/// </summary>
internal sealed class Layout
{
    public readonly string Text;
    /// <summary>Bytes a value takes: the stride of the fields of an object.</summary>
    public readonly int Size;
    public readonly uint Tag;
    public readonly int TagI32, TagI64, TagF, TagObject, TagStruct;
    public readonly uint Payload32, Payload64, PayloadObject, PayloadStruct;
    /// <summary>From what a struct's slot points at to the address of its fields.</summary>
    public readonly uint StructFields;
    /// <summary>Structs are shared until written, so a write asks for its own copy first.</summary>
    public readonly bool Shared;

    public Layout(string text)
    {
        Text = text.Trim();
        var n = Text.Split(' ').Select(int.Parse).ToArray();
        if (n.Length != 13) throw new InvalidDataException("aot-layout.txt: expected 13 numbers");
        Size = n[0];
        Tag = (uint)n[1];
        (TagI32, TagI64, TagF, TagObject, TagStruct) = (n[2], n[3], n[4], n[5], n[6]);
        (Payload32, Payload64, PayloadObject, PayloadStruct) = ((uint)n[7], (uint)n[8], (uint)n[9], (uint)n[10]);
        StructFields = (uint)n[11];
        Shared = n[12] != 0;
    }

    public int TagOf(Ty ty) => ty.OnStack.Kind switch
    {
        Tk.I8 => TagI64,
        Tk.R4 or Tk.R8 => TagF,
        Tk.Struct => TagStruct,
        _ => TagI32,
    };

    public uint PayloadOf(Ty ty) => ty.OnStack.Kind is Tk.I8 or Tk.R4 or Tk.R8 ? Payload64 : Payload32;
}

/// <summary>What the compiled methods share: the module, and the tables its manifest describes.</summary>
internal sealed class Context
{
    public readonly Layout Layout;
    public readonly WasmModule Module = new();

    // Functions of the runtime, in the order they are imported.
    public const uint Ref = 0, Handle = 1, SetRef = 2, Fix = 3, Own = 4, StructGet = 5, StructSet = 6, NewArray = 7, Math = 8, StringEquals = 9, BadClamp = 10, SetElement = 11;

    // Globals.
    public const uint Fault = 0, StackPointer = 1, StackLimit = 2, Statics = 3, Data = 4, Depth = 5, StackBase = 6;

    private readonly List<FieldModel> _statics = new();
    private readonly List<TypeModel> _structs = new();
    private readonly HashSet<FieldModel> _slots = new();
    private readonly Dictionary<(string Type, string Message), int> _throws = new();
    private readonly Dictionary<string, int> _strings = new();
    private readonly List<byte> _data = new();

    public Context(Layout layout)
    {
        Layout = layout;
        WasmType i = WasmType.I32, l = WasmType.I64, d = WasmType.F64;
        Import("rz_aot_ref", l, i, i);
        Import("rz_aot_handle", l, l, i);
        Import("rz_aot_set_ref", null, i, l, i);
        Import("rz_aot_fix", null, i, i);
        Import("rz_aot_own", null, i);
        Import("rz_aot_struct_get", i, i, i, i);
        Import("rz_aot_struct_set", null, i, i, i);
        Import("rz_aot_new_array", l, i, i);
        Import("rz_aot_math", d, i, d, d);
        Import("rz_aot_str_eq", i, l, l);
        Import("rz_aot_bad_clamp", null, d, d, i);
        Import("rz_aot_set_element", null, i, l, i);
        for (var g = 0; g <= StackBase; g++) Module.AddGlobal();
    }

    private void Import(string name, WasmType? result, params WasmType[] parms) =>
        Module.Import("rz", name, Module.TypeOf(parms, result is { } r ? new[] { r } : Array.Empty<WasmType>()));

    /// <summary>Forgets what dry runs asked for, before the translation that counts.</summary>
    public void Reset()
    {
        _statics.Clear();
        _structs.Clear();
        _slots.Clear();
        _throws.Clear();
        _strings.Clear();
        _data.Clear();
    }

    private static int IndexIn<T>(List<T> list, T item)
    {
        var at = list.IndexOf(item);
        if (at >= 0) return at;
        list.Add(item);
        return list.Count - 1;
    }

    public int Static(FieldModel field) => IndexIn(_statics, field);

    public int Struct(TypeModel model)
    {
        foreach (var f in model.Instance)
            if (f.Checked.Kind == Tk.Struct) Struct(f.Type!.Model!);
        return IndexIn(_structs, model);
    }

    /// <summary>The slot of an instance field, which the runtime is asked to confirm.</summary>
    public int Slot(FieldModel field)
    {
        _slots.Add(field);
        return field.Slot;
    }

    public int Throw(string type, string message)
    {
        if (!_throws.TryGetValue((type, message), out var code))
            _throws[(type, message)] = code = Faults.FirstThrow + _throws.Count;
        return code;
    }

    /// <summary>Where in the module's data a string literal's characters are.</summary>
    public int Literal(string text)
    {
        if (!_strings.TryGetValue(text, out var at))
        {
            _strings[text] = at = _data.Count;
            _data.AddRange(Encoding.Unicode.GetBytes(text));
        }
        return at;
    }

    public byte[] DataBytes => _data.ToArray();

    /// <summary>The number the runtime knows a type by.</summary>
    public int Code(Ty ty) => ty.Kind switch
    {
        Tk.Struct => 1000 + Struct(ty.Model!),
        Tk.Array when ty.Of!.Kind == Tk.Struct => 2000 + Struct(ty.Of.Model!),
        Tk.Array when ty.Of!.IsObject => 300,
        Tk.Array when ty.Of!.Enum is not null => 200 + (int)ty.Of.Kind,
        Tk.Array => 100 + (int)ty.Of!.Kind,
        Tk.Null or Tk.Ref or Tk.Exception => throw new InvalidOperationException(),
        _ => (int)ty.Kind,
    };

    /// <summary>How a parameter or result crosses from the interpreter.</summary>
    public string Shape(Ty? ty) => ty?.Kind switch
    {
        null => "v",
        Tk.I8 or Tk.U8 => "l",
        Tk.R4 => "f",
        Tk.R8 => "d",
        Tk.Struct => "s" + Struct(ty.Model!),
        <= Tk.U4 => "i",
        _ => "r" + Code(ty),
    };

    public void WriteManifest(StringBuilder to)
    {
        to.Append("layout|").Append(Layout.Text).Append('\n');
        to.Append("data|").Append(_data.Count).Append('\n');
        foreach (var f in _statics) to.Append($"static|{f.Owner.Unit.Name}|0x{f.Token:X8}\n");
        foreach (var f in _slots) to.Append($"slot|{f.Owner.Unit.Name}|0x{f.Token:X8}|{f.Slot}\n");
        foreach (var s in _structs)
            to.Append($"struct|{s.Unit.Name}|0x{s.Token:X8}|{string.Join(",", s.Instance.Select(f => Shape(f.Type)))}\n");
        foreach (var ((type, message), code) in _throws)
            to.Append($"throw|{code}|{type}|{string.Join(" ", message.Select(c => ((int)c).ToString("X")))}\n");
    }
}
