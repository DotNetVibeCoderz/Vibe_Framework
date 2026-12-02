using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace Rustzor.Build.Aot;

/// <summary>
/// Translates one method's IL into a WebAssembly function body.
/// </summary>
/// <remarks>
/// Two passes over the IL. The first (<see cref="Effect"/>) types the evaluation
/// stack before every instruction and declines what it has no translation for;
/// the second (<see cref="Emit"/>) writes the code. Each stack entry lives in a
/// local for its depth and WebAssembly type, except a struct, whose cells live
/// in the method's frame, on a stack of its own in the runtime's memory.
/// </remarks>
internal sealed class Translator
{
    private readonly Context _x;
    private readonly Layout _v;
    private readonly Unit _unit;
    private readonly MethodModel _m;
    private readonly Dictionary<int, int> _indexOf = new();
    private readonly HashSet<int> _targets = new();
    private readonly Dictionary<int, Ty[]> _stackAt = new();
    private readonly List<(int From, int To)> _loops = new();
    private readonly List<WasmType> _locals = new();
    private readonly Dictionary<(int Depth, WasmType Type), uint> _slots = new();
    private readonly Dictionary<(int Depth, int Cells, int Use), int> _temps = new();
    private readonly Ty?[] _refLocals;
    private readonly bool[] _spilledArgs, _spilledLocals;
    private readonly int[] _argCell, _localCell;
    private readonly uint[] _argLocal, _localLocal;
    private readonly bool _recursive;
    private int _frameCells;
    private uint _pc, _fp, _a, _b, _t64;
    private WasmCode _code = new();

    public Translator(Context context, MethodModel m, bool recursive = false)
    {
        _x = context;
        _v = context.Layout;
        _unit = m.Unit;
        _m = m;
        _recursive = recursive;
        _refLocals = new Ty?[m.Locals.Length];
        _spilledArgs = new bool[m.Params.Length];
        _spilledLocals = new bool[m.Locals.Length];
        _argCell = new int[m.Params.Length];
        _localCell = new int[m.Locals.Length];
        _argLocal = new uint[m.Params.Length];
        _localLocal = new uint[m.Locals.Length];
    }

    public (List<WasmType>, byte[]) Translate()
    {
        _m.Callees.Clear();
        _m.Inits.Clear();
        _m.Allocates = false;
        var end = _m.Code.Count == 0 ? 0 : _m.Code[^1].Next;
        for (var i = 0; i < _m.Code.Count; i++) _indexOf[_m.Code[i].Offset] = i;
        foreach (var ins in _m.Code)
        {
            foreach (var t in ins.Targets)
            {
                _targets.Add(t);
                if (t <= ins.Offset) _loops.Add((t, ins.Offset));
            }
            // A primitive whose address is taken lives in the frame.
            if (ins.Op == 0x0F && Arg((int)ins.I).IsPrim) _spilledArgs[ins.I] = true;
            if (ins.Op == 0x12 && Local((int)ins.I).IsPrim) _spilledLocals[ins.I] = true;
        }
        TypeStack();

        for (var i = 0; i < _m.Params.Length; i++)
        {
            _argLocal[i] = (uint)i;
            if (_spilledArgs[i]) _argCell[i] = NewCells(1);
        }
        _pc = NewLocal(WasmType.I32);
        _fp = NewLocal(WasmType.I32);
        _a = NewLocal(WasmType.I32);
        _b = NewLocal(WasmType.I32);
        _t64 = NewLocal(WasmType.I64);
        for (var i = 0; i < _m.Locals.Length; i++)
        {
            var ty = Local(i);
            if (ty.Kind == Tk.Struct) _localCell[i] = NewCells(ty.Model!.Cells);
            else if (_spilledLocals[i]) _localCell[i] = NewCells(1);
            else _localLocal[i] = NewLocal(ty.Wasm);
        }
        var zeroed = _frameCells;

        // Basic blocks start at 0, at every branch target, and after every
        // instruction that does not fall through.
        var leaders = new SortedSet<int> { 0 };
        foreach (var ins in _m.Code)
        {
            foreach (var t in ins.Targets) leaders.Add(t);
            if ((ins.Targets.Length > 0 || ins.Op is 0x2A or 0x7A) && ins.Next < end) leaders.Add(ins.Next);
        }
        var blocks = leaders.ToList();
        var blockOf = new Dictionary<int, int>();
        for (var b = 0; b < blocks.Count; b++) blockOf[blocks[b]] = b;
        var n = blocks.Count;

        _code.BlockVoid(Op.Loop);
        for (var b = n - 1; b >= 0; b--) _code.BlockVoid(Op.Block);
        _code.Get(_pc);
        _code.BrTable(Enumerable.Range(0, n).Select(x => (uint)x).ToList(), 0);
        var at = 0;
        for (var b = 0; b < n; b++)
        {
            _code.Emit(Op.End); // closes block b: its code follows
            var stop = b + 1 < n ? blocks[b + 1] : end;
            var live = true;
            for (; at < _m.Code.Count && _m.Code[at].Offset < stop; at++)
            {
                if (!live || !_stackAt.ContainsKey(_m.Code[at].Offset)) { live = false; continue; } // unreachable
                live = Emit(at, b, n, blockOf);
            }
            if (live && b + 1 == n) throw new DeclineException("falls off the end");
        }
        _code.Emit(Op.End); // loop
        _code.Emit(Op.Unreachable);
        _code.Emit(Op.End); // function

        // The frame's size is known now: write what comes before.
        var body = _code.ToArray();
        _code = new WasmCode();
        Prologue(zeroed);
        return (_locals, _code.ToArray().Concat(body).ToArray());
    }

    private uint NewLocal(WasmType t)
    {
        _locals.Add(t);
        return (uint)(_m.WasmParams().Count + _locals.Count - 1);
    }

    private int NewCells(int count)
    {
        _frameCells += count;
        return _frameCells - count;
    }

    /// <summary>The local a stack entry lives in.</summary>
    private uint Slot(int depth, Ty ty)
    {
        var key = (depth, ty.Wasm);
        if (!_slots.TryGetValue(key, out var local)) _slots[key] = local = NewLocal(ty.Wasm);
        return local;
    }

    /// <summary>The bytes into the frame a struct on the stack is at.</summary>
    private uint Temp(int depth, int cells, int use = 0)
    {
        if (!_temps.TryGetValue((depth, cells, use), out var at)) _temps[(depth, cells, use)] = at = NewCells(cells);
        return (uint)at * 8;
    }

    /// <summary>
    /// Roughly the bytes of the browser's stack a call takes: enough to stop a
    /// runaway recursion before the browser does, which would end the page.
    /// </summary>
    private int Weight => 96 + 8 * (_locals.Count + _m.Params.Length);

    private const int MaxDepth = 600_000;

    private void Prologue(int zeroed)
    {
        var c = _code;
        if (_recursive)
        {
            c.GlobalGet(Context.Depth).I32(Weight).Emit(Op.I32Add).GlobalSet(Context.Depth);
            c.GlobalGet(Context.Depth).I32(MaxDepth).Emit(Op.I32GtU);
            FaultIf(Faults.StackOverflow);
        }
        if (_frameCells == 0) return;
        c.GlobalGet(Context.StackPointer).Set(_fp);
        c.Get(_fp).I32(_frameCells * 8).Emit(Op.I32Add).GlobalSet(Context.StackPointer);
        c.GlobalGet(Context.StackPointer).GlobalGet(Context.StackLimit).Emit(Op.I32GtU);
        FaultIf(Faults.StackOverflow);
        if (zeroed > 0) Zero(_fp, 0, zeroed);
        for (var i = 0; i < _m.Params.Length; i++)
            if (_spilledArgs[i]) StoreCell(_m.Params[i], () => c.Get(_fp), (uint)_argCell[i] * 8, () => c.Get(_argLocal[i]));
    }

    private void Epilogue()
    {
        if (_frameCells > 0 || _temps.Count > 0) _code.Get(_fp).GlobalSet(Context.StackPointer);
        if (_recursive) _code.GlobalGet(Context.Depth).I32(Weight).Emit(Op.I32Sub).GlobalSet(Context.Depth);
    }

    // ── typing ─────────────────────────────────────────────────────────────

    private Ty Arg(int i) => i < _m.Params.Length ? _m.Params[i] : throw new DeclineException("argument index");

    private Ty Local(int i) => i < _m.Locals.Length ? _m.Locals[i] : throw new DeclineException("local index");

    private void TypeStack()
    {
        var work = new Stack<(int Index, Ty[] Stack)>();
        work.Push((0, Array.Empty<Ty>()));
        while (work.Count > 0)
        {
            var (index, entry) = work.Pop();
            if (index >= _m.Code.Count) throw new DeclineException("branch past the end");
            var ins = _m.Code[index];
            if (_stackAt.TryGetValue(ins.Offset, out var known))
            {
                entry = Merge(known, entry, ins.Offset);
                if (entry.SequenceEqual(known)) continue;
            }
            _stackAt[ins.Offset] = entry;
            var after = Effect(index, entry.ToList()).ToArray();
            foreach (var t in ins.Targets)
            {
                if (!_indexOf.TryGetValue(t, out var ti)) throw new DeclineException("branch into an instruction");
                work.Push((ti, after));
            }
            if (ins.Op is not (0x2A or 0x2B or 0x38 or 0x7A)) work.Push((index + 1, after));
        }
    }

    private static Ty[] Merge(Ty[] a, Ty[] b, int offset)
    {
        if (a.Length != b.Length) throw new DeclineException($"inconsistent stack at IL_{offset:X4}");
        var merged = new Ty[a.Length];
        for (var i = 0; i < a.Length; i++)
        {
            if (Fits(b[i], a[i])) merged[i] = a[i].NonNull && !b[i].NonNull ? Ty.ClassOf(a[i].Model!) : a[i];
            else if (Fits(a[i], b[i])) merged[i] = b[i].NonNull ? Ty.ClassOf(b[i].Model!) : b[i];
            else throw new DeclineException($"two types meet at IL_{offset:X4}");
        }
        return merged;
    }

    /// <summary>Whether a value on the stack can be stored as a type.</summary>
    private static bool Fits(Ty value, Ty target)
    {
        value = value.OnStack;
        target = target.OnStack;
        if (value.Key == target.Key) return true;
        if (value.Kind == Tk.Null) return target.IsObject;
        return value.Kind == Tk.Class && target.Kind == Tk.Class && value.Model!.Is(target.Model!);
    }

