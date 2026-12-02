# Build modes: interpreted and AOT

Rustzor has two build modes. Both produce a static site and run on the same runtime.

| | Interpreted (default) | AOT (`-p:RustzorAot=true`) |
| --- | --- | --- |
| What runs your code | RustNetRuntime's IL interpreter | The methods the AOT compiler can take: compiled WebAssembly. Everything else: the interpreter |
| Build time | Fast | Adds a compile step (a second or two) |
| Download | `rustzor.wasm` + your DLLs | The same, plus a small `app.aot.wasm` |
| Reflection, `dynamic` dispatch, all of the BCL | Yes | Yes (those methods stay interpreted) |
| Best for | Business apps, forms, dashboards, development | Games, simulations, image processing, maths |

## Turning AOT on

```bash
dotnet build -p:RustzorAot=true
dotnet publish -c Release -p:RustzorAot=true
```

or in the project file:

```xml
<PropertyGroup>
  <RustzorAot>true</RustzorAot>
</PropertyGroup>
```

## What gets compiled

The AOT compiler (`Rustzor.Build aot`) looks at every method of your own assemblies (not `Rustzor.*`, `System.*` or `Microsoft.*`). It compiles a method, static or instance, when it can translate everything the method does:

- **Types**: primitives (`bool`, `char`, the integer types, `float`, `double`), enums, `string`, your own classes and structs, and one-dimensional arrays of any of these.
- **Code**: arithmetic, comparisons, conversions, branches, `switch`; array elements, also through `ref` (`ref var p = ref items[i]`, `a[i] += x`); fields of objects and structs; static fields; `new` of a struct, and `new T[n]` outside a loop; `string.Length`, `s[i]`, `==`, `string.IsNullOrEmpty`, `string.Empty` and string literals; `Math` and `MathF`; calls to other compiled methods, including recursive ones; `throw new ArgumentException("…")`, and the same with `InvalidOperationException` and `NotSupportedException`.
- **Faults** become the exception the interpreter would have thrown, with the same message: index out of range, null reference, division by zero, overflow, a too-deep recursion (`StackOverflowException`) and `Math.Clamp` with `min > max`.

It declines, and the method keeps running on the interpreter:

- exception handlers (`try`, `using`, `foreach` over a list), generics, boxing, lambdas and delegates, `object`, interfaces, `is`/`as` casts;
- making objects (`new Foo()` of a class), strings that are built (`+`, interpolation), and calls into the framework other than the ones above;
- a virtual call that could land in an override, and a type whose base class comes from another assembly (such as a component's `ComponentBase`);
- a struct with a reference field, or with an explicit layout;
- `new T[n]` inside a loop (nothing is collected while compiled code runs, so it does not allocate repeatedly).

A method that calls a declined method is declined too. Because a declined method runs exactly as before, AOT can change speed but never results.

The build writes `obj/<config>/net10.0/rustzor-aot/aot-report.txt`, listing every method as compiled or interpreted, with the reason. Read it to see which of your hot paths qualify; often a small change moves a loop into compiled code: put the numeric work in a method of its own, take the list's array (or keep a `T[]`), and leave formatting and logging to the caller.

```csharp
struct Particle { public double X, Y, Vx, Vy; public int Bounces; }

static class Physics
{
    public static double Gravity = 9.81;

    // Compiled: structs in an array, a static, a ref local.
    public static void Step(Particle[] ps, double dt)
    {
        for (var i = 0; i < ps.Length; i++)
        {
            ref var p = ref ps[i];
            p.Vy -= Gravity * dt;
            p.X += p.Vx * dt;
            p.Y += p.Vy * dt;
            if (p.Y < 0) { p.Y = -p.Y; p.Vy = -p.Vy * 0.9; p.Bounces++; }
        }
    }
}
```

## How it works

Compiled code works in the runtime's own memory: the AOT module imports the memory of `rustzor.wasm`, so an array's elements, an object's fields and a type's statics are read and written where the runtime keeps them. Nothing is copied on the way in or out, and a method that looks at one element of a large array costs one look. That is sound because nothing moves while compiled code runs: it never calls back into the interpreter, so no collection starts and no type loads, and every array access is checked against the array's length.

Compiled code knows how the runtime lays a value out. `scripts/build-runtime.sh` asks the runtime and writes the answer to `aot-layout.txt` next to it; the compiler reads it and names it in the manifest. A runtime with another layout installs nothing, and the app runs interpreted: a stale module costs speed, never correctness.

`float` arithmetic is rounded to single precision after every operation, as on .NET, and conversions from floating point to integers saturate (.NET 9 and later).

## How much faster

`tests/aot.sh` runs `tests/AotBench` (numeric kernels, structs in arrays, objects, strings, statics, recursion and faults) on .NET, interpreted and AOT-compiled, and fails if the outputs differ. On Node 24 on a desktop machine:

| | Time |
| --- | --- |
| Interpreted | about 1,700 ms |
| AOT | about 50 ms |

How much an app gains depends on how much of its time is in compiled methods: code that renders components and calls the browser stays interpreted.

## Which mode runs

When `boot.json` names an AOT module, `rustzor.js` loads it after the assemblies; the console line at start-up says how many methods it installed, and `Rustzor.runtime.stats()` counts `aotCalls`. To compare, start the page with the interpreter only:

```js
start({ interpretOnly: true });
```
