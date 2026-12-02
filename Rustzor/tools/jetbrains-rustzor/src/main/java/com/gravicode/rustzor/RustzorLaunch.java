package com.gravicode.rustzor;

import com.google.gson.JsonObject;
import com.google.gson.JsonParser;

import java.io.File;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
import java.util.Map;

/** What starts the debug adapter, and what it is told to launch. No IDE needed: tested on its own. */
public final class RustzorLaunch {
    private RustzorLaunch() {
    }

    /** The launch configuration a new run configuration starts with. */
    public static final String DEFAULT_LAUNCH = """
            {
              "type": "rustzor",
              "request": "launch",
              "name": "Rustzor: debug in the browser",
              "project": "${workspaceFolder}",
              "port": 5080,
              "openBrowser": true
            }""";

    /**
     * The rustzor CLI's command line, ending in {@code dap}: RUSTZOR_PATH (an
     * executable, or the CLI's .dll run with dotnet), the global .NET tool, or
     * rustzor on PATH.
     */
    public static List<String> command(Map<String, String> env, String home) {
        var list = new ArrayList<String>();
        var custom = env.get("RUSTZOR_PATH");
        if (custom != null && !custom.isBlank()) {
            if (custom.toLowerCase(Locale.ROOT).endsWith(".dll")) {
                list.add("dotnet");
            }
            list.add(custom);
        } else {
            var exe = isWindows() ? "rustzor.exe" : "rustzor";
            var tool = Path.of(home, ".dotnet", "tools", exe);
            list.add(Files.isRegularFile(tool) ? tool.toString() : onPath(env.getOrDefault("PATH", env.getOrDefault("Path", "")), exe));
        }
        list.add("dap");
        return list;
    }

    private static String onPath(String path, String exe) {
        for (var dir : path.split(File.pathSeparator)) {
            var candidate = Path.of(dir.trim(), exe);
            if (!dir.isBlank() && Files.isRegularFile(candidate)) {
                return candidate.toString();
            }
        }
        return exe;
    }

    private static boolean isWindows() {
        return System.getProperty("os.name", "").toLowerCase(Locale.ROOT).contains("win");
    }

    /**
     * The launch request's arguments: the run configuration's JSON over the
     * defaults, with {@code ${workspaceFolder}} as the project's folder.
     */
    public static JsonObject parameters(String json, String projectFolder) {
        var params = JsonParser.parseString(DEFAULT_LAUNCH).getAsJsonObject();
        if (json != null && !json.isBlank()) {
            var given = JsonParser.parseString(json);
            if (given.isJsonObject()) {
                for (var e : given.getAsJsonObject().entrySet()) {
                    params.add(e.getKey(), e.getValue());
                }
            }
        }
        if (projectFolder != null) {
            var text = params.toString().replace("${workspaceFolder}", projectFolder.replace("\\", "\\\\"));
            params = JsonParser.parseString(text).getAsJsonObject();
        }
        return params;
    }

    /** The files a breakpoint can be set in. */
    public static boolean isDebuggable(String name) {
        var lower = name.toLowerCase(Locale.ROOT);
        return lower.endsWith(".razor") || lower.endsWith(".cs");
    }
}