    private static void Store(Ty value, Ty target)
    {
        if (!Fits(value, target)) throw new DeclineException("stores one type as another");
    }

    private static Ty Pop(List<Ty> s)
    {
        if (s.Count == 0) throw new DeclineException("stack underflow");
        var ty = s[^1];
        s.RemoveAt(s.Count - 1);
        return ty;
    }

    private static Ty PopInt(List<Ty> s)
    {
        var ty = Pop(s);
        return ty == Ty.I4 ? ty : throw new DeclineException("an index or a length that is not an int");
    }

    private static bool IsNumber(Ty ty) => ty == Ty.I4 || ty == Ty.I8 || ty == Ty.R4 || ty == Ty.R8;

    private static Ty Numeric(Ty a, Ty b)
    {
        if (a != b || !IsNumber(a)) throw new DeclineException("mixed operand types");
        return a;
    }

    private static Ty Integer(Ty a, Ty b)
    {
        if (a != b || (a != Ty.I4 && a != Ty.I8)) throw new DeclineException("integer arithmetic on something else");
        return a;
    }

    private static void Comparable(Ty a, Ty b, bool equality)
    {
        if (a == b && IsNumber(a)) return;
        // Objects by identity; arrays and strings only with null, since an
        // empty one has no address of its own.
        if (equality && a.IsObject && b.IsObject && (a.Kind == Tk.Null || b.Kind == Tk.Null || (a.Kind == Tk.Class && b.Kind == Tk.Class))) return;
        throw new DeclineException("compares types it cannot");
    }

    /// <summary>
    /// Whether the struct this instruction loads is only looked into by the
    /// next: then its address is enough, and the copy is saved.
    /// </summary>
    private bool OnlyLookedInto(int index) =>
        index + 1 < _m.Code.Count && _m.Code[index + 1].Op == 0x7B && !_targets.Contains(_m.Code[index + 1].Offset)
        && _unit.Fields.TryGetValue((int)_m.Code[index + 1].I, out var f) && f.Owner.IsValueType;

    private Ty Loaded(Ty ty, int index, RefMode mode) =>
        ty.Kind == Tk.Struct && OnlyLookedInto(index) ? Ty.RefTo(ty, mode) : ty.OnStack;

    private FieldModel Field(int token) =>
        _unit.Fields.TryGetValue(token, out var f) ? f : throw new DeclineException("uses a field of another assembly or of a generic type");

    private bool IsEmptyString(int token)
    {
        if (token >> 24 != 0x0A) return false;
        var mr = _unit.Md.GetMemberReference((MemberReferenceHandle)MetadataTokens.EntityHandle(token));
        return mr.Parent.Kind == HandleKind.TypeReference && _unit.Md.GetString(mr.Name) == "Empty"
            && _unit.Md.GetString(_unit.Md.GetTypeReference((TypeReferenceHandle)mr.Parent).Name) == "String";
    }

    private FieldModel StaticField(int token)
    {
        var f = Field(token);
        if (!f.IsStatic) throw new DeclineException("an instance field used as a static one");
        if (f.Owner != _m.Owner && f.Owner.HasInit) _m.Inits.Add(f.Owner);
        return f;
    }

    private bool InLoop(int offset) => _loops.Any(l => offset >= l.From && offset <= l.To);

    private static readonly string[] Throwable = { "ArgumentException", "InvalidOperationException", "NotSupportedException" };

    private List<Ty> Effect(int index, List<Ty> s)
    {
        var ins = _m.Code[index];
        var op = ins.Op;
        switch (op)
        {
            case 0x00 or 0x01 or 0xFE13: break;
            case >= 0x02 and <= 0x05: s.Add(LoadedArg(op - 0x02, index)); break;
            case 0x0E: s.Add(LoadedArg((int)ins.I, index)); break;
            case >= 0x06 and <= 0x09: s.Add(LoadedLocal(op - 0x06, index)); break;
            case 0x11: s.Add(LoadedLocal((int)ins.I, index)); break;
            case 0x0F: s.Add(AddressOf(Arg((int)ins.I))); break;
            case 0x12: s.Add(AddressOf(Local((int)ins.I))); break;
            case >= 0x0A and <= 0x0D: StoreLocal(Pop(s), op - 0x0A); break;
            case 0x13: StoreLocal(Pop(s), (int)ins.I); break;
            case 0x10: Store(Pop(s), Arg((int)ins.I)); break;
            case 0x14: s.Add(Ty.Null); break;
            case >= 0x15 and <= 0x20: s.Add(Ty.I4); break;
            case 0x21: s.Add(Ty.I8); break;
            case 0x22: s.Add(Ty.R4); break;
            case 0x23: s.Add(Ty.R8); break;
            case 0x25: { var t = Pop(s); s.Add(t); s.Add(t); break; }
            case 0x26: Pop(s); break;
            case 0x28 or 0x6F: Call((int)ins.I, ins, s); break;
            case 0x2A:
                if (_m.Result is not null) Store(Pop(s), _m.Result);
                if (s.Count != 0) throw new DeclineException("stack not empty at return");
                break;
            case 0x2B or 0x38: break;
            case 0x2C or 0x2D or 0x39 or 0x3A:
                {
                    var t = Pop(s);
                    if (t != Ty.I4 && t != Ty.I8 && !t.IsObject) throw new DeclineException("branches on a value that is not a number or a reference");
                    break;
                }
            case >= 0x2E and <= 0x37: { var b = Pop(s); Comparable(Pop(s), b, op is 0x2E or 0x33); break; }
            case >= 0x3B and <= 0x44: { var b = Pop(s); Comparable(Pop(s), b, op is 0x3B or 0x40); break; }
            case 0x45: PopInt(s); break;
            case >= 0x46 and <= 0x4F:
                {
                    var r = Pop(s);
                    if (r.Kind != Tk.Ref || !r.Of!.IsPrim || !WidthFits(op - 0x46, r.Of)) throw new DeclineException("reads through a pointer as another type");
                    s.Add(r.Of.OnStack);
                    break;
                }
            case >= 0x52 and <= 0x57:
                {
                    var value = Pop(s);
                    var r = Pop(s);
                    // stind.i1 i2 i4 i8 r4 r8, in the numbering of ldind.
                    var width = op switch { 0x52 => 0, 0x53 => 2, 0x54 => 4, 0x55 => 6, 0x56 => 8, _ => 9 };
                    if (r.Kind != Tk.Ref || !r.Of!.IsPrim || !WidthFits(width, r.Of)) throw new DeclineException("writes through a pointer as another type");
                    Store(value, r.Of);
                    break;
                }
            case 0x58 or 0x59 or 0x5A or 0x5B or 0x5D: { var b = Pop(s); s.Add(Numeric(Pop(s), b)); break; }
            case 0x5C or 0x5E or 0x5F or 0x60 or 0x61: { var b = Pop(s); s.Add(Integer(Pop(s), b)); break; }
            case 0x62 or 0x63 or 0x64:
                {
                    PopInt(s);
                    var t = Pop(s);
                    s.Add(Integer(t, t));
                    break;
                }
            case 0x65: { var t = Pop(s); s.Add(Numeric(t, t)); break; }
            case 0x66: { var t = Pop(s); s.Add(Integer(t, t)); break; }
            case 0x67 or 0x68 or 0x69 or 0x6D or 0xD1 or 0xD2: { var t = Pop(s); Numeric(t, t); s.Add(Ty.I4); break; }
            // A native int is an int32 here. It only ever feeds an array index;
            // anything else declines at the type check of what consumes it.
            case 0xD3 or 0xD4 or 0xE0: { var t = Pop(s); Integer(t, t); s.Add(Ty.I4); break; }
            case 0x6A or 0x6E: { var t = Pop(s); Numeric(t, t); s.Add(Ty.I8); break; }
            case 0x6B: { var t = Pop(s); Numeric(t, t); s.Add(Ty.R4); break; }
            case 0x6C or 0x76: { var t = Pop(s); Numeric(t, t); s.Add(Ty.R8); break; }
            case 0x71: // ldobj
                {
                    var r = Pop(s);
                    if (r.Kind != Tk.Ref || r.Of!.OnStack.Key != _unit.TypeToken((int)ins.I).OnStack.Key) throw new DeclineException("reads through a pointer as another type");
                    s.Add(r.Of.OnStack);
                    break;
                }
            case 0x81: // stobj
                {
                    var value = Pop(s);
                    var r = Pop(s);
                    if (r.Kind != Tk.Ref || r.Of!.OnStack.Key != _unit.TypeToken((int)ins.I).OnStack.Key) throw new DeclineException("writes through a pointer as another type");
                    Store(value, r.Of);
                    break;
                }
            case 0xFE15: // initobj
                {
                    var r = Pop(s);
                    if (r.Kind != Tk.Ref) throw new DeclineException("initobj of something else");
                    break;
                }
            case 0x72: s.Add(Ty.String); break;
            case 0x73: NewObject((int)ins.I, index, s); break;
            case 0x7A:
                if (Pop(s).Kind != Tk.Exception) throw new DeclineException("throws an exception it did not just make");
                break;
            case 0x7B:
                {
                    var f = Field((int)ins.I);
                    Owner(Pop(s), f);
                    s.Add(Loaded(f.Checked, index, FieldMode(_stackAt[ins.Offset][^1])));
                    break;
                }
            case 0x7C:
                {
                    var f = Field((int)ins.I);
                    var owner = Pop(s);
                    Owner(owner, f);
                    s.Add(AddressIn(f.Checked, FieldMode(owner)));
                    break;
                }
            case 0x7D:
                {
                    var f = Field((int)ins.I);
                    var value = Pop(s);
                    var owner = Pop(s);
                    if (owner.Kind == Tk.Struct) throw new DeclineException("writes to a field of a temporary");
                    Owner(owner, f);
                    Store(value, f.Checked);
                    break;
                }
            case 0x7E:
                s.Add(IsEmptyString((int)ins.I) ? Ty.String : Loaded(StaticField((int)ins.I).Checked, index, RefMode.Slot));
                break;
            case 0x7F: s.Add(AddressIn(StaticField((int)ins.I).Checked, RefMode.Slot)); break;
            case 0x80: Store(Pop(s), StaticField((int)ins.I).Checked); break;
            case 0x8D:
                {
                    PopInt(s);
                    var element = _unit.TypeToken((int)ins.I);
                    if (element.IsObject || element.Enum is not null) throw new DeclineException("makes an array of references or of an enum");
                    if (element.Kind == Tk.Struct) _ = element.Model!.Cells;
                    // Nothing is collected while compiled code runs.
                    if (InLoop(ins.Offset)) throw new DeclineException("makes an array in a loop");
                    _m.Allocates = true;
                    s.Add(Ty.ArrayOf(element));
                    break;
                }
            case 0x8E:
                if (Pop(s).Kind != Tk.Array) throw new DeclineException("length of something that is not an array");
                s.Add(Ty.I4);
                break;
            case 0x8F:
                {
                    PopInt(s);
                    var e = Element(Pop(s), _unit.TypeToken((int)ins.I));
                    s.Add(e.Kind == Tk.Struct ? Ty.RefTo(e, RefMode.Slot)
                        : !e.IsPrim ? throw new DeclineException("address of a reference in an array")
                        : Ty.RefTo(e, e.Enum is null ? RefMode.Element : RefMode.Cells));
                    break;
                }
            case (>= 0x90 and <= 0x9A) or 0xA3:
                {
                    PopInt(s);
                    var e = Element(Pop(s), op == 0xA3 ? _unit.TypeToken((int)ins.I) : null);
                    if (op != 0xA3 && (op == 0x9A ? !e.IsObject : !e.IsPrim || !WidthFits(op - 0x90, e))) throw new DeclineException("reads an array as another type");
                    s.Add(Loaded(e, index, RefMode.Slot));
                    break;
                }
            case (>= 0x9B and <= 0xA2) or 0xA4:
                {
                    var value = Pop(s);
                    PopInt(s);
                    var e = Element(Pop(s), op == 0xA4 ? _unit.TypeToken((int)ins.I) : null);
                    // stelem.i1 i2 i4 i8 r4 r8, in the numbering of ldelem.
                    var width = op switch { 0x9C => 0, 0x9D => 2, 0x9E => 4, 0x9F => 6, 0xA0 => 8, 0xA1 => 9, _ => 7 };
                    if (op is not (0xA2 or 0xA4) && (!e.IsPrim || !WidthFits(width, e))) throw new DeclineException("writes an array as another type");
                    if (e.Kind == Tk.Class && e.Model!.IsDerivedFrom) throw new DeclineException("writes to an array whose elements may be of a derived class");
                    Store(value, e);
                    break;
                }
            case 0xFE01: { var b = Pop(s); Comparable(Pop(s), b, true); s.Add(Ty.I4); break; }
            // `x != null` is `x > null`, unsigned.
            case 0xFE03: { var b = Pop(s); Comparable(Pop(s), b, b.Kind == Tk.Null); s.Add(Ty.I4); break; }
            case 0xFE02 or 0xFE04 or 0xFE05: { var b = Pop(s); Comparable(Pop(s), b, false); s.Add(Ty.I4); break; }
            default:
                throw new DeclineException($"IL opcode 0x{op:X2}");
        }
        return s;
    }

