// Serves every built sample in turn and runs its checks: the sample's own script
// where there is one, otherwise pages.mjs over its routes. Exits 1 if any failed.
// usage: node samples.mjs [--config Release] [--out dir] [name ...]
//   needs the solution built; CHROME_PATH as for the other tools.
//   RZ_TIMING=report prints frame times without failing on them (CI).
import { spawn } from "node:child_process";
import { existsSync, mkdirSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const root = join(here, "..", "..");
const args = process.argv.slice(2);
const option = (name, fallback) => {
  const i = args.indexOf(name);
  return i < 0 ? fallback : args.splice(i, 2)[1];
};
const config = option("--config", "Debug");
const out = option("--out", join(root, "artifacts", "e2e"));

const samples = {
  Crm: { pages: ["", "deals", "companies", "companies/1", "contacts", "activities", "reports"] },
  Erp: { pages: ["", "sales", "purchasing", "production", "inventory", "accounting"] },
  Pos: { pages: ["", "orders", "shift", "menu"] },
  Dashboard: { pages: ["", "plants", "demand", "alarms"] },
  Chat: { pages: [""] },
  ApiPlayground: { pages: ["", "websocket", "signalr", "grpc"], server: "ApiPlayground.Server" },
  Meet: { script: "meet.mjs" },
  Rupa: { script: "rupa.mjs" },
  KamarGelap: { script: "kamargelap.mjs" },
  Siaga: { script: "siaga.mjs" },
  Tilik: { script: "tilik.mjs" },
  Loket: { script: "loket.mjs" },
  Galasin: { script: "galasin.mjs" },
  Bening: { script: "bening.mjs" },
};

const wanted = args.length ? args : Object.keys(samples);
for (const name of wanted) if (!samples[name]) throw new Error(`unknown sample ${name}; known: ${Object.keys(samples).join(", ")}`);
mkdirSync(out, { recursive: true });

function run(command, argv, options = {}) {
  return new Promise((resolve) => {
    const child = spawn(command, argv, { ...options, stdio: ["ignore", "pipe", "pipe"] });
    let text = "";
    child.stdout.on("data", (d) => (text += d));
    child.stderr.on("data", (d) => (text += d));
    const limit = setTimeout(() => { text += "\ntimed out after 8 minutes"; child.kill(); }, 8 * 60_000);
    child.on("close", (code) => { clearTimeout(limit); resolve({ code, text }); });
  });
}

async function listening(url) {
  for (let i = 0; i < 100; i++) {
    try { if ((await fetch(url)).ok) return; } catch { /* not up yet */ }
    await new Promise((r) => setTimeout(r, 200));
  }
  throw new Error(`nothing answers at ${url}`);
}

let failed = 0;
let port = 5600;
for (const name of wanted) {
  const s = samples[name];
  const base = `http://localhost:${++port}/`;
  let server;
  const started = Date.now();
  let result;
  try {
    if (s.server) {
      const dir = join(root, "samples", name, "Server");
      // The client of the same configuration: the server looks in Debug by default.
      const client = join(root, "samples", name, "Client", "bin", config, "net10.0", "wwwroot");
      server = spawn("dotnet", [join(dir, "bin", config, "net10.0", s.server + ".dll"), "--urls", base, "--ClientRoot", client], { cwd: dir, stdio: "ignore" });
    } else {
      const site = join(root, "samples", name, "bin", config, "net10.0", "wwwroot");
      if (!existsSync(site)) throw new Error(`${site} is missing: build the solution first (-c ${config})`);
      server = spawn(process.execPath, [join(root, "tools", "dev", "serve.mjs"), site, String(port)], { stdio: "ignore" });
    }
    await listening(base);
    result = await run(process.execPath, s.script ? [join(here, s.script), base] : [join(here, "pages.mjs"), base, join(out, name), ...s.pages]);
  } catch (e) {
    result = { code: 1, text: e.message };
  } finally {
    server?.kill();
  }
  writeFileSync(join(out, name + ".log"), result.text);
  const ok = result.code === 0;
  if (!ok) failed++;
  console.log(`${ok ? "pass" : "FAIL"}  ${name}  (${Math.round((Date.now() - started) / 1000)} s)`);
  if (!ok) console.log(result.text.split("\n").filter((l) => !/^\s*(PASS|pass|ok)\b/.test(l)).slice(0, 40).map((l) => "      " + l).join("\n"));
}
console.log(failed ? `${failed} of ${wanted.length} samples failed` : `all ${wanted.length} samples passed`);
process.exit(failed ? 1 : 0);
