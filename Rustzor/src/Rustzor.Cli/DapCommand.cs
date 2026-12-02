using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;

namespace Rustzor.Cli;

/// <summary>
/// <c>rustzor dap</c>: a Debug Adapter Protocol server over stdin and stdout,
/// which VS Code, Visual Studio and JetBrains IDEs start to debug a Rustzor app.
/// <c>launch</c> builds the app, serves it as <c>rustzor serve</c> does (with
/// rebuilds and state-keeping reloads on save) and opens it in the browser;
/// the runtime in the page then stops at the editor's breakpoints.
/// </summary>
public static class DapCommand
{
    public static async Task<int> RunAsync(Options o)
    {
        _ = o;
        var stdout = Console.OpenStandardOutput();
        // Everything the other commands print goes to the editor's output, not
        // into the protocol.
        Console.SetOut(Console.Error);
        var adapter = new DapAdapter(Console.OpenStandardInput(), stdout);
        await adapter.RunAsync();
        return 0;
    }
}

internal sealed class DapAdapter
{
    private readonly Stream _in;
    private readonly Stream _out;
    private readonly object _writeGate = new();
    private int _seq = 1;
    private DebugSession? _session;
    private WebApplication? _app;
    private Rebuilder? _watcher;
    private readonly TaskCompletionSource _done = new();
    private readonly Dictionary<int, Func<JsonArray>> _variables = new();
    private int _nextReference = 1;

    public DapAdapter(Stream input, Stream output)
    {
        _in = input;
        _out = output;
    }

    public async Task RunAsync()
    {
        var reading = Task.Run(ReadLoopAsync);
        await Task.WhenAny(reading, _done.Task);
        if (_app is not null) await _app.StopAsync();
        _watcher?.Dispose();
    }

    // ── framing ────────────────────────────────────────────────────────────

