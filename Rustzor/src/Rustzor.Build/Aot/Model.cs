using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Rustzor.Build.Aot;

/// <summary>Why a method stays interpreted.</summary>
internal sealed class DeclineException : Exception
{
    public DeclineException(string reason) : base(reason)
    {
    }
}

/// <summary>
/// The kinds of type compiled code can hold. The primitives, <see cref="String"/>
/// and <see cref="Class"/> have the numbers the runtime knows them by
/// (<c>runtime/rustzor-wasm/src/aot.rs</c>).
/// </summary>
internal enum Tk
{
    Bool = 1, Char, I1, U1, I2, U2, I4, U4, I8, U8, R4, R8,
    String = 50, Class = 51,
    Array = 60, Struct, Ref, Null, Exception,
}

/// <summary>What a managed pointer points at.</summary>
internal enum RefMode
{
    /// <summary>The payload of a primitive, or the cells of a struct.</summary>
    Cells,
    /// <summary>An element of an unboxed array.</summary>
    Element,
    /// <summary>A slot of the runtime's that holds a struct.</summary>
    Slot,
}

/// <summary>A type. Interned: equal types are the same object.</summary>
internal sealed class Ty
{
    public Tk Kind;
    /// <summary>The enum this is the underlying type of; arrays of one are stored differently.</summary>
    public TypeModel? Enum;
    /// <summary>Element type of an array, target of a pointer.</summary>
    public Ty? Of;
    /// <summary>The class or struct.</summary>
    public TypeModel? Model;
    public RefMode Mode;
    /// <summary>Known not to be null: <c>this</c>.</summary>
    public bool NonNull;
    /// <summary>For <see cref="Tk.Exception"/>: the fault that throws it.</summary>
    public int Fault;

    private static readonly Dictionary<string, Ty> Interned = new();

    private static Ty Intern(string key, Func<Ty> make)
    {
        if (!Interned.TryGetValue(key, out var ty)) Interned[key] = ty = make();
        return ty;
    }

    public static Ty Prim(Tk kind) => Intern(kind.ToString(), () => new Ty { Kind = kind });
    public static Ty EnumOf(TypeModel model, Tk kind) => Intern("enum " + model.Id, () => new Ty { Kind = kind, Enum = model });
    public static Ty ClassOf(TypeModel model, bool nonNull = false) =>
        Intern((nonNull ? "this " : "class ") + model.Id, () => new Ty { Kind = Tk.Class, Model = model, NonNull = nonNull });
    public static Ty StructOf(TypeModel model) => Intern("struct " + model.Id, () => new Ty { Kind = Tk.Struct, Model = model });
    public static Ty ArrayOf(Ty of) => Intern("[]" + of.Key, () => new Ty { Kind = Tk.Array, Of = of });
    public static Ty RefTo(Ty of, RefMode mode) => Intern("&" + mode + of.Key, () => new Ty { Kind = Tk.Ref, Of = of, Mode = mode });
    public static Ty Throwing(int fault) => Intern("throw " + fault, () => new Ty { Kind = Tk.Exception, Fault = fault });

    public static readonly Ty I4 = Prim(Tk.I4), I8 = Prim(Tk.I8), R4 = Prim(Tk.R4), R8 = Prim(Tk.R8);
    public static readonly Ty String = Prim(Tk.String), Null = Prim(Tk.Null);

    public string Key => Kind switch
    {
        Tk.Class => "class " + Model!.Id,
        Tk.Struct => "struct " + Model!.Id,
        Tk.Array => "[]" + Of!.Key,
        Tk.Ref => "&" + Mode + Of!.Key,
        _ => Enum is null ? Kind.ToString() : "enum " + Enum.Id,
    };

    public bool IsPrim => Kind <= Tk.R8;
    /// <summary>A reference: an <c>i64</c>, with 0 for null.</summary>
    public bool IsObject => Kind is Tk.String or Tk.Class or Tk.Array or Tk.Null;

