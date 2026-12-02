// The Rustzor service worker. The SDK writes it next to index.html when the
// project sets <RustzorServiceWorker>true</RustzorServiceWorker>, unless the
// app has a wwwroot/service-worker.js of its own.
//
//   offline   pages and files come from the network first and from the cache
//             when there is none; files named by content hash (?v=...) come
//             from the cache at once, because they never change
//   outbox    sends what Rustzor.Browser.BackgroundSync's Outbox queued when
//             the connection is back
//   push      shows { title, body, icon, tag, url } sent by Web Push
//
// Dibuat oleh Gravicode Studios, dipimpin oleh Kang Fadhil.
const CACHE = "rustzor-app";
const root = new URL("./", self.location.href);

self.addEventListener("install", (e) => e.waitUntil(precache()));
self.addEventListener("activate", (e) => e.waitUntil(self.clients.claim()));
self.addEventListener("message", (e) => {
  if (e.data?.type === "SKIP_WAITING") self.skipWaiting();
  // Outbox.FlushAsync, and browsers without Background Sync.
  if (e.data?.type === "RUSTZOR_OUTBOX") {
    const answer = (error) => e.ports[0]?.postMessage({ error });
    e.waitUntil(drain().then(() => answer(null), (err) => answer(String(err?.message ?? err))));
  }
});

async function precache() {
  const cache = await caches.open(CACHE);
  const at = (p) => new URL("_rustzor/" + p, root).href;
  const boot = await (await fetch(at("boot.json"), { cache: "no-cache" })).json();
  const files = [boot.runtime, ...boot.assemblies, ...(boot.modules ?? []), ...(boot.styles ?? [])];
  if (boot.aot) files.push(boot.aot.module, boot.aot.manifest);
  await cache.addAll([root.href, at("boot.json"), at("rustzor.js"), ...files.map(at)]);
}

/** Keeps one version of each hashed file: the old build's copy goes when the new one arrives. */
async function store(request, response) {
  const cache = await caches.open(CACHE);
  if (new URL(request.url).searchParams.has("v")) {
    for (const old of await cache.matchAll(request, { ignoreSearch: true })) {
      if (old.url !== request.url) await cache.delete(old.url);
    }
  }
  await cache.put(request, response);
}

self.addEventListener("fetch", (e) => {
  const request = e.request;
  const url = new URL(request.url);
  if (request.method !== "GET" || !url.href.startsWith(root.href)) return;
  if (request.headers.has("range") || request.headers.get("accept") === "text/event-stream") return;
  e.respondWith(answer(e, request, url));
});

async function answer(e, request, url) {
  if (url.pathname.includes("/_rustzor/") && url.searchParams.has("v")) {
    const hit = await caches.match(request);
    if (hit) return hit;
  }
  try {
    const response = await fetch(request);
    if (response.ok && response.type === "basic") e.waitUntil(store(request, response.clone()));
    return response;
  } catch (error) {
    const hit = (await caches.match(request)) ?? (request.mode === "navigate" ? await caches.match(root.href) : undefined);
    if (hit) return hit;
    throw error;
  }
}

// ── the outbox ──────────────────────────────────────────────────────────────

self.addEventListener("sync", (e) => {
  if (e.tag === "rustzor-outbox") e.waitUntil(drain());
});

const done = (request) =>
  new Promise((resolve, reject) => {
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error);
  });

// One at a time: a sync event and a flush that overlapped would both send the
// same request.
let draining = Promise.resolve();
const drain = () => (draining = draining.catch(() => {}).then(sendAll));

async function sendAll() {
  const open = indexedDB.open("rustzor-outbox", 1);
  open.onupgradeneeded = () => open.result.createObjectStore("outbox", { autoIncrement: true });
  const db = await done(open);
  try {
    const items = () => db.transaction("outbox", "readwrite").objectStore("outbox");
    for (const key of await done(items().getAllKeys())) {
      const item = await done(items().get(key));
      if (!item) continue;
      const bodiless = item.method === "GET" || item.method === "HEAD";
      const response = await fetch(item.url, {
        method: item.method,
        headers: bodiless ? {} : { "content-type": "application/json" },
        body: bodiless ? undefined : item.body,
      });
      // A server error is worth another try; a 4xx will never succeed, so it is dropped.
      if (response.status >= 500 || response.status === 429) throw new Error(`outbox: ${item.url} answered ${response.status}`);
      await done(items().delete(key));
    }
  } finally {
    db.close();
  }
}

// ── push ────────────────────────────────────────────────────────────────────

self.addEventListener("push", (e) => {
  let data = {};
  try {
    data = e.data?.json() ?? {};
  } catch {
    data = { body: e.data?.text() };
  }
  e.waitUntil(
    self.registration.showNotification(data.title ?? "Notification", {
      body: data.body,
      icon: data.icon,
      tag: data.tag,
      data: { url: new URL(data.url ?? "./", root).href },
    }),
  );
});

self.addEventListener("notificationclick", (e) => {
  e.notification.close();
  // rustzorCallback: the page itself showed this one and waits to hear of the click.
  const { rustzorCallback, url } = e.notification.data ?? {};
  e.waitUntil(
    (async () => {
      const pages = await self.clients.matchAll({ type: "window", includeUncontrolled: true });
      if (!pages.length) {
        await self.clients.openWindow(url ?? root.href);
        return;
      }
      const page = pages.find((p) => p.url === url) ?? pages[0];
      await page.focus();
      if (rustzorCallback) page.postMessage({ type: "rustzor-notification", id: rustzorCallback });
      else if (url && page.url !== url) await page.navigate(url);
    })(),
  );
});