    private Ty LoadedArg(int i, int index)
    {
        var ty = Arg(i);
        if (ty.NonNull && _m.Code.Any(x => x.Op == 0x10 && x.I == i)) ty = Ty.ClassOf(ty.Model!);
        return Loaded(ty, index, RefMode.Cells);
    }

    private Ty LoadedLocal(int i, int index)
    {
        var ty = Local(i);
        if (ty.Kind == Tk.Ref) return _refLocals[i] ?? throw new DeclineException("a ref local used before it is set");
        return Loaded(ty, index, RefMode.Cells);
    }

    private void StoreLocal(Ty value, int i)
    {
        var ty = Local(i);
        if (ty.Kind != Tk.Ref)
        {
            Store(value, ty);
            return;
        }
        if (value.Kind != Tk.Ref || value.Of!.Key != ty.Of!.Key) throw new DeclineException("stores one type as another");
        // `ref var p = ref items[i]`: how to read it depends on what it points
        // at, so that has to be one kind of place.
        if (_refLocals[i] is { } before && before.Mode != value.Mode) throw new DeclineException("a ref local that points at two kinds of place");
        _refLocals[i] = value;
    }

    private static Ty AddressOf(Ty ty) =>
        ty.Kind == Tk.Struct || ty.IsPrim ? Ty.RefTo(ty, RefMode.Cells) : throw new DeclineException("takes the address of a reference");

    private static Ty AddressIn(Ty ty, RefMode mode) =>
        ty.Kind == Tk.Struct ? Ty.RefTo(ty, mode)
        : ty.IsPrim ? Ty.RefTo(ty, RefMode.Cells)
        : throw new DeclineException("takes the address of a reference");

    /// <summary>Where a struct that is a field of this is: in cells, or in a slot of the runtime's.</summary>
    private static RefMode FieldMode(Ty owner) =>
        owner.Kind == Tk.Struct || (owner.Kind == Tk.Ref && owner.Mode == RefMode.Cells) ? RefMode.Cells : RefMode.Slot;

    private static void Owner(Ty owner, FieldModel f)
    {
        if (f.IsStatic) throw new DeclineException("a static field used as an instance one");
        var model = owner.Kind == Tk.Ref ? owner.Of!.Model : owner.Kind is Tk.Class or Tk.Struct ? owner.Model : null;
        if (model is null || !model.Is(f.Owner)) throw new DeclineException("reads a field of another type");
        if (f.Owner.Opaque is { } why) throw new DeclineException($"a field of {f.Owner.Name}: {why}");
        if (f.Owner.IsValueType) _ = f.Owner.Cells;
        else _ = f.Checked;
    }

    private static Ty Element(Ty array, Ty? named)
    {
        if (array.Kind != Tk.Array) throw new DeclineException("indexes something that is not an array");
        var e = array.Of!;
        if (named is not null && named.Key != e.Key) throw new DeclineException("reads an array as another type");
        if (e.Kind == Tk.Struct) _ = e.Model!.Cells;
        return e;
    }

    /// <summary>Whether <c>ldelem</c> / <c>ldind</c> number n (i1 u1 i2 u2 i4 u4 i8 i r4 r8) reads a type.</summary>
    private static bool WidthFits(int n, Ty ty) => n switch
    {
        0 or 1 => ty.Kind is Tk.Bool or Tk.I1 or Tk.U1,
        2 or 3 => ty.Kind is Tk.Char or Tk.I2 or Tk.U2,
        4 or 5 => ty.Kind is Tk.I4 or Tk.U4,
        6 => ty.Kind is Tk.I8 or Tk.U8,
        8 => ty.Kind == Tk.R4,
        9 => ty.Kind == Tk.R8,
        _ => false,
    };

    private MethodModel? Compiled(int token)
    {
        if (token >> 24 != 0x06) return null;
        if (!_unit.ByToken.TryGetValue(token, out var callee)) throw new DeclineException("calls an unknown method");
        if (callee.Decline is not null) throw new DeclineException("calls " + callee.Name + ", which is interpreted");
        return callee;
    }

    private void Call(int token, Instr ins, List<Ty> s)
    {
        if (Compiled(token) is { } callee)
        {
            // Through a reference, an override may be meant; `base.M()` is a `call`.
            if (ins.Op == 0x6F && callee.IsOverridable) throw new DeclineException("calls " + callee.Name + ", which can be overridden");
            _m.Callees.Add(callee);
            if (callee.Owner != _m.Owner && callee.Owner.HasInit) _m.Inits.Add(callee.Owner);
            if (InLoop(ins.Offset) && (callee.Allocates || callee.Reachable().Any(m => m.Allocates))) throw new DeclineException("calls in a loop " + callee.Name + ", which makes an array");
            PassArguments(callee, callee.Params, s);
            if (callee.Result is { } result) s.Add(result.OnStack);
            return;
        }
        var r = _unit.Reference(token);
        var parms = r.IsInstance ? r.Params.Prepend(r.Type == "System.String" ? Ty.String : Ty.Null).ToArray() : r.Params;
        if (r is { Type: "System.Object", Name: ".ctor" })
        {
            if (Pop(s).Kind != Tk.Class) throw new DeclineException("constructs something else");
            return;
        }
        if (!Intrinsics.Knows(r.Type, r.Name, r.Params)) throw new DeclineException($"calls {r.Type[(r.Type.LastIndexOf('.') + 1)..]}.{r.Name}");
        for (var i = parms.Length - 1; i >= 0; i--) Store(Pop(s), parms[i]);
        if (r.Result is not null) s.Add(r.Result.OnStack);
    }

    private static void PassArguments(MethodModel callee, Ty[] parms, List<Ty> s)
    {
        var slots = 0;
        for (var i = parms.Length - 1; i >= 0; i--)
        {
            var value = Pop(s);
            if (parms[i].Kind == Tk.Ref && value.Kind == Tk.Ref && value.Mode == RefMode.Slot && value.Of!.Key == parms[i].Of!.Key)
            {
                // The callee works on cells, so it gets a copy and the copy goes
                // back. That is the same only if nothing else can look at, or
                // change, the original meanwhile.
                if (!Purity.OnlyReads(callee, i) && (++slots > 1 || !Purity.KeepsToItself(callee, i)))
                    throw new DeclineException($"passes a struct inside an object by reference to {callee.Name}");
                continue;
            }
            Store(value, parms[i]);
        }
    }

    private void NewObject(int token, int index, List<Ty> s)
    {
        if (Compiled(token) is { } ctor)
        {
            if (!ctor.Owner.IsValueType) throw new DeclineException("makes an object");
            _m.Callees.Add(ctor);
            if (ctor.Owner != _m.Owner && ctor.Owner.HasInit) _m.Inits.Add(ctor.Owner);
            PassArguments(ctor, ctor.Params[1..], s);
            s.Add(Ty.StructOf(ctor.Owner));
            return;
        }
        var r = _unit.Reference(token);
        var name = r.Type[(r.Type.LastIndexOf('.') + 1)..];
        // `throw new InvalidOperationException("…")`: the fault carries it.
        if (Array.IndexOf(Throwable, name) < 0 || r.Params.Length != 1 || r.Params[0].Kind != Tk.String || index == 0
            || _m.Code[index - 1].Op != 0x72 || _targets.Contains(_m.Code[index].Offset))
            throw new DeclineException("makes a " + name);
        Pop(s);
        s.Add(Ty.Throwing(_x.Throw(name, _unit.UserString((int)_m.Code[index - 1].I))));
    }

    // ── emission: memory ───────────────────────────────────────────────────

    private void Null(uint reference)
    {
        _code.Get(reference).Emit(Op.I64Eqz);
        FaultIf(Faults.Null);
    }

