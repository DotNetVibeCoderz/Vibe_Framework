using Rustzor.Interop;

namespace Rustzor.Browser.WebXR;

/// <summary>Where the viewer is, each XR frame: position in metres, orientation as a quaternion.</summary>
public readonly record struct XrPose(double X, double Y, double Z, double Qx, double Qy, double Qz, double Qw, double Time);

/// <summary>
/// One eye to draw: set the viewport, then draw the scene with these matrices
/// (column-major, as <c>GlContext.UniformMatrix</c> takes them).
/// </summary>
public sealed record XrView(string Eye, float[] Projection, float[] View, int X, int Y, int Width, int Height);

/// <summary>One frame: the viewer pose and the views to draw.</summary>
public sealed record XrFrame(XrPose Pose, IReadOnlyList<XrView> Views);

/// <summary>
/// Virtual and augmented reality sessions (Chrome and Edge with a headset or
/// an ARCore phone). A session must start from a user gesture.
/// </summary>
public static class Xr
{
    /// <summary>"immersive-vr", "immersive-ar" or "inline".</summary>
    public static async Task<bool> IsSessionSupportedAsync(string mode) =>
        (await Js.CallAsync("xr.supported", Js.Args("mode", mode))).AsBool();

    /// <summary>Starts a session that only reports the viewer pose; nothing is drawn.</summary>
    public static Task<XrSession> StartAsync(string mode, Action<XrPose> onFrame, params string[] optionalFeatures) =>
        StartAsync(mode, 0, v => onFrame(Pose(v)), optionalFeatures);

    /// <summary>
    /// Starts a session drawn with WebGL. <paramref name="glHandle"/> is
    /// <c>GlContext.Handle</c>. During <paramref name="onFrame"/> the headset is
    /// the draw target: clear once, then for each view set its viewport, draw
    /// with its matrices, and flush.
    /// </summary>
    public static Task<XrSession> StartAsync(string mode, int glHandle, Action<XrFrame> onFrame, params string[] optionalFeatures)
    {
        if (glHandle == 0) throw new ArgumentException("A WebGL context handle is needed to draw a session.", nameof(glHandle));
        return StartAsync(mode, glHandle, v => onFrame(Frame(v)), optionalFeatures);
    }

    private static async Task<XrSession> StartAsync(string mode, int glHandle, Action<JsonValue> onFrame, string[] optionalFeatures)
    {
        XrSession? session = null;
        var frame = Callbacks.Register(onFrame);
        var end = Callbacks.Register(_ => session?.RaiseEnded());
        try
        {
            var handle = (await Js.CallAsync("xr.start", Js.Args("mode", mode, "id", frame, "endId", end, "features", optionalFeatures, "gl", glHandle))).AsInt();
            return session = new XrSession(handle, frame, end);
        }
        catch
        {
            Callbacks.Unregister(frame);
            Callbacks.Unregister(end);
            throw;
        }
    }

    private static XrPose Pose(JsonValue v) => new(
        v["x"].AsDouble(), v["y"].AsDouble(), v["z"].AsDouble(),
        v["qx"].AsDouble(), v["qy"].AsDouble(), v["qz"].AsDouble(), v["qw"].AsDouble(), v["t"].AsDouble());

    private static XrFrame Frame(JsonValue v)
    {
        var views = new List<XrView>();
        foreach (var e in v["views"].Items)
        {
            var r = e["viewport"];
            views.Add(new XrView(e["eye"].AsString(), Floats(e["projection"]), Floats(e["view"]), r[0].AsInt(), r[1].AsInt(), r[2].AsInt(), r[3].AsInt()));
        }
        return new XrFrame(Pose(v), views);
    }

    private static float[] Floats(JsonValue v)
    {
        var m = new float[16];
        for (var i = 0; i < m.Length; i++) m[i] = (float)v[i].AsDouble();
        return m;
    }
}

public sealed class XrSession : IDisposable
{
    private readonly int _handle;
    private readonly int _frame;
    private readonly int _end;
    private bool _ended;

    internal XrSession(int handle, int frame, int end)
    {
        _handle = handle;
        _frame = frame;
        _end = end;
    }

    /// <summary>The session is over: <see cref="EndAsync"/>, or the user left from the headset.</summary>
    public event Action? Ended;

    internal void RaiseEnded()
    {
        if (_ended) return;
        _ended = true;
        Callbacks.Unregister(_frame);
        Callbacks.Unregister(_end);
        Ended?.Invoke();
    }

    public Task EndAsync() => Js.CallAsync("xr.end", Js.Args("h", _handle));

    public void Dispose() => _ = EndAsync();
}
