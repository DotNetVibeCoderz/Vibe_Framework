# Debugging C# in the browser

Breakpoints in `.razor` and `.cs` files stop the app in the page; the editor shows the stack, the locals and arguments, and the fields of components and of your own objects; you step over, into and out of lines, and continue.

```
editor ──DAP (stdin/stdout)──> rustzor dap ──HTTP──> the page (rustzor.wasm)
```

`rustzor dap` is a [Debug Adapter Protocol](https://microsoft.github.io/debug-adapter-protocol/) server. Its `launch` builds the app in Debug, serves it as `rustzor serve` does (rebuilding on save, and keeping state across the reload), and opens it in the browser. When the page loads, it attaches the runtime's debugger with the breakpoints you set. Lines are turned into IL offsets, and IL offsets back into lines, from the portable PDBs the .NET SDK writes beside your assemblies; Razor files work because the generated code carries `#line` directives back to the `.razor` file.

When the runtime reaches a breakpoint, the page waits: the runtime asks the development server what to do next with a synchronous request, which the server holds until you continue or step. The page does not respond while it is stopped, as an app stopped in a native debugger does not.

## VS Code

The [Rustzor extension](tooling.md#visual-studio-code) contributes the `rustzor` debugger. Press F5 in a Rustzor app, or add to `.vscode/launch.json`:

```json
{
  "type": "rustzor",
  "request": "launch",
  "name": "Rustzor: debug in the browser",
  "project": "${workspaceFolder}"
}
```

| Option | Default | |
| --- | --- | --- |
| `project` | the open file's project | the app's `.csproj` or its folder |
| `port` | `5080` (`rustzor.port`) | the development server's port |
| `openBrowser` | `true` | open the app in the default browser |
| `stopOnEntry` | `false` | stop at the first line of `Main` |

The extension starts `rustzor` from `PATH`, or from the `rustzor.cliPath` setting.

## JetBrains Rider and IntelliJ IDEA

The **Rustzor** plugin (`tools/jetbrains-rustzor`) adds a Rustzor server to the free **LSP4IJ** plugin's Debug Adapter Protocol support, for Rider 2024.2 and later and the other JetBrains IDEs:

1. Install the CLI: `dotnet tool install -g Rustzor.Cli --prerelease`.
2. Install **LSP4IJ** and the **Rustzor** plugin (Settings › Plugins; or *Install Plugin from Disk* with `rustzor-jetbrains-<version>.zip`).
3. Run › Edit Configurations › **+** › **Debug Adapter Protocol**; as the server choose **Rustzor (C# in the browser)**. The launch configuration starts as `{"type":"rustzor","request":"launch","project":"${workspaceFolder}","port":5080,"openBrowser":true}`.
4. Set breakpoints in `.razor` and `.cs` files and debug the configuration.

The plugin starts `rustzor dap` over stdin and stdout (the global tool, `rustzor` on `PATH`, or `RUSTZOR_PATH`), tells LSP4IJ it is ready at once (no port or log line to wait for), and passes the launch configuration with `${workspaceFolder}` filled in.

Build it with `gradle buildPlugin` in `tools/jetbrains-rustzor` (Gradle 9, JDK 21); `gradle test` checks the command line and the launch parameters, and `gradle verifyPlugin` runs JetBrains' plugin verifier: compatible with Rider 2026.3 and IntelliJ IDEA 2025.3 (it notes that LSP4IJ marks its DAP API experimental). In IntelliJ's headless test environment LSP4IJ starts `rustzor dap` from the plugin and completes the `initialize` handshake; a whole session there does not run, because LSP4IJ connects under a modal progress on the thread the test itself holds. A session to a breakpoint has not been run in Rider or IntelliJ IDEA here.

## Visual Studio

The **Rustzor** extension for Visual Studio 2022 and 2026 (`tools/visualstudio-rustzor`) adds **Debug › Debug Rustzor App in Browser**:

1. Install the CLI: `dotnet tool install -g Rustzor.Cli --prerelease`.
2. Install the extension: Extensions › Manage Extensions, search for **Rustzor** ([`GravicodeStudios.rustzor-visualstudio`](https://marketplace.visualstudio.com/items?itemName=GravicodeStudios.rustzor-visualstudio)), or double-click `Rustzor.VisualStudio.vsix`.
3. Open the app's project or folder, set breakpoints in `.razor` and `.cs` files, and choose **Debug › Debug Rustzor App in Browser**.

The command writes a launch.json for the startup project (or the active document's, or the open folder) and starts `rustzor dap` through Visual Studio's Debug Adapter Host (`DebugAdapterHost.Launch`). In the Command Window it takes options: `Rustzor.DebugInBrowser /port:5081 /project:"C:\app\App.csproj" /noBrowser`. It finds `rustzor` as the global tool, on `PATH`, or at `RUSTZOR_PATH` (an `.exe`, or the CLI's `.dll`).

Without the extension, the Debug Adapter Host runs it from a launch.json too: copy [`tools/editors/visualstudio/launch.json`](../../tools/editors/visualstudio/launch.json), set `$adapter` and `project`, and run `DebugAdapterHost.Launch /LaunchJson:"C:\path\to\launch.json"` in the Command Window.

Build the extension with Visual Studio's MSBuild: `msbuild tools/visualstudio-rustzor -restore -p:Configuration=Release`. `tools/visualstudio-rustzor/test/Test-Extension.ps1 [-Version 2022|18]` checks it in Visual Studio itself, in a hive of its own: it installs the VSIX, opens `tests/HotReloadSmoke`, sets a breakpoint in App.razor through DTE, runs the command, clicks the button in Chrome, and checks that Visual Studio stops on the line in `App.Buy` with the component's fields (`_count` = 3), then continues and the click finishes. It passes on Visual Studio 2022 17.14 and 2026 18.10.

## What you see

- **Stack**: your methods with their files and lines; framework frames are listed without a source.
- **Locals**: arguments (with `this`), and locals the PDB names; compiler temporaries are left out.
- **Values**: numbers, `bool`, `char`, strings, `null`; arrays and objects expand to three levels and 100 children. Fields of your own types are named, base classes from your assemblies first; a component's `ComponentBase` fields are left out. Objects of library types (`List<T>`, `Dictionary`) show their internal fields by position.
- **Stepping** is by line, and over your code only (*Just My Code*): a step that leaves your code continues until it is back in it.

## Limits

| | |
| --- | --- |
| No pause | a running page cannot be interrupted; set a breakpoint where it should stop |
| No expressions | the watch window and the debug console do not evaluate; the Variables pane has the values |
| No exception breakpoints | an unhandled exception is printed in the console with its managed stack, as without a debugger |
| Interpreted only | methods compiled by the [AOT mode](aot.md) do not stop; debug a Debug build, which has no AOT |
| One page | the page that loaded last after `launch` is the one debugged |
| Breakpoints set while running | reach the page within a moment through the server's event stream |

`node tools/e2e/debug.mjs` drives `rustzor dap` as an editor would, against `tests/HotReloadSmoke` in Chrome: breakpoints placed and moved to code, a stop on a click, the stack, a component's fields, a step to the next line with a local's value, an object of the app's with named fields, breakpoints changed while the page runs, and continue. The VS Code extension's contribution is checked inside VS Code by `tools/vscode-rustzor/test/suite.js`, and the Visual Studio extension by `Test-Extension.ps1` above. `RUSTZOR_DAP_LOG=<file>` makes `rustzor dap` write every message both ways to a file, for when an editor and the adapter disagree.