    /// <summary>Takes an i32 off the stack and reports a fault if it is not zero.</summary>
    private void FaultIf(int code)
    {
        _code.BlockVoid(Op.If);
        Fault(code);
        _code.Emit(Op.End);
    }

    private void Fault(int code)
    {
        _code.I32(code).GlobalSet(Context.Fault);
        ReturnNothing();
    }

    private void ReturnNothing()
    {
        foreach (var t in _m.WasmResults()) _code.Zero(t);
        _code.Emit(Op.Return);
    }

    /// <summary>The address in the frame, on the operand stack.</summary>
    private void Frame(uint offset)
    {
        _code.Get(_fp);
        if (offset != 0) _code.I32((int)offset).Emit(Op.I32Add);
    }

    private void Zero(uint address, uint offset, int cells)
    {
        if (cells > 12)
        {
            _code.Get(address).I32((int)offset).Emit(Op.I32Add).I32(0).I32(cells * 8).MemoryFill();
            return;
        }
        for (var i = 0; i < cells; i++) _code.Get(address).I64(0).Mem(Op.I64Store, 3, offset + (uint)i * 8);
    }

    private void Copy(uint from, uint fromOffset, uint to, uint toOffset, int cells)
    {
        if (from == to && fromOffset == toOffset) return;
        for (var i = 0; i < cells; i++)
            _code.Get(to).Get(from).Mem(Op.I64Load, 3, fromOffset + (uint)i * 8).Mem(Op.I64Store, 3, toOffset + (uint)i * 8);
    }

    /// <summary>Reads a primitive whose payload is at the address on the stack.</summary>
    private void LoadCell(Ty ty, uint offset)
    {
        switch (ty.OnStack.Kind)
        {
            case Tk.I8: _code.Mem(Op.I64Load, 3, offset); break;
            case Tk.R8: _code.Mem(Op.F64Load, 3, offset); break;
            // The runtime keeps a float as a double.
            case Tk.R4: _code.Mem(Op.F64Load, 3, offset).Emit(Op.F32DemoteF64); break;
            default: _code.Mem(Op.I32Load, 2, offset); break;
        }
    }

    private void StoreCell(Ty ty, Action address, uint offset, Action value)
    {
        address();
        value();
        switch (ty.OnStack.Kind)
        {
            case Tk.I8: _code.Mem(Op.I64Store, 3, offset); break;
            case Tk.R8: _code.Mem(Op.F64Store, 3, offset); break;
            case Tk.R4: _code.Emit(Op.F64PromoteF32).Mem(Op.F64Store, 3, offset); break;
            default:
                Narrow(ty);
                _code.Mem(Op.I32Store, 2, offset);
                break;
        }
    }

    private void LoadElement(Ty ty)
    {
        switch (ty.Kind)
        {
            case Tk.Bool or Tk.U1: _code.Mem(Op.I32Load8U, 0, 0); break;
            case Tk.I1: _code.Mem(Op.I32Load8S, 0, 0); break;
            case Tk.Char or Tk.U2: _code.Mem(Op.I32Load16U, 1, 0); break;
            case Tk.I2: _code.Mem(Op.I32Load16S, 1, 0); break;
            case Tk.I8 or Tk.U8: _code.Mem(Op.I64Load, 3, 0); break;
            case Tk.R4: _code.Mem(Op.F32Load, 2, 0); break;
            case Tk.R8: _code.Mem(Op.F64Load, 3, 0); break;
            default: _code.Mem(Op.I32Load, 2, 0); break;
        }
    }

    private void StoreElement(Ty ty)
    {
        switch (ty.Kind)
        {
            case Tk.Bool: _code.I32(0).Emit(Op.I32Ne).Mem(Op.I32Store8, 0, 0); break;
            case Tk.I1 or Tk.U1: _code.Mem(Op.I32Store8, 0, 0); break;
            case Tk.Char or Tk.I2 or Tk.U2: _code.Mem(Op.I32Store16, 1, 0); break;
            case Tk.I8 or Tk.U8: _code.Mem(Op.I64Store, 3, 0); break;
            case Tk.R4: _code.Mem(Op.F32Store, 2, 0); break;
            case Tk.R8: _code.Mem(Op.F64Store, 3, 0); break;
            default: _code.Mem(Op.I32Store, 2, 0); break;
        }
    }

    /// <summary>
    /// Makes sure a slot of the runtime's holds what its type says. One nothing
    /// has written may not yet.
    /// </summary>
    private void Settle(uint address, uint offset, Ty ty)
    {
        var c = _code;
        c.Get(address).Mem(Op.I32Load8U, 0, offset + _v.Tag).I32(_v.TagOf(ty)).Emit(Op.I32Ne);
        c.BlockVoid(Op.If);
        c.Get(address).I32((int)offset).Emit(Op.I32Add).I32(_x.Code(ty)).Emit(Op.Call, Context.Fix);
        c.Emit(Op.End);
    }

    /// <summary>Reads the reference in a slot, leaving it on the operand stack.</summary>
    private void LoadReference(uint address, uint offset, Ty ty)
    {
        // Looking through a handle is a call, and loops read the same field
        // every turn: remember the last handle here and what it stood for.
        // Nothing moves and nothing is freed while this runs.
        var c = _code;
        var handle = NewLocal(WasmType.I64);
        var reference = NewLocal(WasmType.I64);
        c.Get(address).Mem(Op.I64Load, 3, offset + _v.PayloadObject).Set(_t64);
        c.Get(_t64).Get(handle).Emit(Op.I64Ne);
        c.Get(address).Mem(Op.I32Load8U, 0, offset + _v.Tag).I32(_v.TagObject).Emit(Op.I32Ne).Emit(Op.I32Or);
        c.BlockVoid(Op.If);
        c.Get(address).I32((int)offset).Emit(Op.I32Add).I32(_x.Code(ty)).Emit(Op.Call, Context.Ref).Set(reference);
        Unexpected(reference);
        c.Get(_t64).I64(0);
        c.Get(address).Mem(Op.I32Load8U, 0, offset + _v.Tag).I32(_v.TagObject).Emit(Op.I32Eq).Emit(Op.Select).Set(handle);
        c.Emit(Op.End);
        c.Get(reference);
    }

    private void Unexpected(uint reference)
    {
        _code.Get(reference).I64(-1).Emit(Op.I64Eq);
        FaultIf(Faults.Unexpected);
    }

    /// <summary>Reads a slot of the runtime's onto the evaluation stack at a depth.</summary>
    private void LoadSlot(uint address, uint offset, Ty ty, Ty loaded, int depth)
    {
        var c = _code;
        if (loaded.Kind == Tk.Ref)
        {
            c.Get(address).I32((int)offset).Emit(Op.I32Add).Set(Slot(depth, loaded));
        }
        else if (ty.IsPrim)
        {
            Settle(address, offset, ty);
            c.Get(address);
            LoadCell(ty, offset + _v.PayloadOf(ty));
            c.Set(Slot(depth, loaded));
        }
        else if (ty.IsObject)
        {
            LoadReference(address, offset, ty);
            c.Set(Slot(depth, loaded));
        }
        else
        {
            c.Get(address).I32((int)offset).Emit(Op.I32Add);
            StructGet(ty, () => Frame(Temp(depth, ty.Model!.Cells)));
        }
    }

    /// <summary>Copies the struct in the slot whose address is on the stack to cells.</summary>
    private void StructGet(Ty ty, Action to)
    {
        _code.I32(_x.Struct(ty.Model!));
        to();
        _code.Emit(Op.Call, Context.StructGet).Emit(Op.I32Eqz);
        FaultIf(Faults.Unexpected);
    }

    private void StoreSlot(uint address, uint offset, Ty ty, int depth, Ty value)
    {
        var c = _code;
        if (ty.IsPrim)
        {
            Settle(address, offset, ty);
            StoreCell(ty, () => c.Get(address), offset + _v.PayloadOf(ty), () => c.Get(Slot(depth, value)));
            return;
        }
        c.Get(address).I32((int)offset).Emit(Op.I32Add);
        if (ty.IsObject) c.Get(Slot(depth, value)).I32(_x.Code(ty)).Emit(Op.Call, Context.SetRef);
        else
        {
            c.I32(_x.Struct(ty.Model!));
            Frame(Temp(depth, ty.Model!.Cells));
            c.Emit(Op.Call, Context.StructSet);
        }
    }

    /// <summary>
    /// From the slot of a struct to its fields: leaves their address in
    /// <paramref name="to"/>.
    /// </summary>
    private void Fields(uint slot, Ty ty, uint to, bool write)
    {
        var c = _code;
        Settle(slot, 0, ty);
        if (write && _v.Shared) c.Get(slot).Emit(Op.Call, Context.Own);
        c.Get(slot).Mem(Op.I32Load, 2, _v.PayloadStruct).Mem(Op.I32Load, 2, _v.StructFields).Set(to);
    }

    /// <summary>Puts the address of a static's slot in a local.</summary>
    private void StaticAddress(FieldModel f, uint to) =>
        _code.GlobalGet(Context.Statics).Mem(Op.I32Load, 2, (uint)_x.Static(f) * 4).Set(to);

    /// <summary>Checks the index and leaves the element's address on the operand stack.</summary>
    private void ElementAddress(uint array, uint index, int size)
    {
        var c = _code;
        c.Get(index).Get(array).I64(32).Emit(Op.I64ShrU).Emit(Op.I32WrapI64).Emit(Op.I32GeU);
        c.BlockVoid(Op.If);
        // Null has no elements, so it lands here too.
        Null(array);
        Fault(Faults.Index);
        c.Emit(Op.End);
        c.Get(array).Emit(Op.I32WrapI64).Get(index).I32(size).Emit(Op.I32Mul).Emit(Op.I32Add);
    }

    private static int ElementStride(Ty e, Layout v) => e.Kind == Tk.Struct || e.Enum is not null ? v.Size : e.IsObject ? 8 : e.ElementSize;

    // ── emission: instructions ─────────────────────────────────────────────

