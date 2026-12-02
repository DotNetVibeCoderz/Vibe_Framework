// System.Net.Http over the browser's fetch. A body is read in pieces on request
// (http.read), so C# sees it as a stream and a server-sent event arrives at once.
export function install({ ops }) {
  // Requests in flight and bodies not read to the end, by the id C# gave them.
  const open = new Map();

  const bytesOf = (base64) => Uint8Array.from(atob(base64), (c) => c.charCodeAt(0));

  const base64Of = (bytes) => {
    let s = "";
    for (let i = 0; i < bytes.length; i += 0x8000) s += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
    return btoa(s);
  };

  // Text crosses to C# as text when it is UTF-8; anything else as base64.
  const piece = (bytes) => {
    try {
      return { text: new TextDecoder("utf-8", { fatal: true, ignoreBOM: true }).decode(bytes) };
    } catch {
      return { base64: base64Of(bytes) };
    }
  };

  ops["http.send"] = async ({ id, url, method, redirect, headers, text, base64, options }) => {
    const controller = new AbortController();
    open.set(id, { controller });
    try {
      const body = text ?? (base64 === undefined ? undefined : bytesOf(base64));
      const res = await fetch(url, { method, redirect, headers, body, ...options, signal: controller.signal });
      open.set(id, { controller, reader: res.body?.getReader() });
      return { status: res.status, statusText: res.statusText, url: res.url, headers: [...res.headers] };
    } catch (e) {
      open.delete(id);
      throw e;
    }
  };

  ops["http.read"] = async ({ id }) => {
    const reader = open.get(id)?.reader;
    if (!reader) {
      open.delete(id);
      return {};
    }
    try {
      for (;;) {
        const { done, value } = await reader.read();
        if (done) {
          open.delete(id);
          return {};
        }
        if (value.length) return piece(value);
      }
    } catch (e) {
      open.delete(id);
      throw e;
    }
  };

  ops["http.abort"] = ({ id }) => {
    open.get(id)?.controller.abort();
    open.delete(id);
  };
}
