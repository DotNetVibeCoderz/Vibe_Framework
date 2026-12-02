package com.gravicode.rustzor;

import org.junit.Test;

import java.nio.file.Files;
import java.util.Map;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertTrue;

public class RustzorLaunchTest {
    @Test
    public void theCliDllRunsWithDotnet() {
        var command = RustzorLaunch.command(Map.of("RUSTZOR_PATH", "C:\\cli\\Rustzor.Cli.dll"), "C:\\nobody");
        assertEquals(java.util.List.of("dotnet", "C:\\cli\\Rustzor.Cli.dll", "dap"), command);
    }

    @Test
    public void anExecutableRunsAsIs() {
        assertEquals(java.util.List.of("/opt/rustzor", "dap"), RustzorLaunch.command(Map.of("RUSTZOR_PATH", "/opt/rustzor"), "/home/x"));
    }

    @Test
    public void theGlobalToolIsFoundInTheHomeFolder() throws Exception {
        var home = Files.createTempDirectory("home");
        var exe = System.getProperty("os.name").toLowerCase().contains("win") ? "rustzor.exe" : "rustzor";
        var tool = home.resolve(".dotnet").resolve("tools").resolve(exe);
        Files.createDirectories(tool.getParent());
        Files.writeString(tool, "");
        assertEquals(java.util.List.of(tool.toString(), "dap"), RustzorLaunch.command(Map.of(), home.toString()));
    }

    @Test
    public void withoutTheToolItIsLookedForOnThePath() {
        var command = RustzorLaunch.command(Map.of("PATH", ""), "/nowhere");
        assertTrue(command.get(0).startsWith("rustzor"));
        assertEquals("dap", command.get(1));
    }

    @Test
    public void parametersMergeOverTheDefaults() {
        var p = RustzorLaunch.parameters("{\"port\": 5999, \"openBrowser\": false}", "C:\\work\\app");
        assertEquals("launch", p.get("request").getAsString());
        assertEquals(5999, p.get("port").getAsInt());
        assertFalse(p.get("openBrowser").getAsBoolean());
        assertEquals("C:\\work\\app", p.get("project").getAsString());
    }

    @Test
    public void noParametersAreTheDefaults() {
        var p = RustzorLaunch.parameters("", "/work/app");
        assertEquals("/work/app", p.get("project").getAsString());
        assertEquals(5080, p.get("port").getAsInt());
    }

    @Test
    public void razorAndCSharpFilesTakeBreakpoints() {
        assertTrue(RustzorLaunch.isDebuggable("App.razor"));
        assertTrue(RustzorLaunch.isDebuggable("Program.CS"));
        assertFalse(RustzorLaunch.isDebuggable("site.css"));
    }
}