    /// <summary>Emits one instruction. Returns whether control falls through.</summary>
    private bool Emit(int index, int block, int blocks, Dictionary<int, int> blockOf)
    {
        var ins = _m.Code[index];
        var s = _stackAt[ins.Offset];
        var d = s.Length;
        uint Top(int fromTop) => Slot(d - 1 - fromTop, s[d - 1 - fromTop]);
        var op = ins.Op;
        var c = _code;

        void Branch(int target)
        {
            var j = blockOf[target];
            if (j > block) c.Emit(Op.Br, (uint)(j - block - 1));
            else c.I32(j).Set(_pc).Emit(Op.Br, (uint)(blocks - 1 - block));
        }

        // Inside an `if`, every label is one further out.
        void BranchIf(int target)
        {
            c.BlockVoid(Op.If);
            var j = blockOf[target];
            if (j > block) c.Emit(Op.Br, (uint)(j - block));
            else c.I32(j).Set(_pc).Emit(Op.Br, (uint)(blocks - block));
            c.Emit(Op.End);
        }

        switch (op)
        {
            case 0x00 or 0x01 or 0xFE13: return true;
            case >= 0x02 and <= 0x05: EmitLoadArg(op - 0x02, index, d); return true;
            case 0x0E: EmitLoadArg((int)ins.I, index, d); return true;
            case >= 0x06 and <= 0x09: EmitLoadLocal(op - 0x06, index, d); return true;
            case 0x11: EmitLoadLocal((int)ins.I, index, d); return true;
            case >= 0x0A and <= 0x0D: EmitStoreLocal(op - 0x0A, d - 1, s[d - 1]); return true;
            case 0x13: EmitStoreLocal((int)ins.I, d - 1, s[d - 1]); return true;
            case 0x0F:
                if (Arg((int)ins.I).Kind == Tk.Struct) c.Get(_argLocal[ins.I]);
                else Frame((uint)_argCell[ins.I] * 8);
                c.Set(Slot(d, AddressOf(Arg((int)ins.I))));
                return true;
            case 0x12:
                Frame((uint)_localCell[ins.I] * 8);
                c.Set(Slot(d, AddressOf(Local((int)ins.I))));
                return true;
            case 0x10:
                {
                    var i = (int)ins.I;
                    if (Arg(i).Kind == Tk.Struct) Copy(_fp, Temp(d - 1, Arg(i).Model!.Cells), _argLocal[i], 0, Arg(i).Model!.Cells);
                    else if (_spilledArgs[i]) StoreCell(Arg(i), () => c.Get(_fp), (uint)_argCell[i] * 8, () => c.Get(Top(0)));
                    else { c.Get(Top(0)); Narrow(Arg(i)); c.Set(_argLocal[i]); }
                    return true;
                }
            case 0x14: c.I64(0).Set(Slot(d, Ty.Null)); return true;
            case 0x15: c.I32(-1).Set(Slot(d, Ty.I4)); return true;
            case >= 0x16 and <= 0x1E: c.I32(op - 0x16).Set(Slot(d, Ty.I4)); return true;
            case 0x1F or 0x20: c.I32((int)ins.I).Set(Slot(d, Ty.I4)); return true;
            case 0x21: c.I64(ins.I).Set(Slot(d, Ty.I8)); return true;
            case 0x22: c.F32((float)ins.F).Set(Slot(d, Ty.R4)); return true;
            case 0x23: c.F64(ins.F).Set(Slot(d, Ty.R8)); return true;
            case 0x25:
                if (s[d - 1].Kind == Tk.Struct) Copy(_fp, Temp(d - 1, s[d - 1].Model!.Cells), _fp, Temp(d, s[d - 1].Model!.Cells), s[d - 1].Model!.Cells);
                else if (s[d - 1].Kind != Tk.Exception) c.Get(Top(0)).Set(Slot(d, s[d - 1]));
                return true;
            case 0x26: return true;
            case 0x28 or 0x6F: EmitCall((int)ins.I, s); return true;
            case 0x2A:
                if (_m.Result is { Kind: Tk.Struct } r) Copy(_fp, Temp(d - 1, r.Model!.Cells), (uint)_m.Params.Length, 0, r.Model!.Cells);
                Epilogue();
                if (_m.Result is not null && _m.Result.Kind != Tk.Struct)
                {
                    c.Get(Top(0));
                    Narrow(_m.Result);
                }
                c.Emit(Op.Return);
                return false;
            case 0x2B or 0x38: Branch(ins.Targets[0]); return false;
            case 0x2C or 0x39 or 0x2D or 0x3A:
                c.Get(Top(0));
                if (s[d - 1].Wasm == WasmType.I64) c.Emit(Op.I64Eqz).Emit(Op.I32Eqz);
                if (op is 0x2C or 0x39) c.Emit(Op.I32Eqz);
                BranchIf(ins.Targets[0]);
                return true;
            case >= 0x2E and <= 0x37:
            case >= 0x3B and <= 0x44:
                c.Get(Top(1)).Get(Top(0));
                // beq bge bgt ble blt bne.un bge.un bgt.un ble.un blt.un
                Compare(s[d - 1].Wasm, op >= 0x3B ? op - 0x3B : op - 0x2E);
                BranchIf(ins.Targets[0]);
                return true;
            case 0x45:
                for (var k = 0; k < ins.Targets.Length; k++)
                {
                    c.Get(Top(0)).I32(k).Emit(Op.I32Eq);
                    BranchIf(ins.Targets[k]);
                }
                return true;
            case >= 0x46 and <= 0x4F: EmitLoadIndirect(s[d - 1], d - 1); return true;
            case >= 0x52 and <= 0x57: EmitStoreIndirect(s[d - 2], s[d - 1], d); return true;
            case 0x71: EmitLoadIndirect(s[d - 1], d - 1); return true;
            case 0x81: EmitStoreIndirect(s[d - 2], s[d - 1], d); return true;
            case 0xFE15: EmitInit(s[d - 1], Top(0)); return true;
            case >= 0x58 and <= 0x66: EmitArithmetic(op, s, d); return true;
            case >= 0x67 and <= 0x6E:
            case 0x76 or 0xD1 or 0xD2 or 0xD3 or 0xD4 or 0xE0:
                EmitConvert(op, s[d - 1], d - 1);
                return true;
            case 0x72: Literal(_unit.UserString((int)ins.I)); c.Set(Slot(d, Ty.String)); return true;
            case 0x73: EmitNew((int)ins.I, s); return true;
            case 0x7A: Fault(s[d - 1].Fault); return false;
            case 0x7B: EmitLoadField(Field((int)ins.I), s[d - 1], index, d - 1); return true;
            case 0x7C: EmitFieldAddress(Field((int)ins.I), s[d - 1], d - 1); return true;
            case 0x7D: EmitStoreField(Field((int)ins.I), s, d); return true;
            case 0x7E:
                if (IsEmptyString((int)ins.I)) { Literal(""); c.Set(Slot(d, Ty.String)); return true; }
                {
                    var f = Field((int)ins.I);
                    StaticAddress(f, _a);
                    LoadSlot(_a, 0, f.Checked, Loaded(f.Checked, index, RefMode.Slot), d);
                    return true;
                }
            case 0x7F:
                {
                    var f = Field((int)ins.I);
                    StaticAddress(f, _a);
                    SlotAddress(_a, 0, f.Checked, d);
                    return true;
                }
            case 0x80:
                {
                    var f = Field((int)ins.I);
                    StaticAddress(f, _a);
                    StoreSlot(_a, 0, f.Checked, d - 1, s[d - 1]);
                    return true;
                }
            case 0x8D:
                {
                    var array = Ty.ArrayOf(_unit.TypeToken((int)ins.I));
                    c.I32(_x.Code(array)).Get(Top(0)).Emit(Op.Call, Context.NewArray).Set(Slot(d - 1, array));
                    c.Get(Slot(d - 1, array)).I64(-1).Emit(Op.I64Eq);
                    FaultIf(Faults.Overflow);
                    return true;
                }
            case 0x8E:
                Null(Top(0));
                c.Get(Top(0)).I64(32).Emit(Op.I64ShrU).Emit(Op.I32WrapI64).Set(Slot(d - 1, Ty.I4));
                return true;
            case 0x8F:
                {
                    var e = s[d - 2].Of!;
                    ElementAddress(Top(1), Top(0), ElementStride(e, _v));
                    if (e.Enum is null) c.Set(Slot(d - 2, Ty.RefTo(e, RefMode.Element)));
                    else
                    {
                        c.Set(_a);
                        SlotAddress(_a, 0, e, d - 2);
                    }
                    return true;
                }
            case (>= 0x90 and <= 0x9A) or 0xA3:
                {
                    var e = s[d - 2].Of!;
                    ElementAddress(Top(1), Top(0), ElementStride(e, _v));
                    if (e.Kind == Tk.Struct || e.Enum is not null)
                    {
                        c.Set(_a);
                        LoadSlot(_a, 0, e, Loaded(e, index, RefMode.Slot), d - 2);
                    }
                    else if (e.IsObject)
                    {
                        var handle = NewLocal(WasmType.I64);
                        var reference = NewLocal(WasmType.I64);
                        c.Mem(Op.I64Load, 3, 0).Set(_t64);
                        c.Get(_t64).Get(handle).Emit(Op.I64Ne);
                        c.BlockVoid(Op.If);
                        c.Get(_t64).I32(_x.Code(e)).Emit(Op.Call, Context.Handle).Set(reference);
                        Unexpected(reference);
                        c.Get(_t64).Set(handle);
                        c.Emit(Op.End);
                        c.Get(reference).Set(Slot(d - 2, e));
                    }
                    else
                    {
                        LoadElement(e);
                        c.Set(Slot(d - 2, e.OnStack));
                    }
                    return true;
                }
            case (>= 0x9B and <= 0xA2) or 0xA4:
                {
                    var e = s[d - 3].Of!;
                    ElementAddress(Top(2), Top(1), ElementStride(e, _v));
                    if (e.Kind == Tk.Struct || e.Enum is not null)
                    {
                        c.Set(_a);
                        StoreSlot(_a, 0, e, d - 1, s[d - 1]);
                    }
                    else if (e.IsObject) c.Get(Top(0)).I32(_x.Code(e)).Emit(Op.Call, Context.SetElement);
                    else
                    {
                        c.Get(Top(0));
                        StoreElement(e);
                    }
                    return true;
                }
            case 0xFE01 or 0xFE02 or 0xFE03 or 0xFE04 or 0xFE05:
                c.Get(Top(1)).Get(Top(0));
                // ceq cgt cgt.un clt clt.un, in the numbering of the branches.
                Compare(s[d - 1].Wasm, op switch { 0xFE01 => 0, 0xFE02 => 2, 0xFE03 => 7, 0xFE04 => 4, _ => 9 });
                c.Set(Slot(d - 2, Ty.I4));
                return true;
        }
        throw new DeclineException($"IL opcode 0x{op:X2}");
    }

