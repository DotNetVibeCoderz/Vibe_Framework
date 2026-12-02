# Rustzor for Visual Studio

Debug [Rustzor](https://github.com/DotNetVibeCoderz/Vibe_Framework/tree/main/Rustzor) apps (C# Razor in the browser on RustNetRuntime) from Visual Studio 2022 and 2026.

**Debug › Debug Rustzor App in Browser** builds and serves the app with `rustzor dap`, opens it in the browser, and stops the page at your breakpoints in `.razor` and `.cs` files: the call stack, locals, arguments and component fields, stepping over, into and out, and continue.

## Getting started

1. Install the CLI: `dotnet tool install -g Rustzor.Cli --prerelease`
2. Open a Rustzor app's project or folder.
3. Set a breakpoint and choose **Debug › Debug Rustzor App in Browser**.

In the Command Window the command takes options: `Rustzor.DebugInBrowser /port:5081 /project:"C:\app\App.csproj" /noBrowser`.

Limits: no pause, no expression evaluation, no exception breakpoints. See the [debugging guide](https://github.com/DotNetVibeCoderz/Vibe_Framework/blob/main/Rustzor/docs/en/debugging.md).

Built by Gravicode Studios, led by Kang Fadhil. · Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.