    /// <summary>What the type becomes on the evaluation stack.</summary>
    public Ty OnStack => Kind switch
    {
        Tk.I8 or Tk.U8 => I8,
        Tk.R4 => R4,
        Tk.R8 => R8,
        <= Tk.U4 => I4,
        _ => this,
    };

    public WasmType Wasm => Kind switch
    {
        Tk.I8 or Tk.U8 or Tk.String or Tk.Class or Tk.Array or Tk.Null => WasmType.I64,
        Tk.R4 => WasmType.F32,
        Tk.R8 => WasmType.F64,
        _ => WasmType.I32,
    };

    /// <summary>Bytes an element takes in an unboxed array.</summary>
    public int ElementSize => Kind switch
    {
        Tk.Bool or Tk.I1 or Tk.U1 => 1,
        Tk.Char or Tk.I2 or Tk.U2 => 2,
        Tk.I8 or Tk.U8 or Tk.R8 => 8,
        _ => 4,
    };
}

internal sealed class FieldModel
{
    public required TypeModel Owner;
    public required string Name;
    public required int Token;
    public required bool IsStatic;
    /// <summary>Null when compiled code cannot hold the type; <see cref="Why"/> says why.</summary>
    public Ty? Type;
    public string? Why;
    /// <summary>Position among the instance fields, the base class's first.</summary>
    public int Slot;

    public Ty Checked => Type ?? throw new DeclineException($"field {Owner.Name}.{Name}: {Why}");
}

/// <summary>A class, struct or enum of an app's assembly.</summary>
internal sealed class TypeModel
{
    public required Unit Unit;
    public required int Token;
    public required string Name;
    public string Id => Unit.Name + "/" + Token;
    public bool IsValueType;
    public bool IsEnum;
    public bool IsSealed;
    public bool IsGeneric;
    public bool IsDerivedFrom;
    /// <summary>Has a static constructor, and whether it may run early.</summary>
    public bool HasInit, EarlyInit;
    public TypeModel? Base;
    /// <summary>Why instances cannot be laid out: a base class from elsewhere, an explicit layout.</summary>
    public string? Opaque;
    public readonly List<FieldModel> Fields = new();

    public IEnumerable<FieldModel> Instance => Fields.Where(f => !f.IsStatic);

    private int _cells = -1;

    /// <summary>How many 8-byte cells a struct takes in compiled code.</summary>
    public int Cells
    {
        get
        {
            if (_cells >= 0) return _cells;
            if (Opaque is not null) throw new DeclineException($"struct {Name}: {Opaque}");
            var cells = 0;
            foreach (var f in Instance)
            {
                var ty = f.Checked;
                if (ty.Kind == Tk.Struct) cells += ty.Model!.Cells;
                else if (ty.IsPrim) cells++;
                else throw new DeclineException($"struct {Name} holds a reference ({f.Name})");
            }
            if (cells == 0) throw new DeclineException($"struct {Name} is empty");
            return _cells = cells;
        }
    }

    /// <summary>Cells before a field.</summary>
    public int Offset(FieldModel field)
    {
        var at = 0;
        foreach (var f in Instance)
        {
            if (f == field) return at;
            at += f.Checked.Kind == Tk.Struct ? f.Type!.Model!.Cells : 1;
        }
        throw new InvalidOperationException();
    }

    public bool Is(TypeModel other)
    {
        for (var t = this; t is not null; t = t.Base)
            if (t == other) return true;
        return false;
    }
}

internal sealed class MethodModel
{
    public required Unit Unit;
    public required TypeModel Owner;
    public required string Name;
    public required int Token;
    /// <summary>With <c>this</c> first for an instance method.</summary>
    public Ty[] Params = Array.Empty<Ty>();
    public Ty? Result;
    public bool IsStatic;
    /// <summary>A call through a reference may land in an override.</summary>
    public bool IsOverridable;
    public Ty[] Locals = Array.Empty<Ty>();
    public int IlLength;
    public List<Instr> Code = new();
    public string? Decline;
    public int Function;
    public bool HasLoop;
    /// <summary>Compiled methods this one calls, directly.</summary>
    public readonly HashSet<MethodModel> Callees = new();
    public readonly HashSet<TypeModel> Inits = new();
    public bool Allocates;

