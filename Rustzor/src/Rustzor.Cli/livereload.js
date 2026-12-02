// rustzor serve: reloads the page after each successful rebuild, and shows the
// build errors over the page when a rebuild fails. The app's state survives the
// reload: the fields of its components and services are written to
// sessionStorage first and given back after (HotReload in Rustzor.Components),
// with the scroll position. Injected only by the development server; published
// sites never contain it.
(() => {
  const KEY = "rustzor:hot";
  const HOT = "Microsoft.AspNetCore.Components.HotReload";
  let kept = null;
  try {
    kept = JSON.parse(sessionStorage.getItem(KEY) ?? "null");
    sessionStorage.removeItem(KEY);
  } catch {
    kept = null;
  }
  // Only the reload this script asked for, and only on the same page.
  if (kept && (Date.now() - kept.at > 60000 || kept.page !== location.href)) kept = null;
  // C# debugging: when an editor is attached to `rustzor serve`, the runtime
  // stops at breakpoints and this page waits, with a synchronous request, until
  // the editor says go on. Nothing here runs without an editor attached.
  const DEBUG = "/_rustzor-dev/debug/";
  const syncRequest = (method, path, body) => {
    const x = new XMLHttpRequest();
    x.open(method, path, false);
    x.setRequestHeader("content-type", "text/plain");
    x.send(body ?? null);
    return x.status === 200 ? x.responseText : null;
  };
  const debug = (rt) => {
    let session = null;
    try {
      session = JSON.parse(syncRequest("GET", DEBUG + "session") ?? "null");
    } catch {
      session = null;
    }
    if (!session?.attached) return;
    globalThis.Rustzor.ops["debug.stopped"] = (stop) => {
      const body = JSON.stringify(stop);
      // The server answers "wait" now and then while the editor thinks.
      for (;;) {
        const answer = syncRequest("POST", DEBUG + "stopped", body);
        if (answer === null) return "run";
        if (answer !== "wait") return answer;
      }
    };
    source.addEventListener("debug-breakpoints", (e) => rt.debugBreakpoints(JSON.parse(e.data).text));
    const n = rt.debugAttach((session.entry ? "entry" : "run") + "\n" + session.breakpoints);
    console.info(`Rustzor: debugger attached (${n} breakpoints).`);
  };

  globalThis.RustzorDev = {
    beforeMain(rt) {
      debug(rt);
      if (!kept?.state) return;
      try {
        const n = rt.invoke(HOT, "Restore", kept.state);
        console.info(`Rustzor: state kept across the rebuild (${n} components and services).`);
      } catch (e) {
        console.warn("Rustzor: the state from before the rebuild could not be given back.", e);
      }
    },
    afterMain() {
      if (!kept) return;
      const { x, y } = kept;
      // After the first frames, when the page is as tall as it was.
      requestAnimationFrame(() => requestAnimationFrame(() => scrollTo(x, y)));
    },
  };
  const keep = () => {
    let state = null;
    try {
      state = globalThis.Rustzor?.runtime?.invoke(HOT, "Capture") ?? null;
    } catch (e) {
      console.warn("Rustzor: the state could not be kept; reloading without it.", e);
    }
    try {
      sessionStorage.setItem(KEY, JSON.stringify({ state, x: scrollX, y: scrollY, at: Date.now(), page: location.href }));
    } catch {
      // Storage full or blocked: a plain reload.
    }
  };

  const source = new EventSource("/_rustzor-dev/events");
  let overlay = null;
  let badge = null;

  const show = (text, kind) => {
    if (!badge) {
      badge = document.createElement("div");
      badge.style.cssText =
        "position:fixed;right:12px;bottom:12px;z-index:2147483647;font:600 12px/1 system-ui,sans-serif;" +
        "padding:8px 12px;border-radius:999px;color:#fff;box-shadow:0 4px 14px rgba(0,0,0,.25);transition:opacity .2s";
      document.body.appendChild(badge);
    }
    badge.textContent = text;
    badge.style.background = kind === "error" ? "#b91c1c" : "#c2410c";
    badge.style.opacity = "1";
  };

  const clearOverlay = () => {
    overlay?.remove();
    overlay = null;
  };

  source.addEventListener("building", () => show("Rebuilding…", "busy"));
  source.addEventListener("reload", () => {
    keep();
    location.reload();
  });
  source.addEventListener("build-error", (e) => {
    const { text } = JSON.parse(e.data);
    show("Build failed", "error");
    clearOverlay();
    overlay = document.createElement("div");
    overlay.style.cssText =
      "position:fixed;inset:0;z-index:2147483646;background:rgba(20,10,8,.92);color:#fde2d8;overflow:auto;" +
      "padding:32px;font:13px/1.6 ui-monospace,Consolas,monospace;white-space:pre-wrap";
    const title = document.createElement("div");
    title.style.cssText = "font:700 18px system-ui,sans-serif;color:#fff;margin-bottom:12px";
    title.textContent = "Build failed — fix the errors and save; the page reloads when it builds.";
    const body = document.createElement("div");
    body.textContent = text;
    overlay.append(title, body);
    document.body.appendChild(overlay);
  });
})();
