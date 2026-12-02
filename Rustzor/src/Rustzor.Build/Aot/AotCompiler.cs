using System.Text;

namespace Rustzor.Build.Aot;

/// <summary>
/// Rustzor's ahead-of-time compiler: IL to WebAssembly, for the methods it can
/// take, with everything else left to the interpreter.
/// </summary>
/// <remarks>
/// <para>
/// <b>What it compiles.</b> Static and instance methods of an app's own types
/// whose parameters, locals and result are primitives, enums, strings, the
/// app's classes and structs, and one-dimensional arrays of those. Their
/// bodies may use arithmetic, comparisons, conversions, branches,
/// <c>switch</c>, array elements (also through <c>ref</c>), the fields of
/// objects and structs, statics, <c>new</c> of a struct or of an array outside
/// a loop, string length, characters and equality, <c>System.Math</c> and
/// <c>MathF</c>, calls to other compiled methods, and
/// <c>throw new ArgumentException("…")</c> (also <c>InvalidOperationException</c>
/// and <c>NotSupportedException</c>).
/// </para>
/// <para>
/// <b>What it declines</b>, and says so in <c>aot-report.txt</c>: exception
/// handlers, generics, boxing, delegates, making objects, calls into the
/// framework other than the ones above, virtual calls that may land in an
/// override. A declined method runs on the interpreter exactly as before, so
/// AOT can only change speed, never results: the contract RustNetRuntime's JIT
/// keeps too.
/// </para>
/// <para>
/// <b>Where it works.</b> The module imports the runtime's linear memory:
/// compiled code reads the elements of an array, the fields of an object and
/// the statics of a type where the runtime keeps them. The runtime measures
/// how it lays a value out (<c>aot-layout.txt</c>, written by
/// <c>scripts/build-runtime.sh</c>); the manifest names that layout, and a
/// runtime with another one installs nothing.
/// </para>
/// </remarks>
public static class AotCompiler
{
    /// <summary>Export every compiled method, not only the worthwhile ones (testing).</summary>
    public static bool ExportAll = Environment.GetEnvironmentVariable("RUSTZOR_AOT_EXPORT_ALL") == "1";

    public static int Run(string assemblyDir, string entry, string outputDir, string runtimeDir)
    {
        _ = entry;
        var layoutFile = Path.Combine(runtimeDir, "aot-layout.txt");
        if (!File.Exists(layoutFile))
        {
            Console.Error.WriteLine($"Rustzor AOT: {layoutFile} is missing; rebuild the runtime with scripts/build-runtime.sh.");
            return 1;
        }
        Directory.CreateDirectory(outputDir);
        var context = new Context(new Layout(File.ReadAllText(layoutFile)));
        var module = context.Module;

        var units = new List<Unit>();
        foreach (var path in Directory.GetFiles(assemblyDir, "*.dll").OrderBy(p => p, StringComparer.Ordinal))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            // The framework libraries are interop and UI: nothing here to gain.
            if (name.StartsWith("Rustzor.", StringComparison.Ordinal) || name.StartsWith("Microsoft.", StringComparison.Ordinal) || name.StartsWith("System.", StringComparison.Ordinal))
                continue;
            try
            {
                units.Add(new Unit(path));
            }
            catch (BadImageFormatException)
            {
            }
        }
        foreach (var unit in units) unit.ReadMethods();
        var all = units.SelectMany(u => u.Methods).ToList();

        // Translate as a dry run until nothing changes: a method that fails is
        // declined, which can decline its callers, and whether a callee makes
        // arrays is only known once it is translated.
        bool changed;
        var rounds = 0;
        do
        {
            changed = false;
            foreach (var m in all.Where(m => m.Decline is null))
            {
                var allocated = m.Allocates;
                try
                {
                    new Translator(context, m).Translate();
                    if (m.Allocates != allocated) changed = true;
                }
                catch (DeclineException e)
                {
                    m.Decline = e.Message;
                    changed = true;
                }
            }
        } while ((changed || ++rounds < 2) && rounds < 50);

        // Declare first, so calls between compiled methods can name each other.
        var compiled = all.Where(m => m.Decline is null).ToList();
        foreach (var m in compiled) m.Function = module.Declare(module.TypeOf(m.WasmParams().ToArray(), m.WasmResults()));

        context.Reset();
        var defined = new List<MethodModel>();
        foreach (var m in compiled)
        {
            try
            {
                var (locals, body) = new Translator(context, m, recursive: m.Reachable().Contains(m)).Translate();
                module.Define(m.Function, locals, body);
                defined.Add(m);
            }
            catch (DeclineException e)
            {
                // Should not happen after the dry run; the function stays a trap.
                m.Decline = "second pass: " + e.Message;
                module.Define(m.Function, new List<WasmType>(), new byte[] { Op.Unreachable, Op.End });
            }
        }

