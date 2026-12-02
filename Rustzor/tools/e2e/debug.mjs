// C# debugging in the browser: `rustzor dap` is driven over the Debug Adapter
// Protocol as an editor would drive it. It launches tests/HotReloadSmoke, a
// breakpoint is set on a line of App.razor, the page is changed in Chrome and
// the button that runs that line is clicked; the page stops there. The stack,
// the locals and the component's fields are read, a step goes to the next line,
// and continue lets the page finish the click.
// usage: node debug.mjs   (needs src/Rustzor.Build built -c Release)
import { spawn } from "node:child_process";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { launch } from "./chrome.mjs";

const root = join(dirname(fileURLToPath(import.meta.url)), "..", "..");
const app = join(root, "tests", "HotReloadSmoke");
const razor = join(app, "App.razor");
const source = readFileSync(razor, "utf8").split(/\r?\n/);
const buyLine = source.findIndex((l) => l.includes("private void Buy()")) + 1;
const addLine = source.findIndex((l) => l.includes("var n = _lines.Count;")) + 1;
const port = 5900 + Math.floor(Math.random() * 90);

let failed = 0;
const check = (name, ok, detail = "") => {
  console.log(`${ok ? "PASS" : "FAIL"}  ${name}${detail ? "  (" + detail + ")" : ""}`);
  if (!ok) failed++;
};

// ── a DAP client ────────────────────────────────────────────────────────
const dap = spawn("dotnet", ["run", "--project", join(root, "src", "Rustzor.Cli"), "-c", "Release", "--", "dap"], {
  stdio: ["pipe", "pipe", "pipe"],
  detached: process.platform !== "win32",
});
let log = "";
dap.stderr.on("data", (d) => (log += d));
let buffer = Buffer.alloc(0);
let seq = 1;
const waiting = new Map();
const events = [];
const eventWaiters = [];
dap.stdout.on("data", (chunk) => {
  buffer = Buffer.concat([buffer, chunk]);
  for (;;) {
    const end = buffer.indexOf("\r\n\r\n");
    if (end < 0) return;
    const length = Number(/Content-Length: (\d+)/i.exec(buffer.subarray(0, end).toString())[1]);
    if (buffer.length < end + 4 + length) return;
    const message = JSON.parse(buffer.subarray(end + 4, end + 4 + length).toString());
    buffer = buffer.subarray(end + 4 + length);
    if (message.type === "response") waiting.get(message.request_seq)?.(message);
    else if (message.type === "event") {
      // To whoever waits for it, or kept for the next to ask.
      const w = eventWaiters.find((x) => x.name === message.event);
      if (w) {
        eventWaiters.splice(eventWaiters.indexOf(w), 1);
        w.resolve(message);
      } else events.push(message);
    }
  }
});
const request = (command, args = {}) =>
  new Promise((resolve, reject) => {
    const s = seq++;
    waiting.set(s, (m) => (m.success ? resolve(m.body ?? {}) : reject(new Error(`${command}: ${m.message}`))));
    const body = JSON.stringify({ seq: s, type: "request", command, arguments: args });
    dap.stdin.write(`Content-Length: ${Buffer.byteLength(body)}\r\n\r\n${body}`);
  });
const event = (name, ms = 60000) => {
  const seen = events.findIndex((e) => e.event === name);
  if (seen >= 0) return Promise.resolve(events.splice(seen, 1)[0]);
  return new Promise((resolve, reject) => {
    const w = { name, resolve };
    eventWaiters.push(w);
    setTimeout(() => reject(new Error(`no ${name} event in ${ms} ms\n${log}`)), ms);
  });
};