    /// <summary>
    /// Compiled code calls each other freely; a call from the interpreter costs
    /// something, so it has to be to a method that does something.
    /// </summary>
    public bool WorthExporting =>
        Params.All(p => p.Kind != Tk.Ref) && (HasLoop || Callees.Count > 0 || IlLength >= 48 || AotCompiler.ExportAll);

    public List<WasmType> WasmParams()
    {
        var types = Params.Select(p => p.Wasm).ToList();
        // A struct result is written where the last parameter says.
        if (Result?.Kind == Tk.Struct) types.Add(WasmType.I32);
        return types;
    }

    public WasmType[] WasmResults() => Result is null || Result.Kind == Tk.Struct ? Array.Empty<WasmType>() : new[] { Result.Wasm };

    /// <summary>This method and everything it can reach.</summary>
    public HashSet<MethodModel> Reachable()
    {
        var seen = new HashSet<MethodModel>();
        var work = new Stack<MethodModel>(Callees);
        while (work.Count > 0)
        {
            var m = work.Pop();
            if (seen.Add(m)) foreach (var c in m.Callees) work.Push(c);
        }
        return seen;
    }
}

internal sealed class Instr
{
    public int Offset;
    public int Next;
    public ushort Op;
    public long I;
    public double F;
    public int[] Targets = Array.Empty<int>();
}

/// <summary>One assembly: its types and methods, read and checked.</summary>
internal sealed class Unit
{
    private readonly PEReader _pe;
    public readonly MetadataReader Md;
    public readonly string Name;
    public readonly List<MethodModel> Methods = new();
    public readonly Dictionary<int, MethodModel> ByToken = new();
    public readonly Dictionary<int, TypeModel> Types = new();
    public readonly Dictionary<int, FieldModel> Fields = new();

    public Unit(string path)
    {
        _pe = new PEReader(new MemoryStream(File.ReadAllBytes(path)));
        if (!_pe.HasMetadata) throw new BadImageFormatException();
        Md = _pe.GetMetadataReader();
        Name = Md.GetString(Md.GetAssemblyDefinition().Name);
        ReadTypes();
    }

    private void ReadTypes()
    {
        foreach (var handle in Md.TypeDefinitions)
        {
            var def = Md.GetTypeDefinition(handle);
            var model = new TypeModel
            {
                Unit = this,
                Token = MetadataTokens.GetToken(handle),
                Name = Md.GetString(def.Name),
                IsSealed = (def.Attributes & TypeAttributes.Sealed) != 0,
                IsGeneric = def.GetGenericParameters().Count > 0,
                EarlyInit = (def.Attributes & TypeAttributes.BeforeFieldInit) != 0,
            };
            if ((def.Attributes & TypeAttributes.ExplicitLayout) != 0) model.Opaque = "explicit layout";
            foreach (var a in def.GetCustomAttributes())
                if (AttributeName(Md.GetCustomAttribute(a)) == "InlineArrayAttribute") model.Opaque = "an inline array";
            Types[model.Token] = model;
        }
        foreach (var handle in Md.TypeDefinitions)
        {
            var def = Md.GetTypeDefinition(handle);
            var model = Types[MetadataTokens.GetToken(handle)];
            switch (def.BaseType.Kind)
            {
                case HandleKind.TypeDefinition when !def.BaseType.IsNil:
                    model.Base = Types[MetadataTokens.GetToken(def.BaseType)];
                    model.Base.IsDerivedFrom = true;
                    break;
                case HandleKind.TypeReference:
                    var r = Md.GetTypeReference((TypeReferenceHandle)def.BaseType);
                    var name = Md.GetString(r.Namespace) + "." + Md.GetString(r.Name);
                    if (name == "System.ValueType") model.IsValueType = true;
                    else if (name == "System.Enum") model.IsValueType = model.IsEnum = true;
                    else if (name != "System.Object") model.Opaque ??= $"its base class is {name}";
                    break;
                case HandleKind.TypeSpecification:
                    model.Opaque ??= "its base class is generic";
                    break;
            }
        }
        foreach (var handle in Md.TypeDefinitions)
        {
            var def = Md.GetTypeDefinition(handle);
            var model = Types[MetadataTokens.GetToken(handle)];
            foreach (var mh in def.GetMethods())
                if (Md.GetString(Md.GetMethodDefinition(mh).Name) == ".cctor") model.HasInit = true;
            foreach (var fh in def.GetFields())
            {
                var f = Md.GetFieldDefinition(fh);
                if ((f.Attributes & FieldAttributes.Literal) != 0) continue;
                var field = new FieldModel
                {
                    Owner = model,
                    Name = Md.GetString(f.Name),
                    Token = MetadataTokens.GetToken(fh),
                    IsStatic = (f.Attributes & FieldAttributes.Static) != 0,
                };
                model.Fields.Add(field);
                Fields[field.Token] = field;
            }
        }
        // Once every type is known.
        foreach (var field in Fields.Values)
        {
            try
            {
                if (field.Owner.IsGeneric) throw new DeclineException("generic type");
                var blob = Md.GetBlobReader(Md.GetFieldDefinition((FieldDefinitionHandle)MetadataTokens.EntityHandle(field.Token)).Signature);
                blob.ReadByte();
                field.Type = Signatures.Type(this, ref blob);
                if (field.Type.Kind == Tk.Ref) throw new DeclineException("a ref field");
            }
            catch (DeclineException e)
            {
                field.Type = null;
                field.Why = e.Message;
            }
        }
        foreach (var model in Types.Values) Place(model);
    }