        var methods = new StringBuilder();
        var report = new StringBuilder();
        var index = 0;
        foreach (var m in all)
        {
            var name = $"{m.Unit.Name}::{m.Name}";
            if (m.Decline is not null)
            {
                report.AppendLine($"  interpreted  {name}  ({m.Decline})");
                continue;
            }
            if (!m.WorthExporting || m.Reachable().Any(c => c.Decline is not null))
            {
                report.AppendLine($"  compiled     {name}  (called from compiled code only)");
                continue;
            }
            module.ExportFunction("t" + index, Trampoline(context, m));
            methods.Append($"method|{m.Unit.Name}|0x{m.Token:X8}|{index}|{string.Join(",", m.Params.Select(context.Shape))}|{context.Shape(m.Result)}|{Inits(m)}\n");
            report.AppendLine($"  compiled     {name}  -> t{index}");
            index++;
        }
        module.ExportFunction("init", Init(context));
        module.Data = context.DataBytes;

        var manifest = new StringBuilder("# Rustzor AOT manifest\n");
        context.WriteManifest(manifest);
        manifest.Append(methods);

        File.WriteAllBytes(Path.Combine(outputDir, "app.aot.wasm"), module.ToBytes());
        File.WriteAllText(Path.Combine(outputDir, "app.aot.txt"), manifest.ToString());
        File.WriteAllText(Path.Combine(outputDir, "aot-report.txt"),
            $"Rustzor AOT: {defined.Count} of {all.Count} methods compiled to WebAssembly, {index} callable from the interpreter.{Environment.NewLine}{report}");
        Console.WriteLine($"Rustzor AOT: {defined.Count} of {all.Count} methods compiled to WebAssembly ({index} entry points). Report: {Path.Combine(outputDir, "aot-report.txt")}");
        return 0;
    }

    /// <summary>
    /// The types whose static constructor must have run: of the statics and
    /// callees it reaches, and its own. <c>!</c> marks a precise one, which only
    /// the interpreter may run.
    /// </summary>
    private static string Inits(MethodModel m)
    {
        var types = new HashSet<TypeModel>(m.Inits);
        foreach (var c in m.Reachable())
        {
            types.UnionWith(c.Inits);
            if (c.Owner.HasInit) types.Add(c.Owner);
        }
        if (m.Owner.HasInit) types.Add(m.Owner);
        return string.Join(",", types.Select(t => $"0x{t.Token:X8}{(t.EarlyInit ? "" : "!")}"));
    }

    /// <summary>
    /// <c>init(data, statics, stack, stackEnd)</c>: where the runtime put what
    /// the module shares with it. Copies the string literals in.
    /// </summary>
    private static int Init(Context x)
    {
        var m = x.Module;
        var i = WasmType.I32;
        var index = m.Declare(m.TypeOf(new[] { i, i, i, i }, Array.Empty<WasmType>()));
        var c = new WasmCode();
        c.Get(0).GlobalSet(Context.Data);
        c.Get(1).GlobalSet(Context.Statics);
        c.Get(2).GlobalSet(Context.StackBase);
        c.Get(2).GlobalSet(Context.StackPointer);
        c.Get(3).GlobalSet(Context.StackLimit);
        c.Get(0).I32(0).I32(x.DataBytes.Length).MemoryInit(0);
        c.Emit(Op.End);
        m.Define(index, new List<WasmType>(), c.ToArray());
        return index;
    }

    /// <summary>
    /// <c>t(args) -> i64</c>: what the interpreter calls. Reads each argument
    /// from its 8-byte cell, calls the method, and writes the fault code in the
    /// cell before the arguments.
    /// </summary>
    private static int Trampoline(Context x, MethodModel m)
    {
        var module = x.Module;
        var index = module.Declare(module.TypeOf(new[] { WasmType.I32 }, new[] { WasmType.I64 }));
        var c = new WasmCode();
        c.I32(0).GlobalSet(Context.Fault);
        c.I32(0).GlobalSet(Context.Depth);
        c.GlobalGet(Context.StackBase).GlobalSet(Context.StackPointer);
        for (var p = 0; p < m.Params.Length; p++)
        {
            c.Get(0);
            var offset = (uint)(p * 8);
            switch (m.Params[p].OnStack.Kind)
            {
                case Tk.I8: c.Mem(Op.I64Load, 3, offset); break;
                case Tk.R8: c.Mem(Op.F64Load, 3, offset); break;
                case Tk.R4: c.Mem(Op.F64Load, 3, offset).Emit(Op.F32DemoteF64); break;
                case Tk.String or Tk.Class or Tk.Array: c.Mem(Op.I64Load, 3, offset); break;
                default: c.Mem(Op.I32Load, 2, offset); break; // and a struct's cells
            }
        }
        // A struct result goes over the arguments.
        if (m.Result?.Kind == Tk.Struct) c.Get(0);
        c.Emit(Op.Call, (uint)m.Function);
        switch (m.Result?.OnStack.Kind)
        {
            case null or Tk.Struct: c.I64(0); break;
            case Tk.I8 or Tk.String or Tk.Class or Tk.Array: break;
            case Tk.R8: c.Emit(Op.I64ReinterpretF64); break;
            case Tk.R4: c.Emit(Op.F64PromoteF32).Emit(Op.I64ReinterpretF64); break;
            default: c.Emit(Op.I64ExtendI32S); break;
        }
        c.Get(0).I32(8).Emit(Op.I32Sub).GlobalGet(Context.Fault).Mem(Op.I32Store, 2, 0);
        c.Emit(Op.End);
        module.Define(index, new List<WasmType>(), c.ToArray());
        return index;
    }
}