    private void Literal(string text)
    {
        // The address in the low half, the length in the high half.
        _code.GlobalGet(Context.Data).I32(_x.Literal(text)).Emit(Op.I32Add).Emit(Op.I64ExtendI32U);
        _code.I64((long)text.Length << 32).Emit(Op.I64Or);
    }

    private void EmitLoadArg(int i, int index, int d)
    {
        var loaded = LoadedArg(i, index);
        if (loaded.Kind == Tk.Struct) Copy(_argLocal[i], 0, _fp, Temp(d, loaded.Model!.Cells), loaded.Model!.Cells);
        else if (_spilledArgs[i])
        {
            Frame((uint)_argCell[i] * 8);
            LoadCell(Arg(i), 0);
            _code.Set(Slot(d, loaded));
        }
        else _code.Get(_argLocal[i]).Set(Slot(d, loaded));
    }

    private void EmitLoadLocal(int i, int index, int d)
    {
        var loaded = LoadedLocal(i, index);
        var ty = Local(i);
        if (loaded.Kind == Tk.Struct) Copy(_fp, (uint)_localCell[i] * 8, _fp, Temp(d, loaded.Model!.Cells), loaded.Model!.Cells);
        else if (ty.Kind == Tk.Struct)
        {
            Frame((uint)_localCell[i] * 8);
            _code.Set(Slot(d, loaded));
        }
        else if (_spilledLocals[i])
        {
            Frame((uint)_localCell[i] * 8);
            LoadCell(ty, 0);
            _code.Set(Slot(d, loaded));
        }
        else _code.Get(_localLocal[i]).Set(Slot(d, loaded));
    }

    private void EmitStoreLocal(int i, int depth, Ty value)
    {
        var ty = Local(i);
        if (ty.Kind == Tk.Struct) Copy(_fp, Temp(depth, ty.Model!.Cells), _fp, (uint)_localCell[i] * 8, ty.Model!.Cells);
        else if (_spilledLocals[i]) StoreCell(ty, () => _code.Get(_fp), (uint)_localCell[i] * 8, () => _code.Get(Slot(depth, value)));
        else
        {
            _code.Get(Slot(depth, value));
            Narrow(ty);
            _code.Set(_localLocal[i]);
        }
    }

    private void EmitLoadIndirect(Ty r, int depth)
    {
        var c = _code;
        var address = Slot(depth, r);
        var ty = r.Of!;
        if (r.Mode == RefMode.Slot) LoadSlot(address, 0, ty, ty, depth);
        else if (ty.Kind == Tk.Struct) Copy(address, 0, _fp, Temp(depth, ty.Model!.Cells), ty.Model!.Cells);
        else
        {
            c.Get(address);
            if (r.Mode == RefMode.Element) LoadElement(ty);
            else LoadCell(ty, 0);
            c.Set(Slot(depth, ty.OnStack));
        }
    }

    private void EmitStoreIndirect(Ty r, Ty value, int d)
    {
        var c = _code;
        var address = Slot(d - 2, r);
        var ty = r.Of!;
        if (r.Mode == RefMode.Slot) StoreSlot(address, 0, ty, d - 1, value);
        else if (ty.Kind == Tk.Struct) Copy(_fp, Temp(d - 1, ty.Model!.Cells), address, 0, ty.Model!.Cells);
        else if (r.Mode == RefMode.Element)
        {
            c.Get(address).Get(Slot(d - 1, value));
            StoreElement(ty);
        }
        else StoreCell(ty, () => c.Get(address), 0, () => c.Get(Slot(d - 1, value)));
    }

    private void EmitInit(Ty r, uint address)
    {
        var ty = r.Of!;
        if (ty.Kind != Tk.Struct)
        {
            if (r.Mode == RefMode.Element) { _code.Get(address).Zero(ty.Wasm); StoreElement(ty); }
            else StoreCell(ty, () => _code.Get(address), 0, () => _code.Zero(ty.Wasm));
            return;
        }
        if (r.Mode == RefMode.Cells)
        {
            Zero(address, 0, ty.Model!.Cells);
            return;
        }
        var zeros = Temp(-1, ty.Model!.Cells);
        Zero(_fp, zeros, ty.Model.Cells);
        _code.Get(address).I32(_x.Struct(ty.Model));
        Frame(zeros);
        _code.Emit(Op.Call, Context.StructSet);
    }

    /// <summary>Puts the address of an object's fields in a local, after a null check.</summary>
    private void ObjectFields(Ty owner, uint reference, uint to)
    {
        if (!owner.NonNull) Null(reference);
        _code.Get(reference).Emit(Op.I32WrapI64).Set(to);
    }

    /// <summary>Leaves a pointer into a slot at a depth of the stack.</summary>
    private void SlotAddress(uint address, uint offset, Ty ty, int depth)
    {
        var c = _code;
        var r = AddressIn(ty, RefMode.Slot);
        if (ty.IsPrim)
        {
            Settle(address, offset, ty);
            offset += _v.PayloadOf(ty);
        }
        c.Get(address);
        if (offset != 0) c.I32((int)offset).Emit(Op.I32Add);
        c.Set(Slot(depth, r));
    }

    private void EmitLoadField(FieldModel f, Ty owner, int index, int depth)
    {
        var c = _code;
        var ty = f.Checked;
        var loaded = Loaded(ty, index, FieldMode(owner));
        if (FieldMode(owner) == RefMode.Cells)
        {
            // A struct in cells: a value in the frame, or a pointer to one.
            var offset = (uint)f.Owner.Offset(f) * 8;
            uint from;
            if (owner.Kind == Tk.Struct) { from = _fp; offset += Temp(depth, owner.Model!.Cells); }
            else from = Slot(depth, owner);
            if (loaded.Kind == Tk.Struct) Copy(from, offset, _fp, Temp(depth, loaded.Model!.Cells), loaded.Model!.Cells);
            else if (loaded.Kind == Tk.Ref) c.Get(from).I32((int)offset).Emit(Op.I32Add).Set(Slot(depth, loaded));
            else
            {
                c.Get(from);
                LoadCell(ty, offset);
                c.Set(Slot(depth, loaded));
            }
            return;
        }
        if (owner.Kind == Tk.Class) ObjectFields(owner, Slot(depth, owner), _a);
        else Fields(Slot(depth, owner), owner.Of!, _a, write: false);
        LoadSlot(_a, (uint)(_x.Slot(f) * _v.Size), ty, loaded, depth);
    }

    private void EmitFieldAddress(FieldModel f, Ty owner, int depth)
    {
        var c = _code;
        if (FieldMode(owner) == RefMode.Cells)
        {
            c.Get(Slot(depth, owner)).I32(f.Owner.Offset(f) * 8).Emit(Op.I32Add).Set(Slot(depth, AddressIn(f.Checked, RefMode.Cells)));
            return;
        }
        if (owner.Kind == Tk.Class) ObjectFields(owner, Slot(depth, owner), _a);
        else Fields(Slot(depth, owner), owner.Of!, _a, write: true);
        SlotAddress(_a, (uint)(_x.Slot(f) * _v.Size), f.Checked, depth);
    }

    private void EmitStoreField(FieldModel f, Ty[] s, int d)
    {
        var c = _code;
        var owner = s[d - 2];
        var ty = f.Checked;
        if (FieldMode(owner) == RefMode.Cells)
        {
            var offset = (uint)f.Owner.Offset(f) * 8;
            var to = Slot(d - 2, owner);
            if (ty.Kind == Tk.Struct) Copy(_fp, Temp(d - 1, ty.Model!.Cells), to, offset, ty.Model!.Cells);
            else StoreCell(ty, () => c.Get(to), offset, () => c.Get(Slot(d - 1, s[d - 1])));
            return;
        }
        if (owner.Kind == Tk.Class) ObjectFields(owner, Slot(d - 2, owner), _a);
        else Fields(Slot(d - 2, owner), owner.Of!, _a, write: true);
        StoreSlot(_a, (uint)(_x.Slot(f) * _v.Size), ty, d - 1, s[d - 1]);
    }

    // ── emission: arithmetic ───────────────────────────────────────────────

    private void EmitArithmetic(ushort op, Ty[] s, int d)
    {
        var c = _code;
        uint Top(int fromTop) => Slot(d - 1 - fromTop, s[d - 1 - fromTop]);
        switch (op)
        {
            case 0x58 or 0x59 or 0x5A:
                {
                    var ty = s[d - 1];
                    c.Get(Top(1)).Get(Top(0)).Emit((ty.Kind, op) switch
                    {
                        (Tk.I4, 0x58) => Op.I32Add, (Tk.I4, 0x59) => Op.I32Sub, (Tk.I4, _) => Op.I32Mul,
                        (Tk.I8, 0x58) => Op.I64Add, (Tk.I8, 0x59) => Op.I64Sub, (Tk.I8, _) => Op.I64Mul,
                        (Tk.R4, 0x58) => Op.F32Add, (Tk.R4, 0x59) => Op.F32Sub, (Tk.R4, _) => Op.F32Mul,
                        (_, 0x58) => Op.F64Add, (_, 0x59) => Op.F64Sub, _ => Op.F64Mul,
                    }).Set(Slot(d - 2, ty));
                    return;
                }
            case 0x5B or 0x5C or 0x5D or 0x5E: EmitDivide(op, s[d - 1], d); return;
            case 0x5F or 0x60 or 0x61:
                {
                    var wide = s[d - 1] == Ty.I8;
                    c.Get(Top(1)).Get(Top(0)).Emit(op switch
                    {
                        0x5F => wide ? Op.I64And : Op.I32And,
                        0x60 => wide ? Op.I64Or : Op.I32Or,
                        _ => wide ? Op.I64Xor : Op.I32Xor,
                    }).Set(Slot(d - 2, s[d - 1]));
                    return;
                }
            case 0x62 or 0x63 or 0x64:
                {
                    var wide = s[d - 2] == Ty.I8;
                    c.Get(Top(1)).Get(Top(0));
                    if (wide) c.Emit(Op.I64ExtendI32U);
                    c.Emit(op switch
                    {
                        0x62 => wide ? Op.I64Shl : Op.I32Shl,
                        0x63 => wide ? Op.I64ShrS : Op.I32ShrS,
                        _ => wide ? Op.I64ShrU : Op.I32ShrU,
                    }).Set(Slot(d - 2, s[d - 2]));
                    return;
                }
            case 0x65:
                switch (s[d - 1].Kind)
                {
                    case Tk.R8: c.Get(Top(0)).Emit(Op.F64Neg); break;
                    case Tk.R4: c.Get(Top(0)).Emit(Op.F32Neg); break;
                    case Tk.I8: c.I64(0).Get(Top(0)).Emit(Op.I64Sub); break;
                    default: c.I32(0).Get(Top(0)).Emit(Op.I32Sub); break;
                }
                c.Set(Top(0));
                return;
            case 0x66:
                c.Get(Top(0));
                if (s[d - 1] == Ty.I8) c.I64(-1).Emit(Op.I64Xor); else c.I32(-1).Emit(Op.I32Xor);
                c.Set(Top(0));
                return;
        }
        throw new DeclineException($"IL opcode 0x{op:X2}");
    }