    private static int Place(TypeModel model)
    {
        var slot = model.Base is null ? 0 : Place(model.Base);
        if (model.Base?.Opaque is { } why) model.Opaque ??= why;
        foreach (var f in model.Instance) f.Slot = slot++;
        return slot;
    }

    private string AttributeName(CustomAttribute a)
    {
        if (a.Constructor.Kind != HandleKind.MemberReference) return "";
        var parent = Md.GetMemberReference((MemberReferenceHandle)a.Constructor).Parent;
        return parent.Kind == HandleKind.TypeReference ? Md.GetString(Md.GetTypeReference((TypeReferenceHandle)parent).Name) : "";
    }

    /// <summary>The underlying type of an enum.</summary>
    public Ty Underlying(TypeModel model)
    {
        foreach (var fh in Md.GetTypeDefinition((TypeDefinitionHandle)MetadataTokens.EntityHandle(model.Token)).GetFields())
        {
            var f = Md.GetFieldDefinition(fh);
            if ((f.Attributes & FieldAttributes.Static) != 0) continue;
            var blob = Md.GetBlobReader(f.Signature);
            blob.ReadByte();
            return Ty.EnumOf(model, Signatures.Type(this, ref blob).Kind);
        }
        throw new DeclineException("an enum without a value");
    }

    public void ReadMethods()
    {
        foreach (var type in Types.Values)
        {
            var typeDef = Md.GetTypeDefinition((TypeDefinitionHandle)MetadataTokens.EntityHandle(type.Token));
            foreach (var handle in typeDef.GetMethods())
            {
                var def = Md.GetMethodDefinition(handle);
                var m = new MethodModel
                {
                    Unit = this,
                    Owner = type,
                    Name = type.Name + "." + Md.GetString(def.Name),
                    Token = MetadataTokens.GetToken(handle),
                    IsStatic = (def.Attributes & MethodAttributes.Static) != 0,
                    IsOverridable = (def.Attributes & MethodAttributes.Virtual) != 0
                        && (def.Attributes & MethodAttributes.Final) == 0 && !type.IsSealed && type.IsDerivedFrom,
                };
                Methods.Add(m);
                ByToken[m.Token] = m;
                try
                {
                    Load(def, m);
                }
                catch (DeclineException e)
                {
                    m.Decline = e.Message;
                }
            }
        }
    }

