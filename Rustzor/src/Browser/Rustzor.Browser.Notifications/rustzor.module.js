// Rustzor.Browser.Notifications — notifications, vibration, app badge.
export function install({ ops, dispatch }) {
  // Clicks on notifications the service worker showed (see service-worker.js).
  navigator.serviceWorker?.addEventListener("message", (e) => {
    if (e.data?.type === "rustzor-notification") dispatch(e.data.id, null);
  });
  ops["notify.supported"] = () => "Notification" in globalThis;
  ops["notify.permission"] = () => ("Notification" in globalThis ? Notification.permission : "denied");
  ops["notify.request"] = () => Notification.requestPermission();
  ops["notify.show"] = ({ title, body, icon, tag, id }) => {
    const options = { body: body ?? undefined, icon: icon ?? undefined, tag: tag ?? undefined };
    let n;
    try {
      n = new Notification(title, options);
    } catch (e) {
      // Chrome on Android shows notifications only through a service worker.
      if (!("serviceWorker" in navigator)) throw e;
      navigator.serviceWorker.getRegistration().then((reg) => {
        if (reg) return reg.showNotification(title, { ...options, data: { rustzorCallback: id, url: location.href } });
        console.warn("Rustzor: this browser shows notifications only through a service worker; register one first.");
      });
      return;
    }
    if (id) {
      n.onclick = () => {
        focus();
        dispatch(id, null);
      };
    }
  };
  ops["notify.vibrate"] = ({ pattern }) => (navigator.vibrate ? navigator.vibrate(pattern) : false);
  ops["notify.badge"] = async ({ count }) => {
    if (!navigator.setAppBadge) return false;
    if (count > 0) await navigator.setAppBadge(count);
    else await navigator.clearAppBadge();
    return true;
  };
}