let browser;
try {
  const caps = await request("initialize", { adapterID: "rustzor", linesStartAt1: true, columnsStartAt1: true });
  check("initialize", caps.supportsConfigurationDoneRequest === true);
  await event("initialized");
  await request("launch", { project: app, port, openBrowser: false });
  const set = await request("setBreakpoints", { source: { path: razor }, breakpoints: [{ line: buyLine }, { line: 2 }] });
  check("a breakpoint on a line of code is placed", set.breakpoints[0].verified && set.breakpoints[0].line === buyLine, JSON.stringify(set.breakpoints[0]));
  check("one on markup moves to the next code", set.breakpoints[1].verified && set.breakpoints[1].line >= 2, JSON.stringify(set.breakpoints[1]));
  // Only the one under test.
  await request("setBreakpoints", { source: { path: razor }, breakpoints: [{ line: buyLine }] });
  await request("configurationDone");

  browser = await launch();
  const page = await browser.newPage();
  const info = [];
  page.on("console", (m) => {
    info.push(m.text());
    if (process.env.RZ_VERBOSE) console.log("      console: " + m.text());
  });
  page.on("pageerror", (e) => console.log("      page error: " + e.message));
  await page.goto(`http://localhost:${port}/`);
  await page.waitForSelector("#inc");
  check("the page attaches the debugger", info.some((t) => t.includes("debugger attached (1 breakpoints)")), info.find((t) => t.includes("debugger")) ?? "");
  for (let i = 0; i < 3; i++) await page.click("#inc");
  await page.fill("#name", "Siti");

  // The click runs C#, which stops: the page's thread waits, so do not wait on it.
  page.evaluate(() => setTimeout(() => document.querySelector("#buy").click(), 0)).catch(() => {});
  const stopped = await event("stopped");
  check("the page stops at the breakpoint", stopped.body.reason === "breakpoint", stopped.body.reason);

  const { stackFrames } = await request("stackTrace", { threadId: 1 });
  const top = stackFrames[0];
  check("the top frame is the line in App.razor", top.source?.path?.endsWith("App.razor") && top.line === buyLine, `${top.name} ${top.source?.path} ${top.line}`);
  check("the frame is named after the method", /App\.Buy$/.test(top.name), top.name);
  check("callers are on the stack", stackFrames.length > 1, String(stackFrames.length));

  const { scopes } = await request("scopes", { frameId: top.id });
  const { variables } = await request("variables", { variablesReference: scopes[0].variablesReference });
  const self = variables.find((v) => v.name === "this");
  check("this is the component", self?.value === "{App}" && self.variablesReference > 0, JSON.stringify(self));
  const fields = (await request("variables", { variablesReference: self.variablesReference })).variables;
  const field = (n) => fields.find((v) => v.name === n);
  check("a field has its value", field("_count")?.value === "3", JSON.stringify(field("_count")));
  check("a property's backing field is named after it", field("Name")?.value === '"Siti"', JSON.stringify(field("Name")));
  check("an injected service is an object", field("Basket")?.value === "{Basket}", JSON.stringify(field("Basket")));
  const list = field("_lines");
  check("a list is there", !!list, JSON.stringify(list));

  check("the page is waiting", (await Promise.race([page.evaluate(() => 1).then(() => "ran"), new Promise((r) => setTimeout(() => r("blocked"), 500))])) === "blocked");

  await request("continue", { threadId: 1 });
  await page.waitForFunction(() => document.querySelector("#basket")?.textContent === "item0", null, { timeout: 10000 });
  check("continue lets the click finish", true);

  // Stepping, in a method of several lines; set while the page runs.
  const running = await request("setBreakpoints", { source: { path: razor }, breakpoints: [{ line: addLine }] });
  check("a breakpoint can be set while the page runs", running.breakpoints[0].verified && running.breakpoints[0].line === addLine, JSON.stringify(running.breakpoints[0]));
  // The page hears of it through the server's event stream.
  await new Promise((r) => setTimeout(r, 300));
  page.evaluate(() => setTimeout(() => document.querySelector("#add").click(), 0)).catch(() => {});
  const atAdd = await event("stopped");
  const first = (await request("stackTrace", { threadId: 1 })).stackFrames[0];
  check("a breakpoint set while the page runs is hit", atAdd.body.reason === "breakpoint" && first.line === addLine, `${first.name}:${first.line}`);
  await request("next", { threadId: 1 });
  const stepped = await event("stopped");
  const second = (await request("stackTrace", { threadId: 1 })).stackFrames[0];
  check("a step over goes to the next line", stepped.body.reason === "step" && second.line === addLine + 1 && /App\.Add$/.test(second.name), `${stepped.body.reason} ${second.name}:${second.line}`);
  const scope = (await request("scopes", { frameId: second.id })).scopes[0];
  const n = (await request("variables", { variablesReference: scope.variablesReference })).variables.find((v) => v.name === "n");
  check("a local has its value after the step", n?.value === "0" && n.type === "int", JSON.stringify(n));
  await request("next", { threadId: 1 });
  await event("stopped");
  const third = (await request("stackTrace", { threadId: 1 })).stackFrames[0];
  const vars = (await request("variables", { variablesReference: (await request("scopes", { frameId: third.id })).scopes[0].variablesReference })).variables;
  const line = vars.find((v) => v.name === "line");
  const lineFields = line ? (await request("variables", { variablesReference: line.variablesReference })).variables : [];
  check("an object of the app's has named fields", line?.value === "{Line}" && lineFields.map((f) => f.name + "=" + f.value).join(",") === 'Name="l0",Count=0', lineFields.map((f) => f.name + "=" + f.value).join(","));
  await request("setBreakpoints", { source: { path: razor }, breakpoints: [] });
  await request("continue", { threadId: 1 });
  await page.waitForFunction(() => document.querySelector("#lines")?.textContent === "l0=0", null, { timeout: 10000 });
  check("with the breakpoints removed the page runs on", true);
  page.evaluate(() => document.querySelector("#buy").click());
  await page.waitForFunction(() => document.querySelector("#basket")?.textContent === "item0,item1", null, { timeout: 10000 });
  check("and does not stop again", true);

  check("evaluate says it is not supported", await request("evaluate", { expression: "_count" }).then(() => false, (e) => /not evaluated/.test(e.message)));
  await request("disconnect", {});
} catch (e) {
  check(e.message, false);
} finally {
  await browser?.close();
  if (process.platform === "win32") spawn("taskkill", ["/F", "/T", "/PID", String(dap.pid)], { stdio: "ignore" });
  else try { process.kill(-dap.pid, "SIGTERM"); } catch { /* already gone */ }
}
process.exit(failed ? 1 : 0);
