// Launches headless Chrome for the e2e tools. RZ_FAKE_MEDIA=1 adds a fake
// camera and microphone (a test pattern and a beep), accepts the permission
// prompts and screen sharing, and lets audio play without a click.
import { chromium } from "playwright-core";

export const fakeMediaArgs = [
  "--use-fake-ui-for-media-stream",
  "--use-fake-device-for-media-stream",
  "--auto-accept-this-tab-capture",
  "--auto-select-desktop-capture-source=Entire screen",
  "--autoplay-policy=no-user-gesture-required",
];

// For checks on how long something takes. RZ_TIMING=report prints the numbers
// without failing on them: a CI machine has no GPU and shares its cores.
export const timing = (ok) => ok || process.env.RZ_TIMING === "report";

// A Linux CI machine has no GPU: Chrome draws WebGL with SwiftShader only when
// asked to (since Chrome 137).
export const softwareGpuArgs = process.platform === "linux" ? ["--enable-unsafe-swiftshader", "--use-angle=swiftshader"] : [];

export function launch() {
  return chromium.launch({
    executablePath: process.env.CHROME_PATH ?? "C:/Program Files/Google/Chrome/Application/chrome.exe",
    headless: true,
    args: [...softwareGpuArgs, ...(process.env.RZ_FAKE_MEDIA ? fakeMediaArgs : [])],
  });
}
