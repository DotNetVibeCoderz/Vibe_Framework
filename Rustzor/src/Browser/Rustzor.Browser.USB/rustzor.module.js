// Rustzor.Browser.USB — WebUSB.
export function install({ ops, addHandle, getHandle, releaseHandle }) {
  const b64 = (view) => {
    const bytes = new Uint8Array(view.buffer, view.byteOffset, view.byteLength);
    let s = "";
    for (let i = 0; i < bytes.length; i += 0x8000) s += String.fromCharCode.apply(null, bytes.subarray(i, i + 0x8000));
    return btoa(s);
  };
  const unb64 = (s) => Uint8Array.from(atob(s), (c) => c.charCodeAt(0));
  ops["usb.supported"] = () => "usb" in navigator;
  ops["usb.request"] = async ({ vendor }) => {
    const d = await navigator.usb.requestDevice({ filters: vendor ? [{ vendorId: vendor }] : [] });
    return { h: addHandle(d), product: d.productName ?? "", maker: d.manufacturerName ?? "", vendor: d.vendorId, productId: d.productId };
  };
  ops["usb.open"] = async ({ h, iface }) => {
    const d = getHandle(h);
    await d.open();
    if (d.configuration === null) await d.selectConfiguration(1);
    await d.claimInterface(iface);
    return true;
  };
  ops["usb.out"] = async ({ h, ep, data }) => {
    ok("transfer out", await getHandle(h).transferOut(ep, unb64(data)));
    return true;
  };
  // A stalled or babbling endpoint resolves with a status instead of failing.
  const ok = (what, r) => {
    if (r.status !== "ok") throw new Error(`USB ${what}: ${r.status}`);
    return r;
  };
  ops["usb.in"] = async ({ h, ep, len }) => b64(ok("transfer in", await getHandle(h).transferIn(ep, len)).data);
  ops["usb.control"] = async ({ h, request, value, index, data }) => {
    const setup = { requestType: "vendor", recipient: "device", request, value, index };
    ok("control transfer", await getHandle(h).controlTransferOut(setup, data ? unb64(data) : undefined));
    return true;
  };
  ops["usb.close"] = async ({ h }) => {
    await getHandle(h)?.close();
    releaseHandle(h);
    return true;
  };
}
