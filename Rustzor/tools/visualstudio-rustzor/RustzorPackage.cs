using System;
using System.ComponentModel.Design;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Task = System.Threading.Tasks.Task;

namespace Rustzor.VisualStudio;

/// <summary>
/// Rustzor for Visual Studio: Debug &gt; Debug Rustzor App in Browser. Built by
/// Gravicode Studios, led by Kang Fadhil.
/// </summary>
/// <remarks>
/// The command writes a launch.json for the app and hands it to Visual Studio's
/// Debug Adapter Host (<c>DebugAdapterHost.Launch</c>), which starts
/// <c>rustzor dap</c>: it builds and serves the app, opens it in the browser,
/// and the runtime in the page stops at Visual Studio's breakpoints.
/// The command takes optional arguments in the Command Window:
/// <c>Rustzor.DebugInBrowser /port:5080 /project:C:\app\App.csproj /noBrowser</c>.
/// </remarks>
[PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
[InstalledProductRegistration("Rustzor", "Debug Rustzor apps in the browser. Built by Gravicode Studios, led by Kang Fadhil.", "0.1.0")]
[ProvideMenuResource("Menus.ctmenu", 1)]
[ProvideAutoLoad(VSConstants.UICONTEXT.SolutionExistsAndFullyLoaded_string, PackageAutoLoadFlags.BackgroundLoad)]
[Guid(PackageGuid)]
public sealed class RustzorPackage : AsyncPackage
{
    public const string PackageGuid = "b6e66759-0ecd-40e9-b0b2-865dd495c0f6";
    public const string EngineGuid = "{9d85a338-4195-485e-9acc-79188953737b}";
    private static readonly Guid CommandSet = new("e138bdcc-6bdb-42f8-a8a4-d712b24b54d3");
    private const int DebugInBrowserId = 0x0100;

    protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
    {
        await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
        if (await GetServiceAsync(typeof(IMenuCommandService)) is OleMenuCommandService commands)
        {
            var command = new OleMenuCommand(DebugInBrowser, new CommandID(CommandSet, DebugInBrowserId)) { ParametersDescription = "$" };
            command.BeforeQueryStatus += (s, _) => ((OleMenuCommand)s).Visible = true;
            commands.AddCommand(command);
        }
    }

    private void DebugInBrowser(object sender, EventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        if (GetService(typeof(DTE)) is not DTE2 dte) return;
        var args = (e as OleMenuCmdEventArgs)?.InValue as string ?? "";
        try
        {
            var project = Option(args, "project") ?? ActiveProject(dte)
                ?? throw new InvalidOperationException("Open a Rustzor app's project or folder first.");
            var port = int.TryParse(Option(args, "port"), out var p) ? p : 5080;
            var (adapter, adapterArgs) = Adapter();
            var launch = Path.Combine(Path.GetTempPath(), "rustzor-visualstudio", "launch.json");
            Directory.CreateDirectory(Path.GetDirectoryName(launch)!);
            File.WriteAllText(launch, LaunchJson(adapter, adapterArgs, project, port, !args.Contains("/noBrowser")), new UTF8Encoding(false));
            dte.ExecuteCommand("DebugAdapterHost.Launch", $"/LaunchJson:\"{launch}\" /EngineGuid:{EngineGuid}");
        }
        catch (Exception ex)
        {
            VsShellUtilities.ShowMessageBox(this, ex.Message, "Rustzor", OLEMSGICON.OLEMSGICON_WARNING, OLEMSGBUTTON.OLEMSGBUTTON_OK, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
        }
    }

    /// <summary><c>/name:value</c>, the value quoted or not.</summary>
    internal static string? Option(string args, string name)
    {
        var at = args.IndexOf("/" + name + ":", StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;
        var rest = args.Substring(at + name.Length + 2);
        if (rest.StartsWith("\"")) return rest.Substring(1, Math.Max(0, rest.IndexOf('"', 1) - 1));
        var end = rest.IndexOf(" /", StringComparison.Ordinal);
        return (end < 0 ? rest : rest.Substring(0, end)).Trim();
    }

    /// <summary>The startup project, else the active document's project, else the open folder.</summary>
    private static string? ActiveProject(DTE2 dte)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        if (dte.Solution?.SolutionBuild?.StartupProjects is object[] { Length: > 0 } startup)
        {
            var name = (string)startup[0];
            foreach (Project p in dte.Solution.Projects)
                if (p.UniqueName == name && !string.IsNullOrEmpty(p.FullName)) return p.FullName;
        }
        if (dte.ActiveDocument?.ProjectItem?.ContainingProject?.FullName is { Length: > 0 } active) return active;
        var folder = dte.Solution?.FullName is { Length: > 0 } sln ? Path.GetDirectoryName(sln) : null;
        return folder is not null && Directory.Exists(folder) ? folder : null;
    }

    /// <summary>
    /// The rustzor CLI: RUSTZOR_PATH (an .exe, or the CLI's .dll), the global
    /// tool, or rustzor on PATH.
    /// </summary>
    internal static (string Adapter, string Args) Adapter()
    {
        var custom = Environment.GetEnvironmentVariable("RUSTZOR_PATH");
        if (!string.IsNullOrEmpty(custom))
            return custom!.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? (Dotnet(), $"\"{custom}\" dap") : (custom!, "dap");
        var tool = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet", "tools", "rustzor.exe");
        if (File.Exists(tool)) return (tool, "dap");
        var onPath = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Select(d => Path.Combine(d.Trim(), "rustzor.exe")).FirstOrDefault(File.Exists);
        return onPath is not null
            ? (onPath, "dap")
            : throw new InvalidOperationException("The rustzor command was not found. Install it with: dotnet tool install -g Rustzor.Cli --prerelease");
    }

    private static string Dotnet()
    {
        var root = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        var candidates = new[]
        {
            root is null ? null : Path.Combine(root, "dotnet.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe"),
        };
        return candidates.FirstOrDefault(c => c is not null && File.Exists(c)) ?? "dotnet.exe";
    }

    internal static string LaunchJson(string adapter, string adapterArgs, string project, int port, bool openBrowser)
    {
        static string S(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        return "{\n" +
            "  \"name\": \"Rustzor: debug in the browser\",\n" +
            "  \"type\": \"rustzor\",\n" +
            "  \"request\": \"launch\",\n" +
            $"  \"$adapter\": {S(adapter)},\n" +
            $"  \"$adapterArgs\": {S(adapterArgs)},\n" +
            $"  \"project\": {S(project)},\n" +
            $"  \"port\": {port},\n" +
            $"  \"openBrowser\": {(openBrowser ? "true" : "false")}\n" +
            "}\n";
    }
}