    private void EmitDivide(ushort op, Ty ty, int d)
    {
        var c = _code;
        uint left = Slot(d - 2, ty), right = Slot(d - 1, ty);
        var remainder = op is 0x5D or 0x5E;
        var signed = op is 0x5B or 0x5D;
        if (ty == Ty.R4 || ty == Ty.R8)
        {
            var single = ty == Ty.R4;
            if (!remainder) c.Get(left).Get(right).Emit(single ? Op.F32Div : Op.F64Div);
            else
            {
                c.I32(Intrinsics.Remainder).Get(left);
                if (single) c.Emit(Op.F64PromoteF32);
                c.Get(right);
                if (single) c.Emit(Op.F64PromoteF32);
                c.Emit(Op.Call, Context.Math);
                if (single) c.Emit(Op.F32DemoteF64);
            }
            c.Set(left);
            return;
        }
        var wide = ty == Ty.I8;
        c.Get(right).Emit(wide ? Op.I64Eqz : Op.I32Eqz);
        FaultIf(Faults.DivideByZero);
        if (signed)
        {
            // MinValue / -1 overflows; WebAssembly traps where .NET throws.
            c.Get(right);
            if (wide) c.I64(-1).Emit(Op.I64Eq); else c.I32(-1).Emit(Op.I32Eq);
            c.Get(left);
            if (wide) c.I64(long.MinValue).Emit(Op.I64Eq); else c.I32(int.MinValue).Emit(Op.I32Eq);
            c.Emit(Op.I32And);
            FaultIf(Faults.Overflow);
        }
        c.Get(left).Get(right).Emit((wide, remainder, signed) switch
        {
            (true, true, true) => Op.I64RemS, (true, true, false) => Op.I64RemU,
            (true, false, true) => Op.I64DivS, (true, false, false) => Op.I64DivU,
            (false, true, true) => Op.I32RemS, (false, true, false) => Op.I32RemU,
            (false, false, true) => Op.I32DivS, _ => Op.I32DivU,
        }).Set(left);
    }

    private void EmitConvert(ushort op, Ty from, int depth)
    {
        var c = _code;
        var value = Slot(depth, from);
        c.Get(value);
        switch (op)
        {
            case 0x67 or 0x68 or 0x69 or 0x6D or 0xD1 or 0xD2:
                if (from == Ty.I8) c.Emit(Op.I32WrapI64);
                else if (from == Ty.R8) c.Sat(op == 0x6D ? Op.I32TruncSatF64U : Op.I32TruncSatF64S);
                else if (from == Ty.R4) c.Sat(op == 0x6D ? Op.I32TruncSatF32U : Op.I32TruncSatF32S);
                switch (op)
                {
                    case 0x67: c.Emit(Op.I32Extend8S); break;
                    case 0x68: c.Emit(Op.I32Extend16S); break;
                    case 0xD2: c.I32(0xFF).Emit(Op.I32And); break;
                    case 0xD1: c.I32(0xFFFF).Emit(Op.I32And); break;
                }
                c.Set(Slot(depth, Ty.I4));
                return;
            case 0xD3 or 0xD4 or 0xE0:
                if (from == Ty.I8)
                {
                    if (op == 0xD4)
                    {
                        // Checked: the long has to fit an index.
                        c.Get(value).Emit(Op.I32WrapI64).Emit(Op.I64ExtendI32S).Emit(Op.I64Ne);
                        FaultIf(Faults.Overflow);
                        c.Get(value);
                    }
                    c.Emit(Op.I32WrapI64);
                }
                c.Set(Slot(depth, Ty.I4));
                return;
            case 0x6A or 0x6E:
                if (from == Ty.I4) c.Emit(op == 0x6A ? Op.I64ExtendI32S : Op.I64ExtendI32U);
                else if (from == Ty.R8) c.Sat(op == 0x6A ? Op.I64TruncSatF64S : Op.I64TruncSatF64U);
                else if (from == Ty.R4) c.Sat(op == 0x6A ? Op.I64TruncSatF32S : Op.I64TruncSatF32U);
                c.Set(Slot(depth, Ty.I8));
                return;
            default: // conv.r4 conv.r8 conv.r.un
                if (from == Ty.I4) c.Emit(op == 0x76 ? Op.F64ConvertI32U : Op.F64ConvertI32S);
                else if (from == Ty.I8) c.Emit(op == 0x76 ? Op.F64ConvertI64U : Op.F64ConvertI64S);
                else if (from == Ty.R4 && op != 0x6B) c.Emit(Op.F64PromoteF32);
                if (op == 0x6B && from != Ty.R4) c.Emit(Op.F32DemoteF64);
                c.Set(Slot(depth, op == 0x6B ? Ty.R4 : Ty.R8));
                return;
        }
    }

    /// <summary>
    /// Pushes an i32 condition for two operands already on the operand stack.
    /// <paramref name="cond"/>: 0 eq, 1 ge, 2 gt, 3 le, 4 lt, 5 ne.un, 6 ge.un,
    /// 7 gt.un, 8 le.un, 9 lt.un.
    /// </summary>
    private void Compare(WasmType type, int cond)
    {
        var c = _code;
        if (type is WasmType.F32 or WasmType.F64)
        {
            // Unordered forms are true when either side is NaN.
            var (eq, ne, lt, gt, le, ge) = type == WasmType.F32
                ? (Op.F32Eq, Op.F32Ne, Op.F32Lt, Op.F32Gt, Op.F32Le, Op.F32Ge)
                : (Op.F64Eq, Op.F64Ne, Op.F64Lt, Op.F64Gt, Op.F64Le, Op.F64Ge);
            c.Emit(cond switch { 0 => eq, 1 => ge, 2 => gt, 3 => le, 4 => lt, 5 => ne, 6 => lt, 7 => le, 8 => gt, _ => ge });
            if (cond >= 6) c.Emit(Op.I32Eqz);
            return;
        }
        var wide = type == WasmType.I64;
        c.Emit(cond switch
        {
            0 => wide ? Op.I64Eq : Op.I32Eq,
            1 => wide ? Op.I64GeS : Op.I32GeS,
            2 => wide ? Op.I64GtS : Op.I32GtS,
            3 => wide ? Op.I64LeS : Op.I32LeS,
            4 => wide ? Op.I64LtS : Op.I32LtS,
            5 => wide ? Op.I64Ne : Op.I32Ne,
            6 => wide ? Op.I64GeU : Op.I32GeU,
            7 => wide ? Op.I64GtU : Op.I32GtU,
            8 => wide ? Op.I64LeU : Op.I32LeU,
            _ => wide ? Op.I64LtU : Op.I32LtU,
        });
    }

    /// <summary>What storing as a narrow type does to an int32.</summary>
    private void Narrow(Ty target)
    {
        switch (target.Kind)
        {
            case Tk.I1: _code.Emit(Op.I32Extend8S); break;
            case Tk.U1: _code.I32(0xFF).Emit(Op.I32And); break;
            case Tk.I2: _code.Emit(Op.I32Extend16S); break;
            case Tk.U2 or Tk.Char: _code.I32(0xFFFF).Emit(Op.I32And); break;
        }
    }

    // ── emission: calls ────────────────────────────────────────────────────

    private void EmitCall(int token, Ty[] s)
    {
        if (Compiled(token) is { } callee)
        {
            EmitCompiledCall(callee, callee.Params, s, s.Length - callee.Params.Length, null);
            return;
        }
        var r = _unit.Reference(token);
        if (r.Name == ".ctor") return; // object's own constructor
        var count = r.Params.Length + (r.IsInstance ? 1 : 0);
        var first = s.Length - count;
        var args = Enumerable.Range(first, count).Select(i => Slot(i, s[i])).ToArray();
        EmitIntrinsic(r.Name, r.Params, args);
        if (r.Result is not null) _code.Set(Slot(first, r.Result.OnStack));
    }

    /// <param name="self">For a struct's constructor: the cells to construct in.</param>
    private void EmitCompiledCall(MethodModel callee, Ty[] parms, Ty[] s, int first, uint? self)
    {
        var c = _code;
        var back = new List<(uint Slot, Ty Type, uint Cells)>();
        // Copies out of the runtime's slots come before the arguments: they can fault.
        for (var i = 0; i < parms.Length; i++)
        {
            var value = s[first + i];
            if (i == 0 && self is null && !callee.IsStatic && !callee.Owner.IsValueType && !value.NonNull) Null(Slot(first, value));
            if (parms[i].Kind != Tk.Ref || value.Mode != RefMode.Slot || value.Kind != Tk.Ref) continue;
            var cells = Temp(first + i, value.Of!.Model!.Cells, use: 2);
            c.Get(Slot(first + i, value));
            StructGet(value.Of, () => Frame(cells));
            if (!Purity.OnlyReads(callee, i + (self is null ? 0 : 1))) back.Add((Slot(first + i, value), value.Of, cells));
        }
        if (self is { } cellsAt) Frame(cellsAt);
        for (var i = 0; i < parms.Length; i++)
        {
            var value = s[first + i];
            // The callee owns a struct passed by value, so it gets the copy that
            // is on the stack already.
            if (value.Kind == Tk.Struct) Frame(Temp(first + i, value.Model!.Cells));
            else if (parms[i].Kind == Tk.Ref && value.Mode == RefMode.Slot) Frame(Temp(first + i, value.Of!.Model!.Cells, use: 2));
            else
            {
                c.Get(Slot(first + i, value));
                Narrow(parms[i]);
            }
        }
        var result = callee.Result;
        if (result?.Kind == Tk.Struct) Frame(Temp(first, result.Model!.Cells));
        c.Emit(Op.Call, (uint)callee.Function);
        if (result is not null && result.Kind != Tk.Struct) c.Set(Slot(first, result.OnStack));
        foreach (var (slot, ty, cells) in back)
        {
            c.Get(slot).I32(_x.Struct(ty.Model!));
            Frame(cells);
            c.Emit(Op.Call, Context.StructSet);
        }
        // A fault in the callee: unwind with it.
        c.GlobalGet(Context.Fault);
        c.BlockVoid(Op.If);
        ReturnNothing();
        c.Emit(Op.End);
    }

