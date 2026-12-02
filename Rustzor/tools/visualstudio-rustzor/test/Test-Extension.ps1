# Runs the Rustzor extension in Visual Studio, in a hive of its own (so the
# user's settings are not touched): installs the VSIX, opens tests/HotReloadSmoke,
# sets a breakpoint in App.razor through DTE, runs Debug > Debug Rustzor App in
# Browser, clicks the button in Chrome, and checks Visual Studio stops on the
# line with the component's fields, then continues.
#
# usage: powershell -File Test-Extension.ps1 [-Version 2022|18] [-Port 5977]
#   needs: the VSIX built (msbuild ... -p:Configuration=Release), src/Rustzor.Cli
#   built -c Release, tools/e2e installed (npm ci), Chrome.
param([string]$Version = "2022", [int]$Port = 5977, [string]$RootSuffix = "RustzorTest")
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$repo = (Resolve-Path "$here\..\..\..").Path
$vsix = "$here\..\bin\Release\net472\Rustzor.VisualStudio.vsix"
$app = "$repo\tests\HotReloadSmoke"
$razor = "$app\App.razor"
$line = (Select-String -Path $razor -Pattern "private void Buy\(\)").LineNumber
$results = [System.Collections.Generic.List[string]]::new()
$failed = 0
function Check($name, $ok, $detail = "") {
    $script:results.Add(("{0}  {1}{2}" -f ($(if ($ok) { "PASS" } else { "FAIL" })), $name, $(if ($detail) { "  ($detail)" } else { "" })))
    if (-not $ok) { $script:failed++ }
}

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
public static class Rot {
    [DllImport("ole32.dll")] static extern int GetRunningObjectTable(int r, out IRunningObjectTable t);
    [DllImport("ole32.dll")] static extern int CreateBindCtx(int r, out IBindCtx c);
    public static object Find(string name) {
        IRunningObjectTable table; GetRunningObjectTable(0, out table);
        IEnumMoniker e; table.EnumRunning(out e);
        var m = new IMoniker[1];
        while (e.Next(1, m, IntPtr.Zero) == 0) {
            IBindCtx ctx; CreateBindCtx(0, out ctx);
            string display; m[0].GetDisplayName(ctx, null, out display);
            if (display == name) { object o; table.GetObject(m[0], out o); return o; }
        }
        return null;
    }
}
"@

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$range = if ($Version -eq "2022") { "[17.0,18.0)" } else { "[18.0,19.0)" }
# A release before a preview, where there are both.
# Windows PowerShell hands a JSON array on as one object: unroll it.
$all = @((& $vswhere -version $range -prerelease -products * -format json | Out-String | ConvertFrom-Json) | ForEach-Object { $_ })
$vs = @($all | Sort-Object { $_.isPrerelease })[0]
$dteVersion = if ($Version -eq "2022") { "17.0" } else { "18.0" }
Write-Host "Visual Studio $($vs.installationVersion) at $($vs.installationPath), hive $RootSuffix"

