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

With the free **LSP4IJ** plugin, which runs any DAP server:

1. Install the CLI: `dotnet tool install -g Rustzor.Cli`.
2. Settings → Build, Execution, Deployment → Debugger → **Debug Adapter Protocol** → **+**. Name it Rustzor; **Command**: `rustzor dap`.
3. **Mappings**: file name patterns `*.razor` and `*.cs`.
4. **Configuration**: the DAP parameters of [`tools/editors/jetbrains-dap/launch.json`](../../tools/editors/jetbrains-dap/launch.json), with `project` set to your app's folder.
5. Run the configuration with Debug.

[`tools/editors/jetbrains-dap`](../../tools/editors/jetbrains-dap) has the same as an LSP4IJ template (`template.json`, `launch.json`).

## Visual Studio

Visual Studio runs DAP servers through its Debug Adapter Host:

1. Install the CLI: `dotnet tool install -g Rustzor.Cli`.
2. Copy [`tools/editors/visualstudio/launch.json`](../../tools/editors/visualstudio/launch.json); set `$adapter` to the full path of `rustzor.exe` (`%USERPROFILE%\.dotnet\tools\rustzor.exe`) and `project` to your app.
3. View → Other Windows → Command Window: `DebugAdapterHost.Launch /LaunchJson:"C:\path\to\launch.json"`.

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

`node tools/e2e/debug.mjs` drives `rustzor dap` as an editor would, against `tests/HotReloadSmoke` in Chrome: breakpoints placed and moved to code, a stop on a click, the stack, a component's fields, a step to the next line with a local's value, an object of the app's with named fields, breakpoints changed while the page runs, and continue. The VS Code extension's contribution is checked inside VS Code by `tools/vscode-rustzor/test/suite.js`. The JetBrains and Visual Studio setups are documented from those tools' manuals and have not been run here.
