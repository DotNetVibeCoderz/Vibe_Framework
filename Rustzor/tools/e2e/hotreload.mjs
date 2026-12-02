// `rustzor serve` keeps an app's state across a rebuild: tests/HotReloadSmoke is
// served by the CLI from source, changed in Chrome (a counter, a bound input, a
// list of objects, a singleton service, two child components, the scroll
// position), then one of its files is edited; after the rebuild and reload the
// edit shows and everything else is as it was. The file is put back at the end.
// usage: node hotreload.mjs   (needs src/Rustzor.Build built -c Release)
import { spawn } from "node:child_process";
import { readFileSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { launch } from "./chrome.mjs";

const root = join(dirname(fileURLToPath(import.meta.url)), "..", "..");
const app = join(root, "tests", "HotReloadSmoke");
const edited = join(app, "Pages", "Edited.razor");
const original = readFileSync(edited, "utf8");
const port = 5790 + Math.floor(Math.random() * 100);
const base = `http://localhost:${port}/`;

let failed = 0;
const check = (name, ok, detail = "") => {
  console.log(`${ok ? "PASS" : "FAIL"}  ${name}${detail ? "  (" + detail + ")" : ""}`);
  if (!ok) failed++;
};

let log = "";
const cli = spawn("dotnet", ["run", "--project", join(root, "src", "Rustzor.Cli"), "-c", "Release", "--", "serve", app, "--port", String(port)], {
  stdio: ["ignore", "pipe", "pipe"],
  // Its own process group, so that the CLI `dotnet run` starts goes with it.
  detached: process.platform !== "win32",
});
cli.stdout.on("data", (d) => (log += d));
cli.stderr.on("data", (d) => (log += d));
const until = async (what, test, ms = 240000) => {
  const end = Date.now() + ms;
  while (Date.now() < end) {
    if (await test()) return true;
    await new Promise((r) => setTimeout(r, 250));
  }
  throw new Error(`timed out waiting for ${what}\n${log}`);
};

let browser;
try {
  await until("the server", () => log.includes("Watching for changes"));
  browser = await launch();
  const page = await browser.newPage();
  const problems = [];
  page.on("pageerror", (e) => {
    problems.push(e.message);
    if (process.env.RZ_VERBOSE) console.log("      page error: " + e.message);
  });
  const info = [];
  page.on("console", (m) => {
    if (m.type() === "error") problems.push(m.text());
    else info.push(m.text());
    if (m.type() === "warning" || process.env.RZ_VERBOSE) console.log("      console: " + m.text());
  });
  await page.goto(base);
  await page.waitForSelector("#inc");

  for (let i = 0; i < 3; i++) await page.click("#inc");
  await page.fill("#name", "Siti");
  for (let i = 0; i < 2; i++) await page.click("#add");
  await page.click("#buy");
  await page.click(".edited >> nth=1 >> .click");
  await page.click(".edited >> nth=1 >> .click");
  await page.evaluate(() => scrollTo(0, 700));
  const before = await page.evaluate(() => ({
    count: document.querySelector("#count").textContent,
    echo: document.querySelector("#echo").textContent,
    lines: document.querySelector("#lines").textContent,
    basket: document.querySelector("#basket").textContent,
    clicks: [...document.querySelectorAll(".clicks")].map((e) => e.textContent).join(","),
  }));
  check("the page is changed before the edit", before.count === "3" && before.echo === "Siti" && before.clicks === "0,2", JSON.stringify(before));

  // The edit: new markup in a child component.
  writeFileSync(edited, original.replace('<b class="marker">before</b>', '<b class="marker">after</b>'));
  await until("the reload", async () => (await page.$$eval(".marker", (els) => els.map((e) => e.textContent).join(",")).catch(() => "")) === "after,after");
  await page.waitForFunction(() => document.querySelector("#count")?.textContent === "3", null, { timeout: 10000 }).catch(() => {});
  const after = await page.evaluate(() => ({
    count: document.querySelector("#count").textContent,
    echo: document.querySelector("#echo").textContent,
    input: document.querySelector("#name").value,
    lines: document.querySelector("#lines").textContent,
    basket: document.querySelector("#basket").textContent,
    clicks: [...document.querySelectorAll(".clicks")].map((e) => e.textContent).join(","),
    titles: [...document.querySelectorAll(".title")].map((e) => e.textContent).join(","),
    y: scrollY,
  }));
  check("the edit shows", true);
  check("a field keeps its value", after.count === "3", after.count);
  check("a property bound to an input keeps its value", after.echo === "Siti" && after.input === "Siti", `${after.echo} / ${after.input}`);
  check("a list of objects keeps its items", after.lines === before.lines, after.lines);
  check("a singleton service keeps its state", after.basket === before.basket, after.basket);
  check("each child component keeps its own state", after.clicks === "0,2", after.clicks);
  check("parameters come from the parent, as the new code gives them", after.titles === "from the parent,second", after.titles);
  check("the scroll position is kept", Math.abs(after.y - 700) < 5, String(after.y));
  check("the page says the state was kept", info.some((t) => t.includes("state kept across the rebuild")));
  await page.click("#inc");
  check("the app still works", (await page.textContent("#count")) === "4");
  for (const p of problems) check("no page errors: " + p, false);
} catch (e) {
  check(e.message, false);
} finally {
  writeFileSync(edited, original);
  await browser?.close();
  // `dotnet run` starts the CLI as a child of its own.
  if (process.platform === "win32") spawn("taskkill", ["/F", "/T", "/PID", String(cli.pid)], { stdio: "ignore" });
  else try { process.kill(-cli.pid, "SIGTERM"); } catch { /* already gone */ }
}
process.exit(failed ? 1 : 0);
