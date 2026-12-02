![Rustzor: C# Razor apps in the browser, powered by Rust and WebAssembly](images/banner-launch-1536x1024.png)

# Rustzor 0.1.0-preview.4: debug your C# in the browser, keep your state on save, and compile hot code 35× faster

*Built by Gravicode Studios, led by Kang Fadhil.*

Rustzor lets you write web apps the way a C# developer already knows how: Razor components, ordinary classes, `async`/`await`, LINQ, dependency injection. `dotnet build` turns them into a static site, and in the browser your assemblies run on **RustNetRuntime**, an ECMA-335 runtime written in Rust and compiled to WebAssembly. No Mono, no server-side runtime, no JavaScript to write unless you want to.

Preview 4 is about the everyday loop of building an app: debugging, reloading, and speed.

## Debug C# in the browser, from your editor

![Debug C# in the browser](images/card-debugging-1024.png)

Set a breakpoint on a line of a `.razor` or `.cs` file, click a button in the page, and the page stops on that line. Your editor shows the call stack, the locals and arguments, and the fields of the component (`_count = 3`), and you step over, into and out, then continue.

It works in three editors:

- **VS Code**: the Rustzor extension (0.2.0) adds a `rustzor` debugger. Press F5.
- **Visual Studio 2022 and 2026**: the Rustzor extension adds *Debug › Debug Rustzor App in Browser*.
- **Rider and IntelliJ IDEA**: the Rustzor plugin plugs into the free LSP4IJ plugin's debugger.

Behind all three is `rustzor dap`, a Debug Adapter Protocol server: it builds and serves your app, and the runtime in the page stops at your breakpoints. Lines and variable names come from the portable PDBs the .NET SDK already writes. It is a first version: there is no pause button, no expression evaluation and no exception breakpoints yet.

## Save, rebuild, keep your state

![Hot reload that keeps state](images/card-hot-reload-1024.png)

`rustzor serve` has always rebuilt and reloaded the page on save. Now the page comes back as you left it: counters, half-filled forms, lists you added to, the basket in a singleton service, and the scroll position. Before the reload, the fields of your components and services are written down; after it, each component in the same place gets them back. Parameters come from the parent as the new code gives them.

## Ahead-of-time compilation, in the runtime's own memory

![35× faster with AOT](images/card-aot-1024.png)

Build with `-p:RustzorAot=true` and the methods the compiler can take are compiled to WebAssembly. In preview 4 that is much more than numeric kernels: instance methods, your own classes and structs, arrays of structs, statics, strings, `ref` locals and recursion. The compiled code reads and writes your objects where the runtime keeps them, with nothing copied in or out.

On the benchmark that ships with Rustzor (`tests/AotBench`), the same program prints the same output on .NET, interpreted and AOT-compiled, and takes about **1,700 ms interpreted and 50 ms compiled**. What a whole app gains depends on how much of its time is in compiled methods: code that renders components and calls the browser stays interpreted. Methods the compiler cannot take keep running on the interpreter exactly as before, so AOT changes speed, never results.

## And more

- **WebGPU renderer**: `Rustzor.Graphics` draws 3D scenes on WebGPU where the browser has it, and on WebGL 2 where it does not, with the same picture from both.
- **Components**: `DataAnnotationsValidator`, `InputRadioGroup`, `InputFile`, `Virtualize`, `HeadContent`, sections, `ErrorBoundary`, route constraints and query parameters.
- **Class library**: `System.Text.Json`, `HttpClient` over `fetch`, data annotations, and 48 cultures, including `id-ID`.
- **Browser APIs**: every one of the `Rustzor.Browser.*` libraries now has a test in Chrome, from Workers and Push to WebXR, USB and Bluetooth (device APIs against mocks).
- **Tested on every push**: the CI on GitHub builds the runtime and the solution and runs all thirteen sample apps in Chrome on Linux.

## What people build with it

The repository has thirteen sample apps, each with its own end-to-end tests: a CRM, an ERP, a point of sale, video calls, a design tool, a photo editor, a GIS flood map, a CAD design review, an AI front-desk assistant, a multiplayer 3D game, and a water treatment plant digital twin.

![The Bening digital twin](../images/sample-bening.png)

## Try it

```bash
dotnet tool install -g Rustzor.Cli --prerelease
rustzor new app Shop
cd Shop
rustzor serve
```

- Code and docs: https://github.com/DotNetVibeCoderz/Vibe_Framework/tree/main/Rustzor
- Packages: https://www.nuget.org/packages?q=Rustzor
- VS Code: search **Rustzor** in the Extensions view
- Visual Studio: Extensions › Manage Extensions › **Rustzor**
- Rider and IntelliJ IDEA: Settings › Plugins › **Rustzor** (with LSP4IJ)

Rustzor is in preview: APIs may change before 1.0, and the [limitations page](../en/limitations.md) says what is not there yet. Issues and feedback are welcome on GitHub.

*Built by Gravicode Studios, led by Kang Fadhil.*