    private void Load(MethodDefinition def, MethodModel m)
    {
        if (def.RelativeVirtualAddress == 0) throw new DeclineException("no IL body");
        if (m.Name.EndsWith("..cctor", StringComparison.Ordinal)) throw new DeclineException("runs once");
        if (m.Owner.IsGeneric || def.GetGenericParameters().Count > 0) throw new DeclineException("generic");
        (var parms, m.Result) = Signatures.Method(this, Md.GetBlobReader(def.Signature));
        if (!m.IsStatic)
        {
            if (m.Owner.IsEnum) throw new DeclineException("method of an enum");
            if (!m.Owner.IsValueType && m.Owner.Opaque is { } why) throw new DeclineException($"instance method of {m.Owner.Name}: {why}");
            var self = m.Owner.IsValueType ? Ty.RefTo(Ty.StructOf(m.Owner), RefMode.Cells) : Ty.ClassOf(m.Owner, nonNull: true);
            parms = parms.Prepend(self).ToArray();
        }
        m.Params = parms;
        foreach (var p in parms.Append(m.Result)) CheckHolds(p);
        var body = _pe.GetMethodBody(def.RelativeVirtualAddress);
        if (body.ExceptionRegions.Length > 0) throw new DeclineException("exception handlers");
        var il = body.GetILBytes() ?? Array.Empty<byte>();
        m.IlLength = il.Length;
        if (il.Length > 16384) throw new DeclineException("too large");
        if (!body.LocalSignature.IsNil)
        {
            m.Locals = Signatures.Locals(this, Md.GetBlobReader(Md.GetStandaloneSignature(body.LocalSignature).Signature));
            foreach (var l in m.Locals) CheckHolds(l);
        }
        m.Code = IlDecoder.Decode(il);
        m.HasLoop = m.Code.Any(ins => ins.Targets.Any(t => t <= ins.Offset));
    }

    /// <summary>Compiled code keeps structs as cells, so it has to know them.</summary>
    private static void CheckHolds(Ty? ty)
    {
        if (ty is null) return;
        if (ty.Kind == Tk.Struct) _ = ty.Model!.Cells;
        if (ty.Kind == Tk.Ref)
        {
            if (ty.Of!.Kind == Tk.Struct) _ = ty.Of.Model!.Cells;
            else if (!ty.Of.IsPrim) throw new DeclineException("a reference passed by reference");
        }
    }

    /// <summary>A member of another assembly: its type's full name, its name and its signature.</summary>
    public (string Type, string Name, Ty[] Params, Ty? Result, bool IsInstance) Reference(int token)
    {
        var handle = MetadataTokens.EntityHandle(token);
        if (handle.Kind != HandleKind.MemberReference) throw new DeclineException("calls a generic method");
        var mr = Md.GetMemberReference((MemberReferenceHandle)handle);
        if (mr.Parent.Kind != HandleKind.TypeReference) throw new DeclineException("calls a method of a generic type or an array");
        var type = Md.GetTypeReference((TypeReferenceHandle)mr.Parent);
        var name = Md.GetString(type.Namespace) + "." + Md.GetString(type.Name);
        try
        {
            var blob = Md.GetBlobReader(mr.Signature);
            var (parms, result) = Signatures.Method(this, blob);
            return (name, Md.GetString(mr.Name), parms, result, (Md.GetBlobReader(mr.Signature).ReadByte() & 0x20) != 0);
        }
        catch (DeclineException)
        {
            throw new DeclineException($"calls {Md.GetString(type.Name)}.{Md.GetString(mr.Name)}");
        }
    }

    public Ty TypeToken(int token)
    {
        var handle = MetadataTokens.EntityHandle(token);
        switch (handle.Kind)
        {
            case HandleKind.TypeDefinition:
                return Signatures.Defined(this, Types[token]);
            case HandleKind.TypeReference:
                var r = Md.GetTypeReference((TypeReferenceHandle)handle);
                return (Md.GetString(r.Namespace) + "." + Md.GetString(r.Name)) switch
                {
                    "System.Boolean" => Ty.Prim(Tk.Bool),
                    "System.Char" => Ty.Prim(Tk.Char),
                    "System.SByte" => Ty.Prim(Tk.I1),
                    "System.Byte" => Ty.Prim(Tk.U1),
                    "System.Int16" => Ty.Prim(Tk.I2),
                    "System.UInt16" => Ty.Prim(Tk.U2),
                    "System.Int32" => Ty.I4,
                    "System.UInt32" => Ty.Prim(Tk.U4),
                    "System.Int64" => Ty.I8,
                    "System.UInt64" => Ty.Prim(Tk.U8),
                    "System.Single" => Ty.R4,
                    "System.Double" => Ty.R8,
                    "System.String" => Ty.String,
                    var name => throw new DeclineException("uses " + name),
                };
            default:
                throw new DeclineException("uses a constructed type");
        }
    }

