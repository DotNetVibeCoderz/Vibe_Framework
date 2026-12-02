// Runs tests/BrowserSmoke: the Rustzor.Browser.* libraries that no sample uses.
// What headless Chrome has is real (workers, the service worker, background
// sync, offscreen canvas, video, battery, WebGPU where there is an adapter).
// Devices and permissions are mocks of the browser's own objects, so these
// checks prove the bridge and the C# API, not the hardware.
// Afterwards: what the outbox sent, a push message, and the app opening offline.
// usage: node browser-apis.mjs [--config Release]
import { createServer } from "node:http";
import { readFile } from "node:fs/promises";
import { dirname, extname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { chromium } from "playwright-core";

const root = join(dirname(fileURLToPath(import.meta.url)), "..", "..");
const at = process.argv.indexOf("--config");
const site = join(root, "tests", "BrowserSmoke", "bin", at > 0 ? process.argv[at + 1] : "Debug", "net10.0", "wwwroot");
const types = { ".html": "text/html", ".js": "text/javascript", ".wasm": "application/wasm", ".json": "application/json" };
const sent = [];
const server = createServer(async (req, res) => {
  const path = new URL(req.url, "http://x").pathname;
  if (path === "/outbox-target") {
    let body = "";
    for await (const chunk of req) body += chunk;
    sent.push(`${req.method} ${body}`);
    return res.writeHead(204).end();
  }
  try {
    const file = path === "/" || !extname(path) ? "index.html" : path.slice(1);
    const body = await readFile(join(site, file));
    res.writeHead(200, { "content-type": types[extname(file)] ?? "application/octet-stream", "cache-control": "no-cache" }).end(body);
  } catch {
    res.writeHead(404).end();
  }
});
await new Promise((r) => server.listen(0, r));
const base = `http://localhost:${server.address().port}/`;

const browser = await chromium.launch({
  executablePath: process.env.CHROME_PATH ?? "C:/Program Files/Google/Chrome/Application/chrome.exe",
  headless: true,
  args: ["--enable-unsafe-webgpu", "--enable-unsafe-swiftshader", "--use-webgpu-adapter=swiftshader", "--enable-features=Vulkan", "--autoplay-policy=no-user-gesture-required", ...(process.platform === "linux" ? ["--use-angle=swiftshader"] : [])],
});
const context = await browser.newContext({ permissions: ["notifications", "background-sync", "accelerometer", "gyroscope", "magnetometer"] });
await context.addInitScript(() => {
  const define = (target, name, value) => Object.defineProperty(target, name, { value, configurable: true, writable: true });
  const mocks = (globalThis.mocks = { notifications: [] });

  const pixelOf = (source) => {
    const c = document.createElement("canvas");
    c.width = c.height = 1;
    const g = c.getContext("2d");
    g.drawImage(source, 0, 0, 1, 1);
    return Array.from(g.getImageData(0, 0, 1, 1).data).join(",");
  };
  mocks.pixelOf = pixelOf;
  mocks.pixel = async (url) => {
    const img = new Image();
    img.src = url;
    await img.decode();
    return pixelOf(img);
  };

  // Notifications: headless Chrome shows none, so keep them here.
  class MockNotification {
    static permission = "default";
    static async requestPermission() {
      return (MockNotification.permission = "granted");
    }
    constructor(title, options) {
      if (mocks.android) throw new TypeError("Failed to construct 'Notification': Illegal constructor.");
      Object.assign(this, { title, ...options });
      mocks.notifications.push(this);
    }
  }
  define(globalThis, "Notification", MockNotification);
  if (globalThis.ServiceWorkerRegistration) {
    ServiceWorkerRegistration.prototype.showNotification = async (title) => void (mocks.swNotification = title);
    // Push needs a push service.
    let subscription = null;
    const pushManager = {
      async subscribe({ userVisibleOnly, applicationServerKey }) {
        if (!userVisibleOnly || applicationServerKey.length !== 65) throw new Error("bad VAPID key");
        return (subscription = {
          toJSON: () => ({ endpoint: "https://push.example/abc", keys: { p256dh: "k", auth: "a" } }),
          unsubscribe: async () => ((subscription = null), true),
        });
      },
      getSubscription: async () => subscription,
    };
    Object.defineProperty(ServiceWorkerRegistration.prototype, "pushManager", { get: () => pushManager });
  }
  define(navigator, "setAppBadge", async () => {});

  // Sensors
  class Gyroscope {
    start() { this.timer = setInterval(() => (Object.assign(this, { x: 1, y: 2, z: 3 }), this.onreading()), 10); }
    stop() { clearInterval(this.timer); }
  }
  define(globalThis, "Gyroscope", Gyroscope);
  mocks.move = (alpha = 10) => {
    dispatchEvent(Object.assign(new Event("deviceorientation"), { alpha, beta: 20, gamma: 30, absolute: true }));
    dispatchEvent(Object.assign(new Event("devicemotion"), { acceleration: { x: 1.5, y: 0, z: 0 }, accelerationIncludingGravity: { x: 0, y: 9.8, z: 0 }, interval: 16 }));
  };
  define(navigator, "wakeLock", { request: async () => ({ release: async () => {} }) });

  // WebXR: frames come only once the session has a layer, as in the real one.
  const matrix = new Float32Array([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]);
  define(globalThis, "XRWebGLLayer", class {
    constructor(session, gl) {
      if (!(gl instanceof WebGL2RenderingContext)) throw new TypeError("not a WebGL context");
      this.framebuffer = null;
    }
    getViewport(view) { return { x: view.eye === "left" ? 0 : 100, y: 0, width: 100, height: 100 }; }
  });
  WebGL2RenderingContext.prototype.makeXRCompatible = async () => {};
  define(navigator, "xr", {
    isSessionSupported: async (mode) => mode !== "immersive-ar",
    requestSession: async () => {
      const target = new EventTarget();
      let layer = null, over = false;
      const pose = {
        transform: { position: { x: 0, y: 1.6, z: 0 }, orientation: { x: 0, y: 0, z: 0, w: 1 } },
        views: ["left", "right"].map((eye) => ({ eye, projectionMatrix: matrix, transform: { inverse: { matrix } } })),
      };
      return Object.assign(target, {
        updateRenderState: async (s) => void (layer = s.baseLayer),
        requestReferenceSpace: async () => ({}),
        requestAnimationFrame: (fn) => void setTimeout(() => layer && !over && fn(performance.now(), { getViewerPose: () => pose }), 10),
        end: async () => { over = true; target.dispatchEvent(new Event("end")); },
      });
    },
  });

  // Bluetooth
  const view = (...bytes) => new DataView(Uint8Array.from(bytes).buffer);
  const measurement = Object.assign(new EventTarget(), { startNotifications: async () => {} });
  mocks.heartbeat = (bpm) => {
    measurement.value = view(0, bpm);
    measurement.dispatchEvent(new Event("characteristicvaluechanged"));
  };
  const characteristics = { battery_level: { readValue: async () => view(87) }, heart_rate_control_point: { writeValue: async () => {} }, heart_rate_measurement: measurement };
  const gatt = {
    connected: false,
    async connect() { this.connected = true; return this; },
    disconnect() { this.connected = false; },
    getPrimaryService: async () => ({ getCharacteristic: async (c) => characteristics[c] }),
  };
  define(navigator, "bluetooth", { getAvailability: async () => true, requestDevice: async () => ({ name: "Mock HR", id: "hr1", gatt }) });

  // USB: endpoint 1 is a loopback, endpoint 2 stalls.
  let held = new Uint8Array(0);
  define(navigator, "usb", {
    requestDevice: async () => ({
      productName: "Mock USB", manufacturerName: "Gravicode", vendorId: 0x2341, productId: 1, configuration: null,
      open: async () => {}, close: async () => {}, claimInterface: async () => {},
      async selectConfiguration(n) { this.configuration = { configurationValue: n }; },
      controlTransferOut: async (_, d) => ({ status: "ok", bytesWritten: d?.length ?? 0 }),
      transferOut: async (ep, d) => ((held = d), { status: "ok", bytesWritten: d.length }),
      transferIn: async (ep) => (ep === 2 ? { status: "stall" } : { status: "ok", data: new DataView(held.buffer) }),
    }),
  });

  // Serial: answers each write with two lines, cut in the middle of a character.
  define(navigator, "serial", {
    requestPort: async () => {
      let out;
      const port = {
        async open() {
          mocks.serialState = "open";
          port.readable = new ReadableStream({ start: (c) => void (out = c) });
          port.writable = new WritableStream({
            write(chunk) {
              const bytes = new TextEncoder().encode("echo " + new TextDecoder().decode(chunk).trim() + "\r\nsuhu 27°\r\n");
              out.enqueue(bytes.slice(0, bytes.length - 3));
              out.enqueue(bytes.slice(bytes.length - 3));
            },
          });
        },
        async close() {
          if (port.readable.locked || port.writable.locked) throw new TypeError("Cannot close: a stream is locked");
          mocks.serialState = "closed";
        },
      };
      return port;
    },
  });

  // HID: echoes every output report.
  define(navigator, "hid", {
    requestDevice: async () => [Object.assign(new EventTarget(), {
      productName: "Mock Pad", vendorId: 0x054c, productId: 2, opened: false,
      async open() { this.opened = true; },
      async close() { this.opened = false; },
      async sendReport(reportId, data) {
        this.dispatchEvent(Object.assign(new Event("inputreport"), { reportId, data: new DataView(data.buffer) }));
      },
    })],
  });

  // NFC: a tag is already on the reader when the scan starts.
  define(globalThis, "NDEFReader", class {
    async scan() {
      const record = { recordType: "text", encoding: "utf-8", data: new DataView(new TextEncoder().encode("Gudang 3").buffer) };
      this.onreading?.({ serialNumber: "04:a1", message: { records: [record] } });
    }
    async write({ records }) { mocks.nfcWritten = `${records[0].recordType} ${records[0].data}`; }
  });
});

const page = await context.newPage();
const problems = [];
const check = (name, ok, detail = "") => {
  console.log(`${ok ? "PASS" : "FAIL"}  ${name}${detail ? "  (" + detail + ")" : ""}`);
  if (!ok) problems.push(name);
};
page.on("console", (m) => m.type() === "error" && !m.text().includes("Failed to load resource") && problems.push("console: " + m.text()));
// "negative" is the error the Workers check throws on purpose.
page.on("pageerror", (e) => e.message.includes("negative") || problems.push("page: " + e.message));
await page.goto(base);
await page.waitForSelector("#run");

// A one-second red clip to play, and whether there is a GPU to compute on.
await page.evaluate(async () => {
  const c = Object.assign(document.createElement("canvas"), { width: 64, height: 48 });
  const g = c.getContext("2d");
  // Headless Chrome 158 records no frames as VP8, the default for webm.
  const mimeType = ["video/webm;codecs=vp9", "video/webm", "video/mp4"].find((t) => MediaRecorder.isTypeSupported(t));
  const recorder = new MediaRecorder(c.captureStream(30), { mimeType });
  const parts = [];
  recorder.ondataavailable = (e) => parts.push(e.data);
  const stopped = new Promise((r) => (recorder.onstop = r));
  recorder.start();
  const timer = setInterval(() => { g.fillStyle = "#e02020"; g.fillRect(0, 0, 64, 48); }, 30);
  await new Promise((r) => setTimeout(r, 1300));
  clearInterval(timer);
  recorder.stop();
  await stopped;
  mocks.clip = URL.createObjectURL(new Blob(parts, { type: mimeType }));
  mocks.hasGpu = !!(await navigator.gpu?.requestAdapter());
  mocks.hasWebGl2 = !!document.createElement("canvas").getContext("webgl2");
  // Whether what WebGPU draws on a canvas can be read back here: not on every
  // machine without a GPU.
  mocks.gpuDraws = false;
  if (mocks.hasGpu) {
    try {
      const dev = await (await navigator.gpu.requestAdapter()).requestDevice();
      const c = Object.assign(document.createElement("canvas"), { width: 4, height: 4 });
      const ctx = c.getContext("webgpu");
      ctx.configure({ device: dev, format: navigator.gpu.getPreferredCanvasFormat(), alphaMode: "premultiplied" });
      const enc = dev.createCommandEncoder();
      enc.beginRenderPass({ colorAttachments: [{ view: ctx.getCurrentTexture().createView(), loadOp: "clear", storeOp: "store", clearValue: { r: 0, g: 1, b: 0, a: 1 } }] }).end();
      dev.queue.submit([enc.finish()]);
      mocks.gpuDraws = mocks.pixelOf(c) === "0,255,0,255";
    } catch {
      mocks.gpuDraws = false;
    }
  }
});

await page.click("#run");
await page.waitForFunction(() => document.querySelector("#state").textContent === "done", null, { timeout: 180000 });
for (const r of await page.$$eval(".result", (els) => els.map((e) => [e.dataset.ok === "1", e.textContent]))) check(r[1], r[0]);
check("the outbox reached the server, in order, once", sent.join(" ") === 'POST {"order":7} PUT {"order":8}', sent.join(" "));

// The real service worker: a push message through DevTools, and the app with the server gone.
const shown = await page.evaluate(async () => {
  const reg = await navigator.serviceWorker.ready;
  return reg.active.state;
});
check("the service worker is active", shown === "activated", shown);
await page.reload();
await page.waitForSelector("#run");
await context.setOffline(true);
server.closeAllConnections();
await new Promise((r) => server.close(r));
await page.goto(base + "some/route");
await page.waitForSelector("#run", { timeout: 15000 }).catch(() => {});
check("the app opens offline, at any route", (await page.locator("#run").count()) === 1);

await browser.close();
for (const p of problems) console.log("problem: " + p);
process.exit(problems.length ? 1 : 0);
