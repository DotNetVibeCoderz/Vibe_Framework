// The page side of Test-Extension.ps1: opens the app, changes it, clicks the
// button whose handler has the breakpoint (without waiting: the page stops),
// then waits for the click to finish once Visual Studio continues.
// usage: node page.mjs <port> <result file>
import { writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const e2e = join(dirname(fileURLToPath(import.meta.url)), "..", "..", "e2e");
const { launch } = await import("file:///" + join(e2e, "chrome.mjs").replace(/\\/g, "/"));
const [port, out] = process.argv.slice(2);
const result = { steps: [] };
const browser = await launch();
try {
  const page = await browser.newPage();
  page.on("console", (m) => result.steps.push("console: " + m.text()));
  for (let i = 0; i < 120; i++) {
    try {
      await page.goto(`http://localhost:${port}/`);
      break;
    } catch {
      await new Promise((r) => setTimeout(r, 1000));
    }
  }
  await page.waitForSelector("#inc", { timeout: 60000 });
  for (let i = 0; i < 3; i++) await page.click("#inc");
  result.steps.push("clicked +1 three times");
  page.evaluate(() => setTimeout(() => document.querySelector("#buy").click(), 0)).catch(() => {});
  result.steps.push("clicked buy");
  writeFileSync(out, JSON.stringify(result));
  await page.waitForFunction(() => document.querySelector("#basket")?.textContent === "item0", null, { timeout: 180000 });
  result.basket = await page.textContent("#basket");
} catch (e) {
  result.error = e.message;
} finally {
  writeFileSync(out, JSON.stringify(result));
  await browser.close();
}