    private async Task ReadLoopAsync()
    {
        var buffer = new List<byte>();
        var chunk = new byte[8192];
        while (true)
        {
            var headerEnd = IndexOf(buffer, "\r\n\r\n"u8.ToArray());
            if (headerEnd >= 0)
            {
                var header = Encoding.ASCII.GetString(buffer.GetRange(0, headerEnd).ToArray());
                var length = int.Parse(header.Split("\r\n").First(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))[15..].Trim(), CultureInfo.InvariantCulture);
                if (buffer.Count >= headerEnd + 4 + length)
                {
                    var body = Encoding.UTF8.GetString(buffer.GetRange(headerEnd + 4, length).ToArray());
                    buffer.RemoveRange(0, headerEnd + 4 + length);
                    Log("<- " + body);
                    var message = JsonNode.Parse(body)!.AsObject();
                    try
                    {
                        await HandleAsync(message);
                    }
                    catch (Exception e)
                    {
                        Respond(message, false, e is CliException ? e.Message : e.ToString());
                    }
                    continue;
                }
            }
            var n = await _in.ReadAsync(chunk);
            if (n == 0)
            {
                _done.TrySetResult();
                return;
            }
            buffer.AddRange(chunk.AsSpan(0, n).ToArray());
        }
    }

    /// <summary>RUSTZOR_DAP_LOG=&lt;file&gt;: every message both ways, for when an editor and the adapter disagree.</summary>
    private static readonly string? LogFile = Environment.GetEnvironmentVariable("RUSTZOR_DAP_LOG");

    private static void Log(string line)
    {
        if (string.IsNullOrEmpty(LogFile)) return;
        lock (typeof(DapAdapter)) File.AppendAllText(LogFile, DateTime.Now.ToString("HH:mm:ss.fff ") + line + Environment.NewLine);
    }

    private static int IndexOf(List<byte> haystack, byte[] needle)
    {
        for (var i = 0; i + needle.Length <= haystack.Count; i++)
        {
            var match = true;
            for (var j = 0; j < needle.Length && match; j++) match = haystack[i + j] == needle[j];
            if (match) return i;
        }
        return -1;
    }

    private void Send(JsonObject message)
    {
        lock (_writeGate)
        {
            message["seq"] = _seq++;
            var json = message.ToJsonString();
            Log("-> " + json);
            var body = Encoding.UTF8.GetBytes(json);
            var header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
            _out.Write(header);
            _out.Write(body);
            _out.Flush();
        }
    }

    private void Respond(JsonObject request, bool success = true, string? message = null, JsonObject? body = null)
    {
        var response = new JsonObject
        {
            ["type"] = "response",
            ["request_seq"] = request["seq"]!.GetValue<int>(),
            ["command"] = request["command"]!.GetValue<string>(),
            ["success"] = success,
        };
        if (message is not null) response["message"] = message;
        if (body is not null) response["body"] = body;
        Send(response);
    }

    private void Event(string name, JsonObject? body = null)
    {
        var e = new JsonObject { ["type"] = "event", ["event"] = name };
        if (body is not null) e["body"] = body;
        Send(e);
    }

    private void Output(string text, string category = "console") =>
        Event("output", new JsonObject { ["category"] = category, ["output"] = text + "\n" });

    // ── requests ───────────────────────────────────────────────────────────

    private async Task HandleAsync(JsonObject request)
    {
        var args = request["arguments"] as JsonObject ?? new JsonObject();
        switch (request["command"]!.GetValue<string>())
        {
            case "initialize":
                Respond(request, body: new JsonObject
                {
                    ["supportsConfigurationDoneRequest"] = true,
                    ["supportsSingleThreadExecutionRequests"] = false,
                    ["supportTerminateDebuggee"] = true,
                });
                Event("initialized");
                break;
            case "launch":
            case "attach":
                await LaunchAsync(request, args);
                break;
            case "setBreakpoints":
                SetBreakpoints(request, args);
                break;
            case "setExceptionBreakpoints":
            case "configurationDone":
                Respond(request);
                break;
            case "threads":
                Respond(request, body: new JsonObject { ["threads"] = new JsonArray(new JsonObject { ["id"] = 1, ["name"] = "Page" }) });
                break;
            case "stackTrace":
                StackTrace(request);
                break;
            case "scopes":
                Scopes(request, args);
                break;
            case "variables":
                var reference = args["variablesReference"]!.GetValue<int>();
                Respond(request, body: new JsonObject { ["variables"] = _variables.TryGetValue(reference, out var make) ? make() : new JsonArray() });
                break;
            case "continue":
                Go(request, "run", new JsonObject { ["allThreadsContinued"] = true });
                break;
            case "next":
                Go(request, "over");
                break;
            case "stepIn":
                Go(request, "in");
                break;
            case "stepOut":
                Go(request, "out");
                break;
            case "pause":
                Respond(request, false, "Rustzor cannot pause a running page; set a breakpoint where it should stop.");
                break;
            case "evaluate":
                Respond(request, false, "Expressions are not evaluated; the Variables pane shows locals, arguments and fields.");
                break;
            case "disconnect":
            case "terminate":
                _session?.Command("detach");
                Respond(request);
                if (request["command"]!.GetValue<string>() == "terminate") Event("terminated");
                _done.TrySetResult();
                break;
            default:
                Respond(request, false, "not supported: " + request["command"]);
                break;
        }
    }

    private async Task LaunchAsync(JsonObject request, JsonObject args)
    {
        var project = Project.Find(args["project"]?.GetValue<string>() ?? args["cwd"]?.GetValue<string>());
        var port = args["port"]?.GetValue<int>() ?? 5080;
        var entry = args["stopOnEntry"]?.GetValue<bool>() ?? false;
        var (app, url, watcher) = await ServeCommand.StartAsync(project, port, watch: true, dir =>
        {
            _session = new DebugSession(dir, entry);
            _session.Stopped += reason =>
            {
                // The runtime steps by instruction; an editor steps by line.
                if (reason == "step" && _stepping is { } stepping && ++_steps < 100_000)
                {
                    var (line, depth) = Here();
                    if (line is null)
                    {
                        // No source here (the framework): back out to code that has it.
                        _session!.Command("out");
                        return;
                    }
                    if (line == _stepFrom.Line && depth >= _stepFrom.Depth)
                    {
                        _session!.Command(stepping);
                        return;
                    }
                }
                _stepping = null;
                _variables.Clear();
                _nextReference = 1;
                Event("stopped", new JsonObject { ["reason"] = reason == "step" ? "step" : reason, ["threadId"] = 1, ["allThreadsStopped"] = true });
            };
            return _session;
        });
        (_app, _watcher) = (app, watcher);
        Output($"Rustzor: debugging {Path.GetFileName(project)} at {url}");
        Respond(request);
        if (args["openBrowser"]?.GetValue<bool>() ?? true) Proc.OpenBrowser(url);
        Event("process", new JsonObject { ["name"] = url, ["startMethod"] = "launch" });
    }

    private void SetBreakpoints(JsonObject request, JsonObject args)
    {
        var path = args["source"]?["path"]?.GetValue<string>() ?? "";
        var lines = (args["breakpoints"] as JsonArray ?? new JsonArray()).Select(b => b!["line"]!.GetValue<int>()).ToList();
        var placed = _session?.SetBreakpoints(path, lines) ?? lines.Select(_ => (int?)null).ToList();
        var result = new JsonArray();
        for (var i = 0; i < lines.Count; i++)
        {
            var b = new JsonObject { ["verified"] = placed[i] is not null, ["line"] = placed[i] ?? lines[i] };
            if (placed[i] is null) b["message"] = _session is null ? "Starts when the app is launched." : "No code on or after this line.";
            result.Add(b);
        }
        Respond(request, body: new JsonObject { ["breakpoints"] = result });
    }

    private void Go(JsonObject request, string command, JsonObject? body = null)
    {
        Respond(request, body: body);
        if (command is "over" or "in")
        {
            _stepping = command;
            _stepFrom = Here();
            _steps = 0;
        }
        else _stepping = null;
        _session?.Command(command);
    }

    private string? _stepping;
    private (string? Line, int Depth) _stepFrom;
    private int _steps;

    /// <summary>Where the stopped program is: its top frame's file and line, and how deep.</summary>
    private (string? Line, int Depth) Here()
    {
        if (_session?.Stop is not { } stop) return (null, 0);
        var frames = stop.GetProperty("frames");
        var top = frames[0];
        if (!top.TryGetProperty("asm", out var a) || !top.TryGetProperty("token", out var t)) return (null, frames.GetArrayLength());
        var assembly = PageAssemblies(stop)[a.GetInt32()];
        // Just my code: a step does not stop in the framework, even where it has PDBs.
        if (IsFramework(assembly)) return (null, frames.GetArrayLength());
        var at = _session.Map.Locate(assembly, t.GetInt32(), top.GetProperty("il").GetInt32());
        return (at is { } l ? l.Path + ":" + l.Line : null, frames.GetArrayLength());
    }

    // ── a stopped program ──────────────────────────────────────────────────

    private static bool IsFramework(string assembly) =>
        assembly.StartsWith("Rustzor.", StringComparison.Ordinal) || assembly.StartsWith("Microsoft.", StringComparison.Ordinal)
        || assembly.StartsWith("System", StringComparison.Ordinal) || assembly.StartsWith("RustBCL", StringComparison.Ordinal);

    private string[] PageAssemblies(JsonElement stop) => stop.GetProperty("assemblies").EnumerateArray().Select(a => a.GetString() ?? "").ToArray();

    private void StackTrace(JsonObject request)
    {
        var frames = new JsonArray();
        if (_session?.Stop is { } stop)
        {
            var assemblies = PageAssemblies(stop);
            var id = 0;
            foreach (var f in stop.GetProperty("frames").EnumerateArray())
            {
                id++;
                var frame = new JsonObject { ["id"] = id, ["name"] = f.GetProperty("name").GetString(), ["line"] = 0, ["column"] = 0 };
                if (f.TryGetProperty("asm", out var a) && f.TryGetProperty("token", out var t))
                {
                    var assembly = assemblies[a.GetInt32()];
                    var method = _session.Map.Method(assembly, t.GetInt32());
                    if (method.Name != "?") frame["name"] = method.Name;
                    if (_session.Map.Locate(assembly, t.GetInt32(), f.GetProperty("il").GetInt32()) is { } at)
                    {
                        frame["source"] = new JsonObject { ["name"] = Path.GetFileName(at.Path), ["path"] = at.Path };
                        frame["line"] = at.Line;
                        frame["column"] = at.Column;
                    }
                }
                if (frame["source"] is null) frame["presentationHint"] = "subtle";
                frames.Add(frame);
            }
        }
        Respond(request, body: new JsonObject { ["stackFrames"] = frames, ["totalFrames"] = frames.Count });
    }

    private void Scopes(JsonObject request, JsonObject args)
    {
        var scopes = new JsonArray();
        if (_session?.Stop is { } stop)
        {
            var index = args["frameId"]!.GetValue<int>() - 1;
            var f = stop.GetProperty("frames")[index];
            var assemblies = PageAssemblies(stop);
            var reference = Allocate(() => Locals(f, assemblies));
            scopes.Add(new JsonObject { ["name"] = "Locals", ["variablesReference"] = reference, ["presentationHint"] = "locals", ["expensive"] = false });
        }
        Respond(request, body: new JsonObject { ["scopes"] = scopes });
    }

    private int Allocate(Func<JsonArray> make)
    {
        var id = _nextReference++;
        _variables[id] = make;
        return id;
    }

    private JsonArray Locals(JsonElement f, string[] assemblies)
    {
        var list = new JsonArray();
        var args = f.GetProperty("args").EnumerateArray().ToList();
        var locals = f.GetProperty("locals").EnumerateArray().ToList();
        List<(string Name, string Type)> parms = new();
        List<string> localTypes = new();
        Dictionary<int, string> localNames = new();
        if (f.TryGetProperty("asm", out var a) && f.TryGetProperty("token", out var t))
        {
            var assembly = assemblies[a.GetInt32()];
            (_, parms, localTypes) = _session!.Map.Method(assembly, t.GetInt32());
            localNames = _session.Map.Locals(assembly, t.GetInt32(), f.GetProperty("il").GetInt32());
        }
        for (var i = 0; i < args.Count; i++)
        {
            var (name, type) = i < parms.Count ? parms[i] : ("arg" + i, "");
            list.Add(Variable(name, type, args[i], assemblies));
        }
        for (var i = 0; i < locals.Count; i++)
        {
            // Locals the PDB does not name are the compiler's: left out, as Visual Studio does.
            if (!localNames.TryGetValue(i, out var name)) continue;
            list.Add(Variable(name, i < localTypes.Count ? localTypes[i] : "", locals[i], assemblies));
        }
        return list;
    }

    private JsonObject Variable(string name, string type, JsonElement v, string[] assemblies)
    {
        var (text, shownType, children) = Describe(type, v, assemblies);
        var variable = new JsonObject { ["name"] = name, ["value"] = text, ["type"] = shownType, ["variablesReference"] = 0 };
        if (children is not null) variable["variablesReference"] = Allocate(children);
        return variable;
    }

    /// <summary>The text, the type, and how to list the children of one value.</summary>
    private (string Text, string Type, Func<JsonArray>? Children) Describe(string type, JsonElement v, string[] assemblies)
    {
        var kind = v.GetProperty("k").GetString();
        switch (kind)
        {
            case "null":
                return ("null", type, null);
            case "i4":
                var n = v.GetProperty("v").GetInt32();
                return (type switch
                {
                    "bool" => n != 0 ? "true" : "false",
                    "char" => "'" + (char)n + "'",
                    "uint" => ((uint)n).ToString(CultureInfo.InvariantCulture),
                    _ => n.ToString(CultureInfo.InvariantCulture),
                }, type == "" ? "int" : type, null);
            case "i8":
                var text = v.GetProperty("v").GetString() ?? "0";
                return (type == "ulong" && long.TryParse(text, out var l) ? ((ulong)l).ToString(CultureInfo.InvariantCulture) : text, type == "" ? "long" : type, null);
            case "f":
                return (v.GetProperty("v").GetString() ?? "0", type == "" ? "double" : type, null);
            case "str":
                return (JsonSerializer.Serialize(v.GetProperty("v").GetString()), "string", null);
            case "box":
                return Describe("", v.GetProperty("v"), assemblies);
            case "arr":
                var length = v.GetProperty("n").GetInt32();
                var element = type.EndsWith("[]", StringComparison.Ordinal) ? type[..^2] : "";
                var shown = (element == "" ? "array" : element) + "[" + length + "]";
                return (shown, type == "" ? "array" : type, Children(v, (i, _) => ("[" + i + "]", element), assemblies));
            case "obj" or "struct":
                string? typeName = null;
                List<(string Name, string Type)>? fields = null;
                if (v.TryGetProperty("t", out var t) && _session!.Map.Type(t[0].GetInt32(), assemblies, t[1].GetInt32()) is { } info)
                    (typeName, fields) = info;
                var name = typeName ?? (type == "" ? "object" : type);
                // The runtime keeps a base class's fields first. One from another
                // assembly (a component's ComponentBase) is not named here, so its
                // fields are counted off the front and left out.
                var own = fields?.Where(f => !f.Name.StartsWith("(base ", StringComparison.Ordinal)).ToList();
                return ("{" + name + "}", name, v.TryGetProperty("c", out _)
                    ? Children(v, (i, count) => own is null ? ("[" + i + "]", "") : i < count - own.Count ? ("(base)", "") : own[i - (count - own.Count)], assemblies)
                    : null);
            default:
                return ("?", type, null);
        }
    }

    private Func<JsonArray>? Children(JsonElement v, Func<int, int, (string Name, string Type)> naming, string[] assemblies)
    {
        if (!v.TryGetProperty("c", out var c) || c.GetArrayLength() == 0) return null;
        return () =>
        {
            var list = new JsonArray();
            var i = 0;
            var count = c.GetArrayLength();
            foreach (var child in c.EnumerateArray())
            {
                var (name, type) = naming(i++, count);
                if (name == "(base)") continue;
                list.Add(Variable(name, type, child, assemblies));
            }
            return list;
        };
    }
}