    private void EmitNew(int token, Ty[] s)
    {
        if (Compiled(token) is not { } ctor) return; // an exception: its fault says it all
        var cells = ctor.Owner.Cells;
        var first = s.Length - (ctor.Params.Length - 1);
        var at = Temp(first, cells, use: 1);
        Zero(_fp, at, cells);
        EmitCompiledCall(ctor, ctor.Params[1..], s, first, at);
        Copy(_fp, at, _fp, Temp(first, cells), cells);
    }

    private void EmitIntrinsic(string name, Ty[] parms, uint[] a)
    {
        var c = _code;
        var ty = parms.Length > 0 ? parms[^1].OnStack : Ty.I4;
        var unsigned = parms.Length > 0 && parms[^1].Kind is Tk.U4 or Tk.U8;
        var single = ty == Ty.R4;
        var floating = single || ty == Ty.R8;
        var wide = ty == Ty.I8;
        switch (name)
        {
            // string
            case "get_Length":
                Null(a[0]);
                c.Get(a[0]).I64(32).Emit(Op.I64ShrU).Emit(Op.I32WrapI64);
                return;
            case "get_Chars":
                ElementAddress(a[0], a[1], 2);
                c.Mem(Op.I32Load16U, 1, 0);
                return;
            case "op_Equality" or "op_Inequality" or "Equals":
                if (name == "Equals" && parms.Length == 1) Null(a[0]);
                c.Get(a[0]).Get(a[1]).Emit(Op.Call, Context.StringEquals);
                if (name == "op_Inequality") c.Emit(Op.I32Eqz);
                return;
            case "IsNullOrEmpty":
                c.Get(a[0]).I64(32).Emit(Op.I64ShrU).Emit(Op.I64Eqz);
                return;

            // BitConverter
            case "DoubleToInt64Bits": c.Get(a[0]).Emit(Op.I64ReinterpretF64); return;
            case "Int64BitsToDouble": c.Get(a[0]).Emit(Op.F64ReinterpretI64); return;
            case "SingleToInt32Bits": c.Get(a[0]).Emit(Op.I32ReinterpretF32); return;
            case "Int32BitsToSingle": c.Get(a[0]).Emit(Op.F32ReinterpretI32); return;

            // Math and MathF, where WebAssembly has the operation
            case "Sqrt": c.Get(a[0]).Emit(single ? Op.F32Sqrt : Op.F64Sqrt); return;
            case "Floor": c.Get(a[0]).Emit(single ? Op.F32Floor : Op.F64Floor); return;
            case "Ceiling": c.Get(a[0]).Emit(single ? Op.F32Ceil : Op.F64Ceil); return;
            case "Truncate": c.Get(a[0]).Emit(single ? Op.F32Trunc : Op.F64Trunc); return;
            case "Round": c.Get(a[0]).Emit(single ? Op.F32Nearest : Op.F64Nearest); return;
            case "Min" or "Max" when floating:
                c.Get(a[0]).Get(a[1]).Emit(name == "Min" ? (single ? Op.F32Min : Op.F64Min) : single ? Op.F32Max : Op.F64Max);
                return;
            case "Min" or "Max":
                c.Get(a[0]).Get(a[1]).Get(a[0]).Get(a[1]);
                Compare(ty.Wasm, name == "Min" ? (unsigned ? 9 : 4) : unsigned ? 7 : 2);
                c.Emit(Op.Select);
                return;
            case "Abs" when floating: c.Get(a[0]).Emit(single ? Op.F32Abs : Op.F64Abs); return;
            case "Abs":
                c.Get(a[0]);
                if (wide) c.I64(long.MinValue).Emit(Op.I64Eq); else c.I32(int.MinValue).Emit(Op.I32Eq);
                FaultIf(Faults.Overflow);
                if (wide) c.I64(0).Get(a[0]).Emit(Op.I64Sub).Get(a[0]).Get(a[0]).I64(0).Emit(Op.I64LtS);
                else c.I32(0).Get(a[0]).Emit(Op.I32Sub).Get(a[0]).Get(a[0]).I32(0).Emit(Op.I32LtS);
                c.Emit(Op.Select);
                return;
            case "Sign":
                c.Get(a[0]).Zero(ty.Wasm);
                Compare(ty.Wasm, 2);
                c.Get(a[0]).Zero(ty.Wasm);
                Compare(ty.Wasm, 4);
                c.Emit(Op.I32Sub);
                return;
            case "Clamp":
                {
                    int less = unsigned ? 9 : 4, more = unsigned ? 7 : 2;
                    void AsDouble(uint v)
                    {
                        c.Get(v);
                        if (single) c.Emit(Op.F64PromoteF32);
                        else if (!floating) c.Emit(wide ? (unsigned ? Op.F64ConvertI64U : Op.F64ConvertI64S) : unsigned ? Op.F64ConvertI32U : Op.F64ConvertI32S);
                    }
                    c.Get(a[1]).Get(a[2]);
                    Compare(ty.Wasm, more);
                    c.BlockVoid(Op.If);
                    AsDouble(a[1]);
                    AsDouble(a[2]);
                    c.I32(single ? 32 : floating ? 64 : 0).Emit(Op.Call, Context.BadClamp);
                    Fault(Faults.Clamp);
                    c.Emit(Op.End);
                    // value < min ? min : value > max ? max : value
                    c.Get(a[1]).Get(a[2]).Get(a[0]).Get(a[0]).Get(a[2]);
                    Compare(ty.Wasm, more);
                    c.Emit(Op.Select).Get(a[0]).Get(a[1]);
                    Compare(ty.Wasm, less);
                    c.Emit(Op.Select);
                    return;
                }
        }
        // The rest of a maths library is the runtime's.
        c.I32(Intrinsics.Functions[(name, parms.Length)]);
        foreach (var x in a)
        {
            c.Get(x);
            if (single) c.Emit(Op.F64PromoteF32);
        }
        if (a.Length == 1) c.F64(0);
        c.Emit(Op.Call, Context.Math);
        if (single) c.Emit(Op.F32DemoteF64);
    }
}

/// <summary>Methods of the framework that compiled code has its own version of.</summary>
internal static class Intrinsics
{
    public const int Remainder = 22;

    /// <summary>Functions by the number the runtime knows them by (<c>numerics::elementary</c>).</summary>
    public static readonly Dictionary<(string, int), int> Functions = new()
    {
        [("Sin", 1)] = 0, [("Cos", 1)] = 1, [("Tan", 1)] = 2, [("Asin", 1)] = 3, [("Acos", 1)] = 4, [("Atan", 1)] = 5,
        [("Exp", 1)] = 6, [("Log", 1)] = 7, [("Log10", 1)] = 8, [("Log2", 1)] = 9, [("Cbrt", 1)] = 10,
        [("Pow", 2)] = 20, [("Atan2", 2)] = 21, [("Log", 2)] = 23,
    };

    public static bool Knows(string type, string name, Ty[] parms)
    {
        bool All(params Tk[] kinds) => parms.Length > 0 && parms.All(p => p == parms[0] && Array.IndexOf(kinds, p.Kind) >= 0);
        switch (type)
        {
            case "System.String":
                return name switch
                {
                    "get_Length" => parms.Length == 0,
                    "get_Chars" => parms.Length == 1 && parms[0] == Ty.I4,
                    "op_Equality" or "op_Inequality" => parms.Length == 2 && All(Tk.String),
                    "Equals" => parms.Length is 1 or 2 && All(Tk.String),
                    "IsNullOrEmpty" => true,
                    _ => false,
                };
            case "System.BitConverter":
                return name is "DoubleToInt64Bits" or "Int64BitsToDouble" or "SingleToInt32Bits" or "Int32BitsToSingle";
            case "System.Math" or "System.MathF":
                return name switch
                {
                    "Sqrt" or "Floor" or "Ceiling" or "Truncate" or "Round" => parms.Length == 1 && All(Tk.R4, Tk.R8),
                    "Min" or "Max" => parms.Length == 2 && All(Tk.I1, Tk.U1, Tk.I2, Tk.U2, Tk.I4, Tk.U4, Tk.I8, Tk.U8, Tk.R4, Tk.R8),
                    "Abs" or "Sign" => parms.Length == 1 && All(Tk.I4, Tk.I8, Tk.R4, Tk.R8),
                    "Clamp" => parms.Length == 3 && All(Tk.I4, Tk.I8, Tk.R4, Tk.R8),
                    _ => Functions.ContainsKey((name, parms.Length)) && (parms.Length == 1 || !(name == "Log" && parms[0] == Ty.R4)) && All(Tk.R4, Tk.R8),
                };
            default:
                return false;
        }
    }
}

/// <summary>What a method does with a struct it was handed by reference.</summary>
internal static class Purity
{
    private static readonly HashSet<(MethodModel, int)> InProgress = new();

    /// <summary>The parameter is only read: a copy does as well.</summary>
    public static bool OnlyReads(MethodModel m, int parameter)
    {
        if (!InProgress.Add((m, parameter))) return false;
        try
        {
            for (var i = 0; i < m.Code.Count; i++)
            {
                var ins = m.Code[i];
                if (ins.Op is 0x0F or 0x10 && ins.I == parameter) return false;
                if (!(ins.Op == 0x02 + parameter && parameter < 4) && !(ins.Op == 0x0E && ins.I == parameter)) continue;
                if (i + 1 == m.Code.Count) return false;
                var next = m.Code[i + 1];
                if (next.Op is 0x7B or 0x71) continue;
                if (next.Op == 0x28 && m.Unit.ByToken.TryGetValue((int)next.I, out var callee) && callee.Params.Length == 1 && OnlyReads(callee, 0)) continue;
                return false;
            }
            return true;
        }
        finally
        {
            InProgress.Remove((m, parameter));
        }
    }

    /// <summary>It can reach nothing but the parameter and values it was given.</summary>
    public static bool KeepsToItself(MethodModel m, int parameter)
    {
        for (var i = 0; i < m.Params.Length; i++)
            if (i != parameter && (m.Params[i].IsObject || m.Params[i].Kind == Tk.Ref)) return false;
        return m.Code.All(ins => ins.Op is not (0x7E or 0x7F or 0x80) && !(ins.Op is 0x28 or 0x6F or 0x73 && (int)ins.I >> 24 == 0x06));
    }
}
