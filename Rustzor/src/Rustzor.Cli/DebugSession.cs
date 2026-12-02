using System.Text.Json;

namespace Rustzor.Cli;

/// <summary>
/// The development server's half of C# debugging: the breakpoints an editor
/// set, turned into what the runtime understands, and the stop the page is
/// waiting at. The page asks <c>/_rustzor-dev/debug/session</c> when it loads,
/// and posts to <c>/_rustzor-dev/debug/stopped</c> when the runtime stops; that
/// request is held until the editor says what to do next.
/// </summary>
public sealed class DebugSession
{
    private readonly object _gate = new();
    private readonly Dictionary<string, List<int>> _requested = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _binDir;
    private SourceMap _map;
    private TaskCompletionSource<string>? _command;
    private bool _breakpointsChanged;

    public DebugSession(string binDir, bool stopOnEntry)
    {
        _binDir = binDir;
        _map = new SourceMap(binDir);
        StopOnEntry = stopOnEntry;
    }

    public bool StopOnEntry { get; }
    public SourceMap Map => _map;

    /// <summary>The program's stop, while it is stopped: the page's JSON.</summary>
    public JsonElement? Stop { get; private set; }

    /// <summary>Raised once per stop, with the reason.</summary>
    public event Action<string>? Stopped;

    /// <summary>Raised when the page has loaded and attached, after a reload too.</summary>
    public event Action? Attached;

    /// <summary>Set by the server: tells open pages about new breakpoints.</summary>
    public Broadcaster? Pages { get; set; }

    /// <summary>After a rebuild: new PDBs, so the breakpoints are placed again.</summary>
    public void Reload()
    {
        lock (_gate)
        {
            _map.Dispose();
            _map = new SourceMap(_binDir);
        }
    }

    /// <summary>
    /// Replaces a file's breakpoints. Returns, per requested line, the line the
    /// program will stop at, or null where it cannot stop.
    /// </summary>
    public List<int?> SetBreakpoints(string path, IReadOnlyList<int> lines)
    {
        List<int?> placed;
        lock (_gate)
        {
            _requested[path] = lines.ToList();
            placed = lines.Select(l => _map.Resolve(path, l)?.Line).ToList();
            _breakpointsChanged = true;
        }
        Pages?.Send("debug-breakpoints", JsonSerializer.Serialize(new { text = BreakpointText() }));
        return placed;
    }

    /// <summary>`assembly token offset` per line, as the runtime reads them.</summary>
    public string BreakpointText()
    {
        lock (_gate)
        {
            var lines = new List<string>();
            foreach (var (path, wanted) in _requested)
                foreach (var line in wanted)
                    if (_map.Resolve(path, line) is { } at)
                        lines.Add($"{at.Assembly} 0x{at.Token:X8} {at.Offset}");
            return string.Join("\n", lines.Distinct());
        }
    }

    /// <summary>What the page reads when it loads.</summary>
    public string SessionJson()
    {
        Attached?.Invoke();
        return JsonSerializer.Serialize(new { attached = true, entry = StopOnEntry, breakpoints = BreakpointText() });
    }

    /// <summary>
    /// The page has stopped: wait for the editor's command, for a while. "wait"
    /// sends the page back to ask again, so no request is open for minutes.
    /// </summary>
    public async Task<string> PageStoppedAsync(string json, CancellationToken cancel)
    {
        TaskCompletionSource<string> command;
        var first = false;
        lock (_gate)
        {
            if (_command is null || _command.Task.IsCompleted)
            {
                _command = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                Stop = JsonDocument.Parse(json).RootElement.Clone();
                first = true;
            }
            command = _command;
        }
        if (first) Stopped?.Invoke(Stop!.Value.GetProperty("reason").GetString() ?? "breakpoint");
        var done = await Task.WhenAny(command.Task, Task.Delay(20000, cancel));
        if (done != command.Task) return "wait";
        lock (_gate) Stop = null;
        return command.Task.Result;
    }

    /// <summary><c>run</c>, <c>in</c>, <c>over</c>, <c>out</c> or <c>detach</c>, for the stopped page.</summary>
    public void Command(string command)
    {
        string answer;
        lock (_gate)
        {
            answer = command;
            if (_breakpointsChanged)
            {
                answer += "\nbps\n" + BreakpointText();
                _breakpointsChanged = false;
            }
        }
        _command?.TrySetResult(answer);
    }

    public bool IsStopped
    {
        get
        {
            lock (_gate) return _command is { Task.IsCompleted: false };
        }
    }
}
