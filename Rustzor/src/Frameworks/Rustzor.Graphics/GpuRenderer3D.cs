using Microsoft.AspNetCore.Components;
using Rustzor.Browser.WebGL;
using Rustzor.Interop;

namespace Rustzor.Graphics;

/// <summary>Draws a <see cref="Scene3D"/>: on WebGPU or on WebGL 2.</summary>
public interface IRenderer3D : IDisposable
{
    /// <summary><c>webgpu</c> or <c>webgl2</c>.</summary>
    string Backend { get; }

    /// <summary>The canvas's size in device pixels, after the last frame.</summary>
    int Width { get; }

    int Height { get; }

    void Render(Scene3D scene);

    /// <summary>Forgets a mesh's GPU buffers (after editing its arrays).</summary>
    void Invalidate(Mesh mesh);
}

/// <summary>Picks the renderer a browser can run.</summary>
public static class Renderers
{
    /// <summary>
    /// A WebGPU renderer where the browser has an adapter, otherwise WebGL 2.
    /// Pass <paramref name="preferWebGpu"/> false to always use WebGL 2.
    /// </summary>
    public static async Task<IRenderer3D> CreateAsync(ElementReference canvas, bool preferWebGpu = true)
    {
        if (preferWebGpu && await GpuRenderer3D.CreateAsync(canvas) is { } gpu) return gpu;
        return new Renderer3D(GlContext.FromElement(canvas));
    }
}

/// <summary>
/// The WebGPU renderer of <see cref="Scene3D"/>: the same lighting, selection
/// highlight, transparency and grid as <see cref="Renderer3D"/>, with 4× MSAA
/// and 32-bit indices. A frame is one call to JavaScript.
/// </summary>
public sealed class GpuRenderer3D : IRenderer3D
{
    private readonly int _handle;
    private readonly Dictionary<Mesh, int> _meshes = new();

    private GpuRenderer3D(int handle) => _handle = handle;

    public string Backend => "webgpu";
    public int Width { get; private set; }
    public int Height { get; private set; }

    /// <summary>The renderer, or null where the browser has no WebGPU adapter (the canvas is then left alone).</summary>
    public static async Task<GpuRenderer3D?> CreateAsync(ElementReference canvas)
    {
        var handle = (await Js.CallAsync("g3.create", Js.Args("el", canvas.Id))).AsInt();
        return handle == 0 ? null : new GpuRenderer3D(handle);
    }

    public void Invalidate(Mesh mesh)
    {
        if (!_meshes.Remove(mesh, out var id)) return;
        Js.Send("g3.drop", Js.Args("h", _handle, "id", id));
    }

    public void Render(Scene3D scene)
    {
        var size = Js.Call("g3.fit", Js.Args("h", _handle));
        Width = size["w"].AsInt();
        Height = size["hh"].AsInt();
        var bg = Color.Parse(scene.Background).ToUnit();
        var eye = scene.Camera.Eye;
        var light = scene.Light.Normalized();
        var w = new JsonWriter();
        w.BeginObject().Prop("h", _handle);
        Floats(w.Name("view"), scene.Camera.View);
        Floats(w.Name("proj"), scene.Camera.Projection(Width / Math.Max(Height, 1.0)));
        w.Name("light").BeginArray().Number(light.X).Number(light.Y).Number(light.Z).Number(0).EndArray();
        w.Name("eye").BeginArray().Number(eye.X).Number(eye.Y).Number(eye.Z).Number(1).EndArray();
        w.Name("bg").BeginArray().Number(bg.R).Number(bg.G).Number(bg.B).EndArray();
        w.Prop("grid", scene.ShowGrid ? scene.GridSize : 0);
        w.Name("d").BeginArray();
        foreach (var m in scene.Models)
        {
            if (!m.Visible) continue;
            var c = Color.Parse(m.Color).ToUnit();
            w.Number(Mesh(m.Mesh));
            foreach (var f in m.Matrix) w.Number((double)f);
            w.Number(c.R).Number(c.G).Number(c.B).Number(m.Opacity).Number(m.Selected ? 1 : 0);
        }
        w.EndArray().EndObject();
        Js.InvokeVoid("g3.frame", w.ToString());
    }

    private int Mesh(Mesh mesh)
    {
        if (_meshes.TryGetValue(mesh, out var id)) return id;
        id = Js.Call("g3.mesh", Js.Args("h", _handle, "pos", mesh.Positions, "nor", mesh.Normals, "idx", mesh.Indices)).AsInt();
        _meshes[mesh] = id;
        return id;
    }

    private static void Floats(JsonWriter w, float[] values)
    {
        w.BeginArray();
        foreach (var f in values) w.Number((double)f);
        w.EndArray();
    }

    public void Dispose()
    {
        Js.Send("g3.release", Js.Args("h", _handle));
        Js.Send("js.release", Js.Args("h", _handle));
        _meshes.Clear();
    }
}
