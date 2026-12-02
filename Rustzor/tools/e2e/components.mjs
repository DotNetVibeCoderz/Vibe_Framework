// Runs tests/ComponentsSmoke in Chrome: forms with data annotations, file inputs,
// virtualized lists, head and section content, error boundaries, cascading values,
// route constraints, query parameters, cultures, and HttpClient against a real server.
// usage: node components.mjs [--config Release]
import { createServer } from "node:http";
import { readFile } from "node:fs/promises";
import { dirname, extname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { chromium } from "playwright-core";

const root = join(dirname(fileURLToPath(import.meta.url)), "..", "..");
const at = process.argv.indexOf("--config");
const site = join(root, "tests", "ComponentsSmoke", "bin", at > 0 ? process.argv[at + 1] : "Debug", "net10.0", "wwwroot");
const types = { ".html": "text/html", ".js": "text/javascript", ".wasm": "application/wasm", ".json": "application/json" };
const wait = (ms) => new Promise((r) => setTimeout(r, ms));
const aborted = [];

const server = createServer(async (req, res) => {
  const path = new URL(req.url, "http://x").pathname;
  if (path === "/api/items") return res.writeHead(200, { "content-type": "application/json" }).end('[{"id":1,"name":"Teh","price":2.5},{"id":2,"name":"Susu","price":3}]');
  if (path === "/api/cookie") return res.writeHead(200).end((req.headers.cookie ?? "none") + " " + (req.headers["cache-control"] ?? "-"));
  if (path === "/api/bytes") return res.writeHead(200).end(Buffer.from([0, 255, 128, 10]));
  if (path === "/api/echo") {
    const chunks = [];
    for await (const c of req) chunks.push(c);
    const body = Buffer.concat(chunks);
    const h = req.headers;
    const seen = [req.method, req.url, h["content-type"], h.authorization, h["x-own"], h["content-type"] ? body.toString() : body.toString("hex")].map((s) => s ?? "-");
    return res.writeHead(201, "Made", { "x-test": "yes", "content-type": "text/plain; charset=utf-8" }).end(seen.join(" "));
  }
  if (path === "/api/stream") {
    res.writeHead(200, { "content-type": "text/plain" });
    for (const line of ["one", "two", "three"]) {
      res.write(line + "\n");
      await wait(200);
    }
    return res.end();
  }
  if (path === "/api/slow") {
    req.on("close", () => aborted.push(path));
    res.on("close", () => aborted.push(path));
    return setTimeout(() => res.end("late"), 3000);
  }
  if (path.startsWith("/api/")) return res.writeHead(404).end();
  try {
    const file = extname(path) && !path.startsWith("/routes") ? path.slice(1) : "index.html";
    const body = await readFile(join(site, file));
    res.writeHead(200, { "content-type": types[extname(file)] ?? "application/octet-stream", "cache-control": "no-cache" }).end(body);
  } catch {
    res.writeHead(404).end();
  }
});
await new Promise((r) => server.listen(0, r));
const base = `http://localhost:${server.address().port}/`;

const browser = await chromium.launch({ executablePath: process.env.CHROME_PATH ?? "C:/Program Files/Google/Chrome/Application/chrome.exe", headless: true });
const page = await browser.newPage();
page.setDefaultTimeout(10000);
const problems = [];
const logged = [];
let expecting = false;
process.on("uncaughtException", (e) => {
  for (const p of problems) console.log("problem: " + p);
  console.log(e.stack ?? e);
  process.exit(1);
});
page.on("pageerror", (e) => problems.push("page error: " + e.message));
page.on("console", (m) => {
  if (m.type() !== "error" && m.type() !== "warning") return;
  logged.push(m.text());
  if (!expecting) problems.push("console: " + m.text());
});
const check = (name, ok, detail = "") => {
  console.log(`${ok ? "ok  " : "FAIL"} ${name}${ok || detail === "" ? "" : ": " + detail}`);
  if (!ok) problems.push(name);
};
const equal = (name, actual, expected) => check(name, actual === expected, `${JSON.stringify(actual)}, expected ${JSON.stringify(expected)}`);
const text = (selector) => page.locator(selector).first().innerText();
const open = async (path, ready = "h1") => {
  await page.goto(base + path);
  await page.waitForSelector(ready);
};
/** Waits for a text rather than for a time. */
const becomes = async (name, selector, expected) => {
  await page.waitForFunction(([s, e]) => document.querySelector(s)?.innerText === e, [selector, expected], { timeout: 5000 }).catch(() => {});
  equal(name, (await page.locator(selector).count()) ? await text(selector) : null, expected);
};

// ── forms ──
await open("forms");
equal("inputs show the model", await page.$$eval("#name,#count,#discount,#day,#at,#when,#size", (e) => e.map((x) => x.value).join("|")), "|2|1.5|2026-12-02||2026-01-02T03:04|");
equal("radio and multiple select show it too", await page.evaluate(() => [document.querySelector("#cash").checked, document.querySelector("#card").checked, Array.from(document.querySelector("#extras").selectedOptions, (o) => o.value)].join()), "false,true,2");
await page.click("#send");
await becomes("an invalid form is not submitted", "#sent", "invalid");
equal("the summary lists every problem", (await page.$$eval(".validation-errors li", (e) => e.map((x) => x.innerText))).join("|"), "A name, please.|The Size field is required.|Agree first.");
equal("the field's own message", await text("#name-message"), "A name, please.");
check("an invalid field has the class and aria-invalid", await page.$eval("#name", (e) => e.classList.contains("invalid") && e.getAttribute("aria-invalid") === "true"));
await page.fill("#name", "Siti Nurhaliza");
await page.locator("#name").blur();
await becomes("a changed field is validated at once", "#name-message", "The field Name must be a string with a maximum length of 10.");
await page.fill("#name", "Siti");
await page.locator("#name").blur();
await page.waitForFunction(() => !document.querySelector("#name-message"));
check("a good value clears its message", await page.$eval("#name", (e) => e.className.includes("modified valid")));
await page.fill("#count", "2.5");
await page.locator("#count").blur();
await becomes("a number that does not parse", "#count-message", "The Count field must be a number.");
equal("what was typed stays", await page.inputValue("#count"), "2.5");
await page.click("#send");
equal("and the form stays invalid", await text("#sent"), "invalid");
await page.fill("#count", "9");
await page.locator("#count").blur();
await becomes("out of range", "#count-message", "The field Count must be between 1 and 5.");
await page.fill("#count", "4");
await page.fill("#discount", "");
await page.fill("#day", "2027-02-03");
await page.fill("#at", "07:30");
await page.fill("#when", "2027-05-06T07:08");
await page.selectOption("#size", "Large");
await page.selectOption("#extras", ["1", "3"]);
await page.check("#cash");
await page.check("#agree");
await page.fill("#note", "two\nlines");
await page.click("#send");
await becomes("a valid form is submitted with every value", "#sent", "Siti|4||2027-02-03|07:30|2027-05-06 07:08|Large|1+3|Cash|True|two lines");
await page.click("#other");
await page.waitForFunction(() => document.querySelector("#name").value === "Other");
check("another model is another form", await page.$eval("#name", (e) => !e.className.includes("modified")));
await page.fill("#guid", "0f8fad5b-d9cb-469f-a165-70867728950e");
await page.fill("#plainday", "2026-03-04");
await page.locator("#plainday").blur();
await becomes("@bind to a Guid and a DateOnly?", "#plain", "0f8fad5b-d9cb-469f-a165-70867728950e 2026-03-04");

// ── files ──
await open("files");
const png = Buffer.from("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==", "base64");
await page.setInputFiles("#files", [
  { name: "a.txt", mimeType: "text/plain", buffer: Buffer.from("héllo".repeat(60000)) },
  { name: "big.bin", mimeType: "application/octet-stream", buffer: Buffer.alloc(600000) },
  { name: "dot.png", mimeType: "image/png", buffer: png },
]);
await becomes("files are read in pieces, and a large one is refused", "#read", "a.txt 360000 300000 héllo true; Supplied file with size 600000 bytes exceeds the maximum of 512000 bytes.; dot.png image/png true".replaceAll("true", "True"));

// ── virtualized lists ──
await open("lists");
await page.waitForSelector("#rows .row");
const rows = (id) => page.$$eval(`#${id} .row`, (e) => [e.length, e[0]?.innerText, e.at(-1)?.innerText]);
const [count] = await rows("rows");
check("a hundred thousand items render a few rows", count >= 15 && count < 40, count);
equal("the list is as high as all of them", await page.$eval("#rows", (e) => e.scrollHeight), 2000000);
const shown = (id) =>
  page.$eval(`#${id}`, (box) => {
    const b = box.getBoundingClientRect();
    return Array.from(box.querySelectorAll(".row")).filter((r) => r.getBoundingClientRect().bottom > b.top + 1 && r.getBoundingClientRect().top < b.bottom - 1).map((r) => r.innerText);
  });
for (const [top, first] of [[1000000, "50000"], [1000400, "50020"], [400, "20"], [2000000, "99985"]]) {
  await page.$eval("#rows", (e, t) => (e.scrollTop = t), top);
  await page.waitForFunction(([f]) => Array.from(document.querySelectorAll("#rows .row"), (r) => r.innerText).includes(f), [first], { timeout: 5000 }).catch(() => {});
  await wait(100);
  const seen = await shown("rows");
  check(`scrolled to ${top}: rows ${first} on fill the view`, seen[0] === first && seen.length === 15, seen.slice(0, 2) + " ... " + seen.length);
}
await page.click("#fewer");
await page.waitForFunction(() => document.querySelectorAll("#rows .row").length === 3);
equal("the list got shorter", (await rows("rows")).join(), "3,0,2");
await page.waitForSelector("#loaded .row");
await page.$eval("#loaded", (e) => (e.scrollTop = 60000));
await page.waitForSelector("#loaded .wait", { timeout: 3000 }).catch(() => {});
check("placeholders while items load", (await page.locator("#loaded .wait").count()) > 0);
await page.waitForFunction(() => document.querySelector("#loaded .row")?.innerText.startsWith("item 19"));
check("then the items", (await shown("loaded"))[0] === "item 2000", (await shown("loaded"))[0]);
equal("an empty list", await text("#none"), "Nothing");

// ── head and sections ──
await open("head/one");
const meta = () => page.$eval('head meta[name="description"]', (e) => e.content).catch(() => null);
equal("head content is in the head", await meta(), "About one 0");
check("a <title> in it is HTML", await page.evaluate(() => Array.from(document.head.querySelectorAll("title")).some((t) => t.namespaceURI.endsWith("xhtml") && t.textContent === "T0")));
check("what was in the head stays", (await page.locator("head base").count()) === 1);
equal("section content is in the layout", await text("header #more"), "More 0");
await page.click("#more");
await becomes("its events re-render its owner", "#more", "More 1");
equal("and the head follows", await meta(), "About one 1");
await page.click("#second");
await becomes("the same page at another address", "#name", "[two]");
await page.click("#first");
await becomes("a parameter the address no longer has is gone", "#name", "[]");
await page.click("#away");
await page.waitForFunction(() => document.querySelector("h1").innerText === "Home");
check("leaving the page takes both with it", (await meta()) === null && (await page.locator("#more").count()) === 0);
equal("the new page's heading has the focus", await page.evaluate(() => document.activeElement.tagName), "H1");

// ── error boundaries ──
expecting = true;
await open("errors");
for (const [button, message] of [["throw", "from a click"], ["throw-later", "from later"], ["throw-render", "from a render"]]) {
  await page.click("." + button);
  await becomes(`caught ${message}`, ".caught", message);
  await page.click("#recover");
  await page.waitForSelector(".throw");
}
await becomes("caught from OnInitializedAsync", "#start", "from the start False");
await becomes("caught from it later", "#startlater", "from the start True");
equal("the default content", await text("#plain"), "An error has occurred.");
await page.click("#click");
await becomes("the rest of the page goes on", "#alive", "1");
check("errors are logged", logged.some((l) => l.includes("from a render")));
expecting = false;

// ── cascading values ──
await open("cascade");
await becomes("cascading values, by type, by name and the app's", ".reader", "1 Gravicode True");
await page.click("#theme");
await becomes("a new value passes a component that does not re-render", ".reader", "dark 1 Gravicode True");
await page.click("#level");
await becomes("a named one too", ".reader", "dark 2 Gravicode True");

// ── routes and queries ──
await open("routes/9");
for (const [link, expected] of [["to7", "7|||0||"], ["tokey", "0|0f8fad5b-d9cb-469f-a165-70867728950e||0||"], ["to3", "0|||0||3"], ["today", "0||2026-12-02|0||"], ["toprice", "0|||12.50|abc|"]]) {
  await page.click("#" + link);
  await becomes(`route constraints: ${link}`, "#route", expected);
}
await page.click("#tofile");
await becomes("a file is not a page", "h1", "Not here");
await open("query?q=a%20b&Page=3&tag=x&tag=y&max=2.5&open=true");
equal("parameters from the query", await text("#query"), "a b|3|x+y|2.5|True");
await page.click("#next");
await becomes("the page follows the query", "#query", "a b|4|x+y|2.5|True");
equal("so does a component that is not the page", await text("#child"), "4");
equal("the address keeps the others", new URL(page.url()).search, "?q=a%20b&page=4&tag=x&tag=y&max=2.5&open=true");
await page.click("#clear");
await becomes("several at once", "#query", "||x y|2.5|True");
await page.goBack();
await becomes("back", "#query", "a b|4|x+y|2.5|True");
await page.goto(base + "slow");
await page.waitForSelector("#navigating");
await becomes("OnNavigateAsync holds the page back", "h1", "Home");

// ── HttpClient ──
expecting = true;
await open("http");
await page.evaluate(() => (document.cookie = "who=ayu"));
await page.click("#run");
await page.waitForFunction(() => document.querySelector("#state").innerText === "done", null, { timeout: 30000 });
const results = Object.fromEntries((await page.$$eval(".result", (e) => e.map((x) => x.innerText))).map((r) => [r.slice(0, r.indexOf(": ")), r.slice(r.indexOf(": ") + 2)]));
for (const [name, expected] of Object.entries({
  list: "Item { Id = 1, Name = Teh, Price = 2.5 } Item { Id = 2, Name = Susu, Price = 3 }",
  post: '201 Made yes text/plain; charset=utf-8 POST /api/echo?x=1 application/json; charset=utf-8 - - {"id":3,"name":"Kopi \\u2615","price":4.5}',
  headers: "PUT /api/echo text/plain; charset=utf-8 Bearer t0ken 1 hi",
  cookies: "who=ayu no-cache none no-cache",
  form: "POST /api/echo application/x-www-form-urlencoded - - a=1+2",
  bytes: "0,255,128,10",
  "send bytes": "POST /api/echo - - - ff0001",
  missing: "NotFound",
  "missing json": "HttpRequestException",
  "no server": "HttpRequestException <- JsException",
  stream: "one/two/three True",
  timeout: "TaskCanceledException <- TimeoutException",
  cancelled: "TaskCanceledException",
}))
  if (name === "cancelled") check("HttpClient: cancelled", results[name]?.startsWith(expected), results[name]);
  else equal("HttpClient: " + name, results[name], expected);
check("the browser gave up the slow requests too", aborted.length >= 2, aborted.length);

// ── cultures ──
await open("culture", "#text");
const inputs = () => page.$$eval("#number,#date,#form,#formdate", (e) => e.map((x) => x.value).join("|"));
const same = "1234.5|2026-08-17|1234.5|2026-08-17T09:05";
equal("no culture: text", await text("#text"), "1234.5 | ¤1,234 | Monday, 17 August 2026 | 09:05 | 1,234.5");
await page.click("#id");
await becomes("id-ID: text", "#text", "1234,5 | Rp1.234 | Senin, 17 Agustus 2026 | 09.05 | 1.234,5");
equal("id-ID: attributes are for the browser", await page.$eval("#shape", (e) => e.getAttribute("width") + " " + e.getAttribute("height")), "1234.5 1.5");
equal("id-ID: so are inputs", await inputs(), same);
await page.fill("#number", "2000.5");
await becomes("id-ID: a typed number", "#text", "2000,5 | Rp2.000 | Senin, 17 Agustus 2026 | 09.05 | 2.000,5");
await page.fill("#date", "2026-12-02");
await page.locator("#date").blur();
await becomes("id-ID: a picked date", "#text", "2000,5 | Rp2.000 | Rabu, 2 Desember 2026 | 00.00 | 2.000,5");
await page.click("#en");
await becomes("en-US: text", "#text", "2000.5 | $2,000 | Wednesday, 2 December 2026 | 12:00 AM | 2,000.5");

await browser.close();
server.closeAllConnections();
server.close();
for (const p of problems) console.log("problem: " + p);
process.exit(problems.length ? 1 : 0);
