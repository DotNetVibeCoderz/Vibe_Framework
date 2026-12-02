# Limitations

Rustzor runs your IL on RustNetRuntime, not on Microsoft's runtime. Most C# runs unchanged; this page lists what does not, so you can plan around it. When you hit something missing, the error says so plainly: `no implementation for System.X::Method(...)`.

## The runtime

RustBCL, the base class library, covers what apps use most: strings and formatting (including the number and date formats of 48 cultures), collections and LINQ, `Task`, `async`/`await` and cancellation, reflection (types, properties, attributes, `Activator`), `decimal`, `DateTime`, `DateTimeOffset`, `TimeSpan`, `Guid`, `Random`, `Math`, regular expressions, `StringBuilder`, `Encoding` (UTF-8 and ASCII), `BitConverter`, `Convert` (including base64), spans, records, `HttpClient`, `System.Text.Json`, data annotations, expression trees and `Immutable*`, `Concurrent*` and `ObservableCollection`. The last group are assemblies that an app gets only when it uses them.

Not available:

- **File system and processes**: `System.IO.File`, `Directory`, `Process`. Use `Rustzor.Browser.FileSystem` and `Rustzor.Browser.Storage`.
- **Sockets**: use `HttpClient`, `WebSocketClient`, `Rustzor.Net.SignalR` and `Rustzor.Net.GrpcWeb`.
- **Parts of `System.Text.Json`**: source generation (`JsonSerializerContext`, `JsonTypeInfo`) and `ReferenceHandler.Preserve`. The rest works by reflection.
- **Threads**: the browser gives the page one thread. `Task.Run` runs on it; use `Rustzor.Browser.Workers` for parallel work in JavaScript.
- **Cultures**: an app starts in the invariant culture, not the browser's; [set the one you want](components.md#cultures). The formats and names of 48 cultures are included, all with the Gregorian calendar; any other name gets its language's or the invariant ones.
- **Regular expressions**: everything except `RegexOptions.RightToLeft`.
- **Sorting by culture**: strings sort ordinally unless you pass a comparer.

The runtime's own list, kept current, is in [Vibe_Runtime/RustNetRuntime/docs/limitations.md](https://github.com/DotNetVibeCoderz/Vibe_Runtime/blob/main/RustNetRuntime/docs/limitations.md).

## The component model

See [differences from Blazor](components.md#differences-from-blazor).

## Tooling

- `rustzor serve` rebuilds and reloads the whole page on every save, and gives components and services their fields back after the reload (see [tooling](tooling.md)). State that is not in fields of plain data (an open WebSocket, a canvas's pixels, a running timer) starts over.
- C# debugging works in the page through `rustzor dap` ([debugging](debugging.md)), without pause, expression evaluation or exception breakpoints; unhandled exceptions are printed in the browser console with their managed stack trace.

## Performance

The interpreter is fast enough for business apps, dashboards and 2D games at 60 frames a second, but tight numeric loops run several times slower than on .NET. For those, the [AOT mode](aot.md) compiles the methods it can take (numbers, arrays, structs, objects, statics) to WebAssembly.

The first load downloads about 2.7 MB for the runtime (about 770 KB when the server compresses it) plus your assemblies; both are cached afterwards.