# A fresh hive each time: only this test's own, never the user's.
Get-ChildItem "$env:LOCALAPPDATA\Microsoft\VisualStudio" -Directory | Where-Object { $_.Name -like "*$RootSuffix" } | Remove-Item -Recurse -Force
$installer = "$($vs.installationPath)\Common7\IDE\VSIXInstaller.exe"
$p = Start-Process $installer -ArgumentList "/quiet", "/rootSuffix:$RootSuffix", "/instanceIds:$($vs.instanceId)", "`"$((Resolve-Path $vsix).Path)`"" -Wait -PassThru
Check "the VSIX installs" ($p.ExitCode -eq 0) "exit $($p.ExitCode)"
# A hive made just now merges an extension's menus only when its configuration is updated.
$null = Start-Process "$($vs.installationPath)\Common7\IDE\devenv.com" -ArgumentList "/rootsuffix", $RootSuffix, "/updateconfiguration" -Wait -NoNewWindow -PassThru

# The CLI from source: the extension reads RUSTZOR_PATH, and devenv inherits it.
$env:RUSTZOR_PATH = "$repo\src\Rustzor.Cli\bin\Release\net10.0\Rustzor.Cli.dll"
$devenv = Start-Process "$($vs.installationPath)\Common7\IDE\devenv.exe" -ArgumentList "/rootsuffix", $RootSuffix, "`"$app\HotReloadSmoke.csproj`"" -PassThru
$dte = $null
for ($i = 0; $i -lt 240 -and -not $dte; $i++) {
    Start-Sleep -Milliseconds 500
    $dte = [Rot]::Find("!VisualStudio.DTE.$($dteVersion):$($devenv.Id)")
}
Check "Visual Studio starts and offers DTE" ($null -ne $dte)
$page = $null
try {
    for ($i = 0; $i -lt 240; $i++) {
        try { if ($dte.Solution.IsOpen -and $dte.Solution.Projects.Count -gt 0) { break } } catch { }
        Start-Sleep -Milliseconds 500
    }
    Start-Sleep -Seconds 5
    $commands = @($dte.Commands | Where-Object { $_.Name -eq "Rustzor.DebugInBrowser" })
    Check "the command is registered" ($commands.Count -eq 1)
    $null = $dte.Debugger.Breakpoints.Add("", $razor, $line)
    Check "a breakpoint is set in App.razor" ($dte.Debugger.Breakpoints.Count -ge 1) "line $line"

    $dte.ExecuteCommand("Rustzor.DebugInBrowser", "/port:$Port /noBrowser /project:`"$app\HotReloadSmoke.csproj`"")
    $resultFile = Join-Path $env:TEMP "rustzor-vs-page.json"
    Remove-Item $resultFile -ErrorAction SilentlyContinue
    $page = Start-Process "node" -ArgumentList "`"$here\page.mjs`"", $Port, "`"$resultFile`"" -PassThru -NoNewWindow

    # dbgBreakMode = 2
    $mode = 0
    for ($i = 0; $i -lt 360 -and $mode -ne 2; $i++) {
        Start-Sleep -Milliseconds 500
        try { $mode = $dte.Debugger.CurrentMode } catch { }
    }
    Check "Visual Studio stops when the page reaches the breakpoint" ($mode -eq 2) "mode $mode"
    if ($mode -eq 2) {
        $frame = $dte.Debugger.CurrentStackFrame
        Check "the frame is App.Buy" ($frame.FunctionName -like "*App.Buy*") $frame.FunctionName
        $doc = $dte.ActiveDocument
        Check "the editor is on App.razor" ($doc -and $doc.Name -eq "App.razor") $(if ($doc) { $doc.Name } else { "no document" })
        $self = @($frame.Locals | Where-Object { $_.Name -eq "this" })[0]
        $fields = @{}
        if ($self) { foreach ($m in $self.DataMembers) { $fields[$m.Name] = $m.Value } }
        Check "this is the component, with its fields" ($self -and $self.Value -eq "{App}" -and $fields["_count"] -eq "3") ("this=" + $(if ($self) { $self.Value } else { "missing" }) + " _count=" + $fields["_count"])
        $dte.Debugger.Go($false)
    }
    $page.WaitForExit(120000) | Out-Null
    $r = Get-Content $resultFile -Raw | ConvertFrom-Json
    Check "continue lets the click finish" ($r.basket -eq "item0") $(if ($r.error) { $r.error } else { $r.basket })
} finally {
    try { $dte.Debugger.Stop($false) } catch { }
    try { $dte.Quit() } catch { }
    if ($page -and -not $page.HasExited) { $page.Kill() }
    Start-Sleep -Seconds 3
    if (-not $devenv.HasExited) { $devenv.Kill() }
    Get-CimInstance Win32_Process -Filter "Name = 'dotnet.exe'" | Where-Object { $_.CommandLine -like "*Rustzor.Cli.dll*dap*" } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
}
$results | ForEach-Object { Write-Host $_ }
exit $failed
