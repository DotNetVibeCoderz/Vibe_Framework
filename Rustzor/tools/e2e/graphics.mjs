// Runs the /renderers page of tests/FrameworksSmoke in Chrome: one Scene3D drawn by
// Rustzor.Graphics on WebGPU and on WebGL 2, read back and compared.
// usage: node graphics.mjs [--config Release]
import { createServer } from "node:http";
import { readFile } from "node:fs/promises";
import { dirname, extname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { launch } from "./chrome.mjs";

const root = join(dirname(fileURLToPath(import.meta.url)), "..", "..");
// A machine with no GPU (the CI runner) has either software WebGL or WebGPU in
// Chrome, not both at once, so there is nothing to compare.
if (process.env.RZ_NO_GPU === "1") {
  console.log("SKIPPED  RZ_NO_GPU=1: comparing WebGPU with WebGL 2 needs a GPU");
  process.exit(0);
}
const at = process.argv.indexOf("--config");
const site = join(root, "tests", "FrameworksSmoke", "bin", at > 0 ? process.argv[at + 1] : "Debug", "net10.0", "wwwroot");
const types = { ".html": "text/html", ".js": "text/javascript", ".wasm": "application/wasm", ".json": "application/json" };

const server = createServer(async (req, res) => {
  const path = new URL(req.url, "http://x").pathname;
  const file = extname(path) ? path.slice(1) : "index.html";
  let body;
  try {
    body = await readFile(join(site, file));
  } catch {
    return res.writeHead(404).end();
  }
  res.writeHead(200, { "content-type": types[extname(file)] ?? "application/octet-stream" }).end(body);
});
await new Promise((r) => server.listen(0, r));

const browser = await launch();
const page = await browser.newPage();
const problems = [];
// A missing favicon is not the renderers' business.
page.on("console", (m) => m.type() === "error" && !m.text().includes("Failed to load resource") && problems.push("console: " + m.text()));
page.on("pageerror", (e) => problems.push("page: " + e.message));
let failed = 0;
const check = (name, ok, detail = "") => {
  console.log(`${ok ? "PASS" : "FAIL"}  ${name}${detail ? "  (" + detail + ")" : ""}`);
  if (!ok) failed++;
};

await page.goto(`http://localhost:${server.address().port}/renderers`);
await page.waitForFunction(() => document.querySelector("#r-info")?.textContent.endsWith("done"), null, { timeout: 60000 });
const info = await page.textContent("#r-info");
const can = await page.evaluate(async () => {
  const adapter = await navigator.gpu?.requestAdapter();
  let readable = false;
  if (adapter) try {
    // Whether a WebGPU canvas can be read back here: not on every machine without a GPU.
    const dev = await adapter.requestDevice();
    const c = Object.assign(document.createElement("canvas"), { width: 4, height: 4 });
    const ctx = c.getContext("webgpu");
    ctx.configure({ device: dev, format: navigator.gpu.getPreferredCanvasFormat(), alphaMode: "premultiplied" });
    const enc = dev.createCommandEncoder();
    enc.beginRenderPass({ colorAttachments: [{ view: ctx.getCurrentTexture().createView(), loadOp: "clear", storeOp: "store", clearValue: { r: 0, g: 1, b: 0, a: 1 } }] }).end();
    dev.queue.submit([enc.finish()]);
    const o = new OffscreenCanvas(1, 1).getContext("2d");
    o.drawImage(c, 0, 0, 1, 1);
    readable = o.getImageData(0, 0, 1, 1).data[1] === 255;
  } catch {
    readable = false;
  }
  return { gpu: !!adapter, readable, gl2: !!document.createElement("canvas").getContext("webgl2") };
});
const [, gpu, gl] = info.match(/backends (\w+),(\w+)/) ?? [];
if (!can.gpu && !can.gl2) {
  console.log("SKIPPED  neither WebGPU nor WebGL 2 in this browser: " + info);
} else {
  check("the factory picks WebGPU where there is an adapter, WebGL 2 otherwise", gpu === (can.gpu ? "webgpu" : "webgl2"), info);
  check("WebGL 2 when asked for", gl === "webgl2");
  const diff = Number(info.match(/diff ([\d.]+)/)?.[1] ?? NaN);
  const lit = Number(info.match(/lit (\d+)/)?.[1] ?? 0);
  if (can.gpu && !can.readable) console.log("SKIPPED  the pixel comparison: a WebGPU canvas cannot be read back in this browser");
  else {
    check("the scene is drawn", lit > 300, `${lit} of 2640 points`);
    // Edges differ a little (multisampling); a wrong matrix, light or colour differs a lot.
    check("WebGPU and WebGL 2 draw the same pixels", diff < 6, `mean difference ${diff} of 255`);
  }
}
for (const p of problems) check(p, false);
await browser.close();
server.close();
process.exit(failed ? 1 : 0);
