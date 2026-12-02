# Rustzor fact sheet · Lembar fakta Rustzor

![Rustzor](images/banner-launch-1536x1024.png)

## English

**What it is.** A web platform for C#: Razor components and ordinary C# become a static site, and the browser runs your assemblies on RustNetRuntime, an ECMA-335 runtime written in Rust and compiled to WebAssembly.

**Who it is for.** C# developers who want to build browser apps in the language and with the tools they already use: business apps, dashboards, editors and viewers, games, simulations.

| | |
| --- | --- |
| Current version | 0.1.0-preview.4 (preview: APIs may change before 1.0) |
| Licence | MIT |
| Packages | 45 on NuGet (`Rustzor.*`), including the SDK, the CLI, templates, a UI kit, browser APIs, frameworks and integrations |
| Runtime size | about 2.7 MB, about 770 KB compressed, cached after the first visit |
| Build modes | Interpreted (default) and AOT (`-p:RustzorAot=true`) |
| AOT benchmark | `tests/AotBench`: about 1,700 ms interpreted, 50 ms AOT; identical output on .NET, interpreted and AOT |
| Debugging | `rustzor dap`; VS Code, Visual Studio 2022/2026, Rider and IntelliJ IDEA (with LSP4IJ). No pause, expressions or exception breakpoints yet |
| Hot reload | `rustzor serve` rebuilds on save and gives components and services their fields back |
| Graphics | 2D scene graph on Canvas; 3D on WebGPU with WebGL 2 as the fallback |
| Samples | 13 apps (CRM, ERP, POS, video calls, design tool, photo editor, GIS, CAD review, AI assistant, multiplayer game, digital twin, ...), each with end-to-end tests |
| Testing | CI on GitHub runs every sample and test page in Chrome on Linux on each push |
| Get started | `dotnet tool install -g Rustzor.Cli --prerelease` then `rustzor new app MyApp` and `rustzor serve` |
| Links | https://github.com/DotNetVibeCoderz/Vibe_Framework/tree/main/Rustzor · https://www.nuget.org/packages?q=Rustzor |
| Built by | Gravicode Studios, led by Kang Fadhil |

## Bahasa Indonesia

**Apa itu.** Platform web untuk C#: komponen Razor dan C# biasa menjadi situs statis, dan browser menjalankan assembly Anda di RustNetRuntime, runtime ECMA-335 yang ditulis dengan Rust dan dikompilasi ke WebAssembly.

**Untuk siapa.** Developer C# yang ingin membuat aplikasi browser dengan bahasa dan tool yang sudah mereka pakai: aplikasi bisnis, dashboard, editor dan viewer, game, simulasi.

| | |
| --- | --- |
| Versi saat ini | 0.1.0-preview.4 (preview: API bisa berubah sebelum 1.0) |
| Lisensi | MIT |
| Paket | 45 di NuGet (`Rustzor.*`), termasuk SDK, CLI, template, UI kit, API browser, framework dan integrasi |
| Ukuran runtime | sekitar 2,7 MB, sekitar 770 KB terkompresi, di-cache setelah kunjungan pertama |
| Mode build | Interpreted (default) dan AOT (`-p:RustzorAot=true`) |
| Benchmark AOT | `tests/AotBench`: sekitar 1.700 ms interpreted, 50 ms AOT; keluaran identik di .NET, interpreted dan AOT |
| Debugging | `rustzor dap`; VS Code, Visual Studio 2022/2026, Rider dan IntelliJ IDEA (dengan LSP4IJ). Belum ada pause, ekspresi dan exception breakpoint |
| Hot reload | `rustzor serve` build ulang saat menyimpan dan mengembalikan field komponen serta service |
| Grafis | Scene graph 2D di Canvas; 3D di WebGPU dengan WebGL 2 sebagai cadangan |
| Sampel | 13 aplikasi (CRM, ERP, POS, panggilan video, aplikasi desain, editor foto, GIS, review CAD, asisten AI, game multiplayer, digital twin, ...), masing-masing dengan uji end-to-end |
| Pengujian | CI di GitHub menjalankan setiap sampel dan halaman uji di Chrome pada Linux di setiap push |
| Mulai | `dotnet tool install -g Rustzor.Cli --prerelease` lalu `rustzor new app AplikasiSaya` dan `rustzor serve` |
| Tautan | https://github.com/DotNetVibeCoderz/Vibe_Framework/tree/main/Rustzor · https://www.nuget.org/packages?q=Rustzor |
| Dibuat oleh | Gravicode Studios dipimpin oleh Kang Fadhil |
