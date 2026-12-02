// Rustzor.Graphics — the WebGPU renderer of Scene3D. One call per frame: the
// camera, the light and a list of draws; meshes are uploaded once.
export function install({ ops, addHandle, getHandle, elementOf }) {
  const SHADER = /* wgsl */ `
struct Frame { view: mat4x4f, proj: mat4x4f, light: vec4f, eye: vec4f, grid: vec4f };
struct Draw { model: mat4x4f, color: vec4f, selected: vec4f };
@group(0) @binding(0) var<uniform> f: Frame;
@group(1) @binding(0) var<uniform> d: Draw;

struct Lit { @builtin(position) pos: vec4f, @location(0) n: vec3f, @location(1) w: vec3f };

@vertex fn vs(@location(0) p: vec3f, @location(1) n: vec3f) -> Lit {
  let w = d.model * vec4f(p, 1.0);
  var o: Lit;
  o.pos = f.proj * f.view * w;
  o.n = mat3x3f(d.model[0].xyz, d.model[1].xyz, d.model[2].xyz) * n;
  o.w = w.xyz;
  return o;
}

@fragment fn fs(i: Lit) -> @location(0) vec4f {
  let n = normalize(i.n);
  let diffuse = max(dot(n, normalize(f.light.xyz)), 0.0);
  let hemi = 0.5 + 0.5 * n.y;
  let v = normalize(f.eye.xyz - i.w);
  let rim = pow(1.0 - max(dot(n, v), 0.0), 3.0);
  let c = d.color.rgb * (0.32 * hemi + 0.78 * diffuse) + rim * 0.12 + d.selected.x * vec3f(0.98, 0.45, 0.09) * (0.25 + rim * 1.6);
  return vec4f(c * d.color.a, d.color.a);
}

@vertex fn grid_vs(@location(0) p: vec3f) -> @builtin(position) vec4f {
  return f.proj * f.view * vec4f(p, 1.0);
}

@fragment fn grid_fs() -> @location(0) vec4f {
  return vec4f(f.grid.rgb * f.grid.a, f.grid.a);
}
`;
  // A uniform buffer's dynamic offsets step by 256 bytes.
  const DRAW_BYTES = 256;
  const SAMPLES = 4;
  const UNIFORM = 0x40 | 0x8; // UNIFORM | COPY_DST, before GPUBufferUsage exists

  let shared = null;
  const device = async () => {
    if (shared) return shared;
    if (!navigator.gpu) return null;
    const adapter = await navigator.gpu.requestAdapter();
    if (!adapter) return null;
    const dev = await adapter.requestDevice();
    shared = dev;
    dev.lost.then(() => (shared = null));
    return dev;
  };

  const fit = (s) => {
    const c = s.canvas;
    const dpr = devicePixelRatio || 1;
    const w = Math.max(1, Math.round((c.clientWidth || c.width) * dpr));
    const h = Math.max(1, Math.round((c.clientHeight || c.height) * dpr));
    if (c.width !== w || c.height !== h || !s.depth) {
      c.width = w;
      c.height = h;
      s.depth?.destroy();
      s.color?.destroy();
      s.depth = s.dev.createTexture({ size: [w, h], format: "depth24plus", sampleCount: SAMPLES, usage: GPUTextureUsage.RENDER_ATTACHMENT });
      s.color = s.dev.createTexture({ size: [w, h], format: s.format, sampleCount: SAMPLES, usage: GPUTextureUsage.RENDER_ATTACHMENT });
    }
    return { w, hh: h };
  };

  // Resolves to 0 where there is no WebGPU: the canvas is then untouched,
  // and WebGL can still have it.
  ops["g3.create"] = async ({ el }) => {
    const dev = await device();
    if (!dev) return 0;
    const canvas = elementOf(el);
    const ctx = canvas.getContext("webgpu");
    if (!ctx) return 0;
    const format = navigator.gpu.getPreferredCanvasFormat();
    ctx.configure({ device: dev, format, alphaMode: "premultiplied" });
    const module = dev.createShaderModule({ code: SHADER });
    const errors = (await module.getCompilationInfo()).messages.filter((m) => m.type === "error");
    if (errors.length) throw new Error("WGSL: " + errors.map((m) => `${m.lineNum}:${m.linePos} ${m.message}`).join("; "));

    const frameLayout = dev.createBindGroupLayout({ entries: [{ binding: 0, visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, buffer: { type: "uniform" } }] });
    const drawLayout = dev.createBindGroupLayout({
      entries: [{ binding: 0, visibility: GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT, buffer: { type: "uniform", hasDynamicOffset: true } }],
    });
    const layout = dev.createPipelineLayout({ bindGroupLayouts: [frameLayout, drawLayout] });
    const blend = { color: { srcFactor: "one", dstFactor: "one-minus-src-alpha" }, alpha: { srcFactor: "one", dstFactor: "one-minus-src-alpha" } };
    const vertexBuffers = [
      { arrayStride: 12, attributes: [{ shaderLocation: 0, offset: 0, format: "float32x3" }] },
      { arrayStride: 12, attributes: [{ shaderLocation: 1, offset: 0, format: "float32x3" }] },
    ];
    const depthStencil = { format: "depth24plus", depthWriteEnabled: true, depthCompare: "less" };
    const solid = (blended) =>
      dev.createRenderPipeline({
        layout,
        vertex: { module, entryPoint: "vs", buffers: vertexBuffers },
        fragment: { module, entryPoint: "fs", targets: [blended ? { format, blend } : { format }] },
        primitive: { topology: "triangle-list" },
        depthStencil,
        multisample: { count: SAMPLES },
      });
    const grid = dev.createRenderPipeline({
      layout: dev.createPipelineLayout({ bindGroupLayouts: [frameLayout] }),
      vertex: { module, entryPoint: "grid_vs", buffers: [vertexBuffers[0]] },
      fragment: { module, entryPoint: "grid_fs", targets: [{ format, blend }] },
      primitive: { topology: "line-list" },
      depthStencil,
      multisample: { count: SAMPLES },
    });
    const frame = dev.createBuffer({ size: 176, usage: UNIFORM });
    const s = {
      dev, ctx, canvas, format, opaque: solid(false), blended: solid(true), grid, drawLayout,
      frame, frameBind: dev.createBindGroup({ layout: frameLayout, entries: [{ binding: 0, resource: { buffer: frame } }] }),
      draws: null, drawBind: null, capacity: 0,
      meshes: new Map(), next: 1, gridBuffer: null, gridCount: 0, gridSize: -1,
    };
    fit(s);
    return addHandle(s);
  };

  ops["g3.fit"] = ({ h }) => fit(getHandle(h));

  ops["g3.mesh"] = ({ h, pos, nor, idx }) => {
    const s = getHandle(h);
    const upload = (data, usage) => {
      const b = s.dev.createBuffer({ size: Math.max(4, (data.byteLength + 3) & ~3), usage: usage | GPUBufferUsage.COPY_DST, mappedAtCreation: true });
      new data.constructor(b.getMappedRange()).set(data);
      b.unmap();
      return b;
    };
    const id = s.next++;
    s.meshes.set(id, {
      pos: upload(new Float32Array(pos), GPUBufferUsage.VERTEX),
      nor: upload(new Float32Array(nor), GPUBufferUsage.VERTEX),
      idx: upload(new Uint32Array(idx), GPUBufferUsage.INDEX),
      count: idx.length,
    });
    return id;
  };

  ops["g3.drop"] = ({ h, id }) => {
    const s = getHandle(h);
    const m = s?.meshes.get(id);
    if (!m) return;
    m.pos.destroy();
    m.nor.destroy();
    m.idx.destroy();
    s.meshes.delete(id);
  };

  const gridLines = (s, size) => {
    const half = size / 2;
    const v = [];
    for (let i = -half; i <= half + 1e-9; i += 1) v.push(i, 0, -half, i, 0, half, -half, 0, i, half, 0, i);
    s.gridBuffer?.destroy();
    s.gridBuffer = s.dev.createBuffer({ size: v.length * 4, usage: GPUBufferUsage.VERTEX | GPUBufferUsage.COPY_DST });
    s.dev.queue.writeBuffer(s.gridBuffer, 0, new Float32Array(v));
    s.gridCount = v.length / 3;
    s.gridSize = size;
  };

  // d: per draw, [mesh, 16 matrix floats, r, g, b, a, selected].
  ops["g3.frame"] = ({ h, view, proj, light, eye, bg, grid, d }) => {
    const s = getHandle(h);
    if (!s) return;
    const dev = s.dev;
    const PER = 22;
    const n = d.length / PER;
    if (n > s.capacity) {
      s.capacity = Math.max(16, 1 << Math.ceil(Math.log2(n)));
      s.draws?.destroy();
      s.draws = dev.createBuffer({ size: s.capacity * DRAW_BYTES, usage: UNIFORM });
      s.drawBind = dev.createBindGroup({ layout: s.drawLayout, entries: [{ binding: 0, resource: { buffer: s.draws, size: 96 } }] });
    }
    const f = new Float32Array(44);
    f.set(view, 0);
    f.set(proj, 16);
    // The projection is OpenGL's, depth -1 to 1; WebGPU's is 0 to 1.
    for (let c = 0; c < 4; c++) f[16 + c * 4 + 2] = 0.5 * f[16 + c * 4 + 2] + 0.5 * f[16 + c * 4 + 3];
    f.set(light, 32);
    f.set(eye, 36);
    f.set([0.5, 0.5, 0.55, 0.35], 40);
    dev.queue.writeBuffer(s.frame, 0, f);
    if (n > 0) {
      if (!s.drawData || s.drawData.length < (s.capacity * DRAW_BYTES) / 4) s.drawData = new Float32Array((s.capacity * DRAW_BYTES) / 4);
      const all = s.drawData;
      for (let i = 0; i < n; i++) {
        const at = (i * DRAW_BYTES) / 4;
        const o = i * PER;
        for (let k = 0; k < 16; k++) all[at + k] = d[o + 1 + k];
        all[at + 16] = d[o + 17];
        all[at + 17] = d[o + 18];
        all[at + 18] = d[o + 19];
        all[at + 19] = d[o + 20];
        all[at + 20] = d[o + 21];
      }
      dev.queue.writeBuffer(s.draws, 0, all, 0, (n * DRAW_BYTES) / 4);
    }
    if (grid > 0 && grid !== s.gridSize) gridLines(s, grid);

    const enc = dev.createCommandEncoder();
    const pass = enc.beginRenderPass({
      colorAttachments: [{
        view: s.color.createView(),
        resolveTarget: s.ctx.getCurrentTexture().createView(),
        loadOp: "clear",
        storeOp: "discard",
        clearValue: { r: bg[0], g: bg[1], b: bg[2], a: 1 },
      }],
      depthStencilAttachment: { view: s.depth.createView(), depthLoadOp: "clear", depthClearValue: 1, depthStoreOp: "discard" },
    });
    pass.setBindGroup(0, s.frameBind);
    if (grid > 0) {
      pass.setPipeline(s.grid);
      pass.setVertexBuffer(0, s.gridBuffer);
      pass.draw(s.gridCount);
    }
    // Opaque first, then the see-through ones over them, as the WebGL renderer does.
    for (const blended of [false, true]) {
      pass.setPipeline(blended ? s.blended : s.opaque);
      for (let i = 0; i < n; i++) {
        if (d[i * PER + 20] < 1 !== blended) continue;
        const m = s.meshes.get(d[i * PER]);
        if (!m) continue;
        pass.setBindGroup(1, s.drawBind, [i * DRAW_BYTES]);
        pass.setVertexBuffer(0, m.pos);
        pass.setVertexBuffer(1, m.nor);
        pass.setIndexBuffer(m.idx, "uint32");
        pass.drawIndexed(m.count);
      }
    }
    pass.end();
    dev.queue.submit([enc.finish()]);
  };

  ops["g3.release"] = ({ h }) => {
    const s = getHandle(h);
    if (!s) return;
    for (const id of [...s.meshes.keys()]) ops["g3.drop"]({ h, id });
    [s.frame, s.draws, s.gridBuffer, s.depth, s.color].forEach((x) => x?.destroy());
    s.ctx.unconfigure();
  };
}
