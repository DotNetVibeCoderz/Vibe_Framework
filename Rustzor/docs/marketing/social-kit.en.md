# Social kit (English)

Ready-to-post text for the 0.1.0-preview.4 launch. Each post names its image (in [`images/`](images)). Link: https://github.com/DotNetVibeCoderz/Vibe_Framework/tree/main/Rustzor

Hashtags to pick from: #dotnet #csharp #webassembly #wasm #rustlang #razor #webdev #opensource

---

## X (Twitter): launch thread

**1/6** · image: `banner-launch-1536x1024.png`
> Rustzor 0.1.0-preview.4 is out 🎉
> Write browser apps in C# with Razor components; they run on RustNetRuntime, a .NET runtime written in Rust and compiled to WebAssembly.
> This release: debugging in your editor, hot reload that keeps state, and a much wider AOT compiler. 🧵

**2/6** · image: `card-debugging-1024.png`
> Set a breakpoint in a .razor or .cs file, click in the page, and it stops on that line: the stack, locals and component fields in your editor, plus step over/into/out.
> VS Code, Visual Studio 2022/2026, Rider and IntelliJ IDEA.

**3/6** · image: `card-hot-reload-1024.png`
> `rustzor serve` rebuilds on save, and now the page comes back as you left it: counters, half-filled forms, lists, the basket in a service, even the scroll position.

**4/6** · image: `card-aot-1024.png`
> AOT now takes instance methods, classes, structs, statics, strings and recursion, and works in the runtime's own memory.
> Our benchmark: ~1,700 ms interpreted → ~50 ms compiled, with identical output on .NET, interpreted and AOT.

**5/6** · image: `../images/sample-tilik.png`
> Also new: a WebGPU renderer (WebGL 2 as the fallback), DataAnnotationsValidator, Virtualize, InputFile, sections, System.Text.Json, HttpClient over fetch, and 48 cultures.
> 13 sample apps, all tested in Chrome on every push.

**6/6**
> Try it:
> dotnet tool install -g Rustzor.Cli --prerelease
> rustzor new app Shop && cd Shop && rustzor serve
> It's a preview; feedback welcome 👇
> https://github.com/DotNetVibeCoderz/Vibe_Framework/tree/main/Rustzor
> #dotnet #csharp #webassembly

---

## LinkedIn · image: `banner-launch-1536x1024.png`

> **Rustzor 0.1.0-preview.4: C# in the browser, now with a debugger**
>
> Rustzor lets C# developers build web apps with Razor components and the tools they already use. In the browser, your assemblies run on RustNetRuntime, an ECMA-335 runtime written in Rust and compiled to WebAssembly: no Mono, no server-side runtime.
>
> What is new in preview 4:
> 🐞 **Debugging in your editor.** Breakpoints in .razor and .cs files stop the page; see the stack, locals and component fields; step through. VS Code, Visual Studio 2022/2026, Rider and IntelliJ IDEA.
> 🔁 **Hot reload that keeps state.** Save, and the page comes back with its counters, forms, lists and scroll position.
> ⚡ **Wider AOT.** Classes, structs, statics, strings and recursion compile to WebAssembly and work in the runtime's memory. On our benchmark: about 1,700 ms interpreted, 50 ms compiled.
> 🧊 **WebGPU** rendering for 3D, with WebGL 2 as the fallback.
>
> Thirteen sample apps (CRM, ERP, POS, video calls, a photo editor, a GIS map, a CAD viewer, a multiplayer game, a digital twin) show what it can do, and every one of them is tested in Chrome on each push.
>
> It is a preview, so APIs may still change, and the docs list what is not there yet. If you write C#, give it ten minutes:
> `dotnet tool install -g Rustzor.Cli --prerelease`
>
> https://github.com/DotNetVibeCoderz/Vibe_Framework/tree/main/Rustzor
>
> Built by Gravicode Studios, led by Kang Fadhil.
> #dotnet #csharp #webassembly #opensource

---

## Facebook / Discord · image: `card-debugging-1024.png`

> New Rustzor preview! You can now debug your C# in the browser: put a breakpoint in a Razor component, click in the page, and your editor stops there with the variables in view. Works in VS Code, Visual Studio and Rider.
> Also: hot reload that keeps your state, a faster AOT compiler, WebGPU graphics.
> Get started: `dotnet tool install -g Rustzor.Cli --prerelease`
> https://github.com/DotNetVibeCoderz/Vibe_Framework/tree/main/Rustzor

---

## Reddit (r/dotnet, r/csharp, r/WebAssembly)

**Title:** Rustzor preview 4: Razor components on a .NET runtime written in Rust (WASM), now with a debugger, stateful hot reload and a wider AOT

**Body:**
> I've been working on Rustzor, a way to run C# Razor apps in the browser on RustNetRuntime, an ECMA-335 runtime written in Rust and compiled to WebAssembly (no Mono).
>
> Preview 4 adds:
> - **Debugging** through a DAP server (`rustzor dap`): breakpoints in .razor/.cs, stack, locals, fields, stepping. Extensions for VS Code and Visual Studio, a plugin for Rider/IntelliJ (via LSP4IJ). No pause, expression evaluation or exception breakpoints yet.
> - **Hot reload that keeps state**: component and service fields are restored after the rebuild.
> - **AOT** that now handles classes, structs, statics, strings and recursion, working in the runtime's own memory. On the included benchmark: ~1,700 ms interpreted vs ~50 ms AOT, identical output to .NET.
> - WebGPU renderer, more components (Virtualize, InputFile, DataAnnotationsValidator, sections), System.Text.Json, HttpClient over fetch, 48 cultures.
>
> It's a preview and there are real limitations (listed in the docs). Happy to answer questions about the runtime or the AOT compiler.
>
> https://github.com/DotNetVibeCoderz/Vibe_Framework/tree/main/Rustzor

---

## Short posts (for any channel)

- ⚡ C# compiled ahead of time to WebAssembly, working in the runtime's own memory. ~1,700 ms → ~50 ms on our benchmark. Rustzor preview 4. · `card-aot-1024.png`
- 🐞 Breakpoint in a .razor file → the page stops → your editor shows the component's fields. Rustzor preview 4. · `card-debugging-1024.png`
- 🔁 Save. Rebuild. Keep your state. `rustzor serve`. · `card-hot-reload-1024.png`
- 🧱 Rust runtime, your C#, Razor UI, every browser API. One command to start: `dotnet tool install -g Rustzor.Cli --prerelease` · `story-architecture-1024x1536.png`