    public string UserString(int token) => Md.GetUserString(MetadataTokens.UserStringHandle(token & 0x00FF_FFFF));
}

internal static class Signatures
{
    public static (Ty[] Params, Ty? Result) Method(Unit unit, BlobReader blob)
    {
        var header = blob.ReadByte();
        if ((header & 0x10) != 0) throw new DeclineException("generic");
        if ((header & 0x0F) == 0x05) throw new DeclineException("varargs");
        var count = blob.ReadCompressedInteger();
        Ty? result = null;
        if (blob.ReadByte() != 0x01)
        {
            blob.Offset -= 1;
            result = Type(unit, ref blob);
            if (result.Kind == Tk.Ref) throw new DeclineException("returns by reference");
        }
        var parms = new Ty[count];
        for (var i = 0; i < count; i++) parms[i] = Type(unit, ref blob);
        return (parms, result);
    }

    public static Ty[] Locals(Unit unit, BlobReader blob)
    {
        if (blob.ReadByte() != 0x07) throw new DeclineException("unexpected local signature");
        var locals = new Ty[blob.ReadCompressedInteger()];
        for (var i = 0; i < locals.Length; i++)
        {
            // `ref var p = ref array[i]`: what it points at is only known where
            // it is assigned; the translator follows that.
            locals[i] = Type(unit, ref blob);
        }
        return locals;
    }

    public static Ty Defined(Unit unit, TypeModel model)
    {
        if (model.IsGeneric) throw new DeclineException("uses generic type " + model.Name);
        if (model.IsEnum) return unit.Underlying(model);
        return model.IsValueType ? Ty.StructOf(model) : Ty.ClassOf(model);
    }

    public static Ty Type(Unit unit, ref BlobReader blob)
    {
        var b = blob.ReadByte();
        switch (b)
        {
            case 0x02: return Ty.Prim(Tk.Bool);
            case 0x03: return Ty.Prim(Tk.Char);
            case 0x04: return Ty.Prim(Tk.I1);
            case 0x05: return Ty.Prim(Tk.U1);
            case 0x06: return Ty.Prim(Tk.I2);
            case 0x07: return Ty.Prim(Tk.U2);
            case 0x08: return Ty.I4;
            case 0x09: return Ty.Prim(Tk.U4);
            case 0x0A: return Ty.I8;
            case 0x0B: return Ty.Prim(Tk.U8);
            case 0x0C: return Ty.R4;
            case 0x0D: return Ty.R8;
            case 0x0E: return Ty.String;
            case 0x10: return Ty.RefTo(Type(unit, ref blob), RefMode.Cells);
            case 0x11 or 0x12:
                var handle = blob.ReadTypeHandle();
                if (handle.Kind == HandleKind.TypeDefinition) return Defined(unit, unit.Types[MetadataTokens.GetToken(handle)]);
                var name = handle.Kind == HandleKind.TypeReference
                    ? unit.Md.GetString(unit.Md.GetTypeReference((TypeReferenceHandle)handle).Name)
                    : "a constructed type";
                throw new DeclineException("uses " + name);
            case 0x1D: return Ty.ArrayOf(Type(unit, ref blob));
            case 0x1F or 0x20: // a modifier: volatile, in
                blob.ReadTypeHandle();
                return Type(unit, ref blob);
            case 0x15:
                blob.ReadByte();
                var open = blob.ReadTypeHandle();
                throw new DeclineException("uses " + (open.Kind == HandleKind.TypeReference
                    ? unit.Md.GetString(unit.Md.GetTypeReference((TypeReferenceHandle)open).Name)
                    : "a generic type"));
            case 0x1C: throw new DeclineException("uses object");
            case 0x14: throw new DeclineException("uses a multi-dimensional array");
            case 0x0F or 0x18 or 0x19 or 0x1B: throw new DeclineException("uses a pointer");
            default: throw new DeclineException("uses an unsupported type");
        }
    }
}

internal static class IlDecoder
{
    public static List<Instr> Decode(byte[] il)
    {
        var list = new List<Instr>();
        var i = 0;
        while (i < il.Length)
        {
            var ins = new Instr { Offset = i };
            ushort op = il[i++];
            if (op == 0xFE) op = (ushort)(0xFE00 | il[i++]);
            ins.Op = op;
            switch (op)
            {
                // No operand.
                case <= 0x0D:
                case >= 0x14 and <= 0x1E:
                case 0x25 or 0x26 or 0x2A:
                case >= 0x46 and <= 0x6E:
                case 0x76 or 0x7A or 0x8E:
                case >= 0x90 and <= 0xA2:
                case 0xD1 or 0xD2 or 0xD3 or 0xD4 or 0xE0:
                case >= 0xFE01 and <= 0xFE05:
                case 0xFE13: // volatile.: one thread, so it changes nothing
                    break;
                case 0x0E or 0x0F or 0x10 or 0x11 or 0x12 or 0x13:
                    ins.I = il[i++];
                    break;
                case 0x1F:
                    ins.I = (sbyte)il[i++];
                    break;
                // The long forms of ldarg, ldarga, starg, ldloc, ldloca, stloc.
                case >= 0xFE09 and <= 0xFE0E:
                    ins.I = BitConverter.ToUInt16(il, i);
                    ins.Op = (ushort)(op - 0xFE09 + 0x0E);
                    i += 2;
                    break;
                case 0x21:
                    ins.I = BitConverter.ToInt64(il, i);
                    i += 8;
                    break;
                case 0x22:
                    ins.F = BitConverter.ToSingle(il, i);
                    i += 4;
                    break;
                case 0x23:
                    ins.F = BitConverter.ToDouble(il, i);
                    i += 8;
                    break;
                // An int or a token.
                case 0x20 or 0x28 or 0x6F or 0x71 or 0x72 or 0x73 or (>= 0x7B and <= 0x81) or 0x8D or 0x8F or 0xA3 or 0xA4 or 0xFE15:
                    ins.I = BitConverter.ToInt32(il, i);
                    i += 4;
                    break;
                case >= 0x2B and <= 0x37:
                    var s = (sbyte)il[i++];
                    ins.Targets = new[] { i + s };
                    break;
                case >= 0x38 and <= 0x44:
                    var l = BitConverter.ToInt32(il, i);
                    i += 4;
                    ins.Targets = new[] { i + l };
                    break;
                case 0x45:
                    var n = BitConverter.ToInt32(il, i);
                    i += 4;
                    var end = i + n * 4;
                    var targets = new int[n];
                    for (var k = 0; k < n; k++) targets[k] = end + BitConverter.ToInt32(il, i + k * 4);
                    i = end;
                    ins.Targets = targets;
                    break;
                default:
                    throw new DeclineException(Why(op));
            }
            ins.Next = i;
            list.Add(ins);
        }
        return list;
    }

    private static string Why(ushort op) => op switch
    {
        0x8C => "boxes a value",
        0x74 or 0x75 => "casts or tests a type",
        0xA5 or 0x79 => "unboxes a value",
        0xD0 => "uses typeof or an array initialiser",
        0xFE06 or 0xFE07 => "makes a delegate",
        0xFE16 => "calls through a type parameter or an interface",
        0xFE0F => "uses stackalloc",
        0xD6 or 0xD7 or 0xD8 or 0xD9 or 0xDA or 0xDB or (>= 0x82 and <= 0x8B) or (>= 0xB3 and <= 0xBA) => "uses checked arithmetic",
        _ => $"IL opcode 0x{op:X2}",
    };
}
