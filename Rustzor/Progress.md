# Rustzor progress

Newest first. Each entry says what was built and how it was checked.

## 2026-12-03: Visual Studio extension and JetBrains plugin for debugging (6.10)

- **Visual Studio 2022 and 2026** (`tools/visualstudio-rustzor`, VSSDK, net472):
  **Debug › Debug Rustzor App in Browser** writes a launch.json for the app and runs
  `rustzor dap` through Visual Studio's Debug Adapter Host
  (`DebugAdapterHost.Launch /LaunchJson: /EngineGuid:`), under an engine of its own
  (`Engine.pkgdef`). `test/Test-Extension.ps1` runs it in Visual Studio itself, in a
  hive of its own: it installs the VSIX, opens `tests/HotReloadSmoke`, sets a breakpoint
  in App.razor through DTE, runs the command, clicks the button in Chrome, and checks
  Visual Studio is in break mode in `App.Buy` on App.razor with the component's fields
  (`_count` = 3), then continues and the click finishes. 9 of 9 checks pass on Visual
  Studio 2022 17.14 and 2026 18.10. A hive made just now merges an extension's menus
  only after `devenv /updateconfiguration`, which the test runs. Published on the
  Visual Studio Marketplace as `GravicodeStudios.rustzor-visualstudio` 0.1.0.
- **JetBrains Rider and IntelliJ IDEA** (`tools/jetbrains-rustzor`, Gradle 9, JDK 21):
  a Rustzor server for LSP4IJ's Debug Adapter Protocol support
  (`com.redhat.devtools.lsp4ij.debugAdapterServer`). The descriptor reports the
  stdio adapter ready at once: with a run configuration's default wait strategy
  LSP4IJ waits for ever. 7 unit tests (command line, parameters, files);
  JetBrains' plugin verifier: compatible with Rider 2026.3 and IntelliJ IDEA 2025.3
  (LSP4IJ's DAP API is marked experimental). In the headless test IDE, LSP4IJ starts
  `rustzor dap` from the plugin and completes `initialize`; a whole session there
  hangs, because LSP4IJ connects under a modal progress on the thread the test holds,
  so that test was not kept. **Not run to a breakpoint in Rider or IntelliJ IDEA.**
  On the JetBrains Marketplace as `com.gravicode.rustzor`: 0.1.0 uploaded by hand on
  the website (a new plugin's first version has to be), 0.1.1 by `gradle publishPlugin`
  with the token in `PUBLISH_TOKEN`; new plugins are reviewed by JetBrains before
  they are listed.
- **VS Code extension 0.2.0** is on the Marketplace.
- `RUSTZOR_DAP_LOG=<file>`: `rustzor dap` writes every message both ways to the file.

## 2026-12-03: release 0.1.0-preview.4 (6.2 and 6.6)

- **6.2**: the runtime changes are committed and pushed in Vibe_Runtime as
  `1564247`, and `Cargo.toml` pins RustNetRuntime at that commit. A runtime built
  from the pin alone (no local patch) gives the same `aot-layout.txt`; rustzor.wasm
  is 2.7 MB, about 770 KB gzipped.
- **6.6**: all 45 packages at `0.1.0-preview.4`; docs, READMEs and the catalog
  (`make-catalog.mjs` now leaves out `src/Bcl`, which are runtime parts, not
  packages). `rustzor new` installs the templates of its own version when another
  version is installed (it used to keep using the old one, which made a project
  that the packages it then added did not restore with).
- **CI on GitHub** (Linux, no GPU) now runs every e2e script, and found: `rustzor
  serve` on Linux and macOS looked for its site under `bin\Debug/...` (MSBuild's
  `OutDir` has backslashes everywhere), fixed; header text in BclCheck ends lines with
  the OS's newline; the ApiPlayground server needs the client of its configuration;
  several sample checks waited a fixed time where a software-rendered frame takes a
  second (now polled with a deadline). Chrome there runs WebGL with SwiftShader
  (`--enable-unsafe-swiftshader`) or WebGPU, not both: with `RZ_NO_GPU=1` the WebGPU
  canvas check and `graphics.mjs` are skipped and say so; compute is still checked.
  Green from `c77a7a4`.
- **Published by hand.** The tag `rustzor-v0.1.0-preview.4` ran the publish
  workflow; its tests passed, and nuget.org refused the push (403: the
  `NUGET_API_KEY` repository secret is invalid or expired). The 45 packages that
  workflow built and tested (its `rustzor-packages-0.1.0-preview.4` artifact) were
  pushed from this machine with the local key, foundations first. The secret needs
  renewing before the next release. The VS Code extension 0.2.0 (`rustzor-vscode`
  artifact, also in `artifacts/`) is not on the Marketplace yet: there is no
  Marketplace token here.
- Verified before tagging: `pack.sh` (45 packages), `package-smoke.sh` and
  `tooling-smoke.sh` at 0.1.0-preview.4; `bcl.sh`; `aot.sh`; `components.mjs`,
  `browser-apis.mjs`, `graphics.mjs`, `hotreload.mjs`, `debug.mjs` and
  `samples.mjs` (14 of 14) in Chrome; a warning-free Release build of the solution.

## 2026-12-03: Phase 6.8 to 6.10: a WebGPU renderer, hot reload that keeps state, C# debugging

- **6.8 WebGPU renderer.** `Rustzor.Graphics` has `GpuRenderer3D` (WGSL, 4× MSAA,
  32-bit indices, one call to JavaScript a frame, meshes uploaded once) beside the
  WebGL 2 `Renderer3D`; both implement `IRenderer3D`, and `Renderers.CreateAsync`
  picks WebGPU where the browser has an adapter. `tools/e2e/graphics.mjs` draws one
  scene (lighting, a selected model, a transparent one, the grid) with both and reads
  the pixels back: mean difference 2.7 of 255 (multisampled edges), 578 of 2,640
  sample points covered.
- **6.9 Hot reload keeps state.** Before `rustzor serve` reloads the page, the fields
  of every component and singleton or scoped service of the app's assemblies go to
  `sessionStorage` (`HotReload` in Rustzor.Components); after it, a component of the
  same type in the same place, and a service of the same type, gets them back once
  initialised. Parameters, injected services and fields whose type changed take the
  new code's values. The scroll position is kept. `tools/e2e/hotreload.mjs` edits
  `tests/HotReloadSmoke` under the CLI and checks a counter, a bound input, a list of
  objects, a singleton service, two instances of one child component and the scroll
  position survive, with the edit showing.
- **6.10 C# debugging.** `rustzor dap` is a Debug Adapter Protocol server: `launch`
  builds, serves and opens the app; the runtime's debugger hook (`runtime/rustzor-wasm/src/debug.rs`)
  stops the page at breakpoints and waits on a synchronous request the server holds
  until the editor continues or steps. Lines and IL offsets, local, parameter, type
  and field names come from the portable PDBs (`SourceMap.cs`); stepping is by line
  and over the app's own code. The VS Code extension (0.2.0) contributes the
  `rustzor` debugger. JetBrains IDEs (LSP4IJ) and Visual Studio (Debug Adapter Host)
  get documented setups and files in `tools/editors`, **not run here**: no Rider on
  this machine, and Visual Studio's launch is interactive; no Visual Studio or Rider
  extension was built. No pause, expression evaluation or exception breakpoints.
  `tools/e2e/debug.mjs` drives `rustzor dap` against Chrome: breakpoints placed and
  moved to code, a stop on a click with the page blocked, the stack with App.razor
  lines, a component's fields (`_count`, a property's backing field, an injected
  service, a list), a step to the next line with a local's value, an app object's
  named fields, breakpoints changed while the page runs, continue. The extension's
  debugger contribution is checked inside VS Code by `test/suite.js`.
- **Runtime fixes these needed** (RustNetRuntime): `Type.EmptyTypes`,
  `Type.GetConstructor(Type[])`, `Dictionary.Remove(key, out value)`, and
  `TryGetValue` giving a value type's default; Conformance 900 checks on .NET and
  RustCLR.

## 2026-12-02: Phase 6.1 to 6.5 and 6.7: CI for the samples, the missing components and APIs, wider AOT

- **6.1 Samples in CI.** `tools/e2e/samples.mjs` serves the build output of every
  sample in turn and runs its script (`meet`, `rupa`, `kamargelap`, `siaga`, `tilik`,
  `loket`, `galasin`, `bening`) or `pages.mjs` over its routes. `rustzor-ci.yml` (in
  `eng/workflows` and the monorepo's `.github/workflows`) builds the runtime and the
  solution, then runs `tests/bcl.sh`, `tests/aot.sh`, `components.mjs`,
  `browser-apis.mjs` and `samples.mjs`; green on GitHub from 2026-12-03.
- **6.3 Browser libraries.** `tests/BrowserSmoke` + `tools/e2e/browser-apis.mjs`
  exercise the fourteen libraries nothing did: Workers, Notifications, Push,
  BackgroundSync (through the real service worker, `Rustzor.Sdk/build/service-worker.js`,
  also offline), OffscreenCanvas, Video, Sensors, WebGPU (compute where Chrome has an
  adapter), WebXR, Bluetooth, USB, Serial, HID and NFC. The device APIs run against
  mocks: not tested on hardware, and the docs say so. Bugs found on the way were
  fixed in the libraries' modules. Chrome 158 headless records no frames as VP8, so
  the test clip is recorded as VP9.
- **6.4 Components.** `DataAnnotationsValidator`, `ValidationMessage For`,
  `InputRadio`/`InputRadioGroup`, `InputFile`, `Virtualize` (items and a provider,
  placeholders), `HeadContent`/`HeadOutlet`/`PageTitle`, `SectionOutlet`/`SectionContent`,
  `ErrorBoundary`, route constraints and query parameters. Checked by
  `tests/ComponentsSmoke` + `tools/e2e/components.mjs`.
- **6.5 Runtime APIs.** `CancelAfter`; `System.Text.Json` (`JsonSerializer`, in
  `src/Bcl/Rustzor.Bcl.Json`); `HttpClient` over `fetch` (`Rustzor.Bcl.Http`); data
  annotations and expression trees; 48 cultures including `id-ID` (in the runtime).
  The bundler ships a `src/Bcl` part only to an app that uses it. `tests/bcl.sh` runs
  `tests/BclCheck` on .NET and on rustzor.wasm: 214 lines, identical.
- **6.7 Wider AOT.** The compiler (`src/Rustzor.Build/Aot`) was rewritten. The module
  now imports the runtime's memory and works in place: array elements, object fields
  and statics are read and written where the runtime keeps them, with no copying in
  or out (`runtime/rustzor-wasm/src/aot.rs`, entry points in the runtime's function
  table). New: instance methods, your own classes and structs (in arrays, fields,
  locals, by `ref`), enums, statics, strings (length, characters, equality, literals),
  `new` of structs and of arrays outside loops, `ref` locals, recursion with a depth
  limit, `MathF`, `float` rounded to single precision, saturating conversions, and
  `throw new ArgumentException("…")`. `aot-layout.txt` (written by
  `build-runtime.sh`) is the contract with the runtime: another layout installs
  nothing. `tests/aot.sh`: `tests/AotBench` (kernels plus structs, objects, statics,
  strings, faults, recursion) prints the same on .NET, interpreted and AOT, at about
  1,700 ms interpreted and 50 ms AOT under Node. KamarGelap, Rupa, Siaga, Bening,
  Galasin and Tilik built with `RustzorAot=true` pass their e2e scripts in Chrome,
  with the module installed (Bening: 59 entry points, 1,355 AOT calls at start).
- **Runtime fixes this needed** (RustNetRuntime, recorded in its `Progress.md`):
  `float` single precision in the interpreter, saturating float-to-integer casts in
  the interpreter and the JIT, `float.ToString("R")`, the current culture per program.
- Verified: `dotnet build Rustzor.slnx -c Release` with no warnings; `tests/bcl.sh`;
  `tests/aot.sh`; `components.mjs`, `browser-apis.mjs` and `samples.mjs` (all 14) in
  Chrome; RustNetRuntime Conformance 897 checks on .NET and RustCLR.
- **6.2 is not done**: `Cargo.toml` still pins `fcabae8`, and the runtime changes
  above are not committed. The local build uses them through `.cargo/config.toml`.

## 2026-10-28: VS Code extension on the Marketplace

- `GravicodeStudios.rustzor` 0.1.0 is published (the `.vsix` from CI, the same
  manifest that was rejected on 2026-10-11 as "suspicious content"). `vsce
  publish` succeeded and the Marketplace query API lists it as public, version
  0.1.0, under the verified Gravicode Studios publisher. The tooling docs now
  install it from the Marketplace.

## 2026-10-23: release 0.1.0-preview.3

- All 45 packages at `0.1.0-preview.3`, the first release since all thirteen
  sample apps were done. New since preview.2: tool calling in `Rustzor.AI`
  (`ChatTool`, `ToolAgent`, `StreamTurnAsync`), cancellable streaming in
  `Rustzor.Browser.Fetch`, `BroadcastChannel.PostRaw`/`OnJson` and
  `NetSession.SendJson`, and the runtime pinned at RustNetRuntime `462c069`.
  Docs, READMEs and the catalog point at the new version.

## 2026-10-23: Bening digital twin sample (13 of 13)

- `samples/Bening`: a digital twin of IPA Leuwi Bening, a fictional 400 L/s conventional
  water treatment plant (Perumda Air Minum Tirta Sangga, on the Ci Sangga river). Routes
  `/` (the control room) and `/laporan` (the daily log sheet).
  - The look: tawas-grey neutrals, PDAM blue as the one accent, the river's brown only for
    water that is not clean yet, and ISA-18.2 alarm colours. Type is Schibsted Grotesk with
    Atkinson Hyperlegible Next and Mono.
  - The signature is the jar row: a beaker per treatment stage, filled with that stage's
    water.
  - Indonesian first with English on a toggle, light and dark (night shift), and a phone
    layout.
- The simulator (in `rustzor.module.js`) is seeded and deterministic, with a sample every
  10 simulated seconds. It models:
  - the river and rain upstream
  - three raw water pumps (duty and standby, bearing wear, protection trips, standby
    auto-start)
  - PAC demand from turbidity, settling, and four filters with head loss and auto
    backwash
  - chlorine residual
  - a 4,000 m³ reservoir against the city's diurnal demand
  - three distribution pumps and the network pressure

  The scripted night (rain at 02.10 and the night operator's dose changes) is part of the
  scenario. The app opens at 06.00 with RW-2's bearing and F-3's head loss in alarm and
  settled water still cloudy.
- C# owns the plant model:
  - the equipment and tag names, and 27 alarm rules (limit, deadband, delay, priority),
    which the engine judges on every sample
  - the alarm log and its acknowledgements
  - the operator's rules for commands: no reset before the trip is acknowledged, no
    stopping the last running pump, one backwash at a time with at least three filters in
    service, no repair on a running pump, no commands while replaying
  - work orders, notes, saved views, the shift log, KPIs (production, kWh, kWh/m³, PAC,
    OEE) and CSV exports (the history by minute, the hourly log, alarms, work orders)

  The viewer's run, notes, views, orders and acknowledgements persist in localStorage. The
  run is rebuilt on reload by replaying the seed and the commands.
- The 3D model is procedural: `samples/Bening/assets-src/make_ipa.py` builds it in Blender
  5.2 through the Blender MCP server.
  - 8,212 faces, merged per piece of equipment and material into 137 meshes;
    `ipa.glb` is 812 KB.
  - Custom properties mark equipment (`asset`), turning parts (`spin`), water surfaces
    (`water`) and the reservoir gauge (`level`).
  - The script works in its own scene and removes everything it made. Rodin was not used,
    because the equipment needs exact sizes.
- The engine (WebGL2):
  - a shadow map, water tinted by each stage's turbidity with a ripple, and equipment
    tinted by state and alarm, with pulsing beacons until an alarm is acknowledged
  - GPU id-buffer picking, orbit, pan and zoom
  - the timeline strip with replay, and sparklines drawn from the history
  - a night exposure for the dark theme
- Runtime fix (RustNetRuntime, local checkout, not committed): `double.Parse` and
  `double.TryParse` over a `ReadOnlySpan<char>` bound to the string overload's natives and
  threw ArgumentNullException. They now read the span's characters. Conformance check
  `SpanParseChecks` fails without the fix. Conformance passes 488/488 on .NET and on
  RustCLR, `cargo test --workspace` passes 473, and `tests/embedded.sh` passes.
- Verified: `tools/e2e/bening.mjs` passes all 48 checks three runs in a row. They cover:
  - the GLB fully drawn
  - determinism (same seed, same hash; another seed differs; live equals a separate run)
  - the morning's alarms and the night shift's acknowledgements
  - a 3D pick of RW-2 with the engine's values and sparklines
  - acknowledgement reaching the engine
  - a manual trip of RW-1 bringing RW-3 on after 30 s, and the reset refused until
    acknowledged
  - underdosed PAC clouding the settled water and its jar
  - timeline replay to 03.30 locking the controls, and "See it happen" and "Back to now"
  - a work order refused on a running pump and done once it is stopped
  - a view, a note, acknowledgements and the run itself surviving a reload (same history
    hash)
  - the history, hourly and alarm CSVs against the engine
  - language, phone layout and no console errors

  Measurements:
  - Frames take 1.8 ms of CPU at p50 and 2.7 ms at p95 while orbiting with the clock at
    60×.
  - The room is ready in about 1.8 s; the model loads in about 0.15 s.
  - The solution builds with no warnings.
  - Every Bening route renders without console errors, and the Meet, Rupa, Kamar Gelap,
    Siaga, Tilik, Loket and Galasin checks pass on the new runtime.

  Screenshots looked at and fixed: the yard and ground fighting for depth, the night view
  too bright, the selected tag over the alarm tag, the log sheet clipped by its grid, and
  the phone KPI strip.
- All thirteen sample apps of `solution-design.md` are now done.

## 2026-10-22: Galasin multiplayer game sample

- `samples/Galasin`: gobak sodor (galasin, hadang) in 3D for up to eight players, one per
  browser tab, with no server. Routes `/` and `/r/{room}` (the court) and `/aturan` (the
  rules, with a plan of the court). A kampung yard at golden hour: the papan skor is a
  chalkboard with the score in turus, the sign-up sheet a buku tulis page, a tag a red
  GANTI! stamp; Bowlby One, Familjen Grotesk, Kalam and DM Mono; Indonesian first,
  English on a toggle; one deliberate look in either OS theme; touch stick on phones.
- Multiplayer over `Rustzor.Game`'s `NetSession` (BroadcastChannel). The referee (the
  on-screen player tab with the smallest id) runs the rules and the bots at 20 Hz and
  broadcasts snapshots; the others send their own position and interpolate the rest
  110 ms behind. Each tab moves its own player in the engine, held to its role. The match
  survives the referee closing (the next player tab carries on from the last snapshot), a
  hidden referee hands over to a visible tab, a player who goes quiet is played by a bot
  until they come back, and a tab that opens mid-match watches. Rules in C#: reach 0.7 m
  (1.15 m lunging), safe home and far boxes, round trips, the swap, clock and target.
- Assets: five models generated with the Rodin MCP server (a kid in a T-pose, a pos ronda,
  a mango tree, a gapura, an onthel), finished in Blender 5.2 through the Blender MCP
  server by `samples/Galasin/assets-src/make_galasin.py` (decimation to about 4,000 faces,
  a 19-bone rig with heat-map weights, Idle/Run/Tag/Cheer/Sad, a vertex mask for the team
  shirt, a procedural flagpole whose flag waves on four bones, 512-1024 px JPEG colour
  maps). `anak.glb` 363 KB, `kampung.glb` 752 KB. The script works in its own scene and
  removes everything it made. The raw Rodin downloads (7-9 MB each) are git-ignored; their
  prompts are in the script.
- The engine (`rustzor.module.js`, WebGL2): GLB parsing, GPU skinning with cross-faded
  clips, a 2048² shadow map, procedural dirt, grass and chalk lines, sky and fog, name
  tags on an overlay, the local player's ring and glowing line, keyboard, gamepad and
  touch, a synthesised whistle and kentongan.
- Library changes: `NetSession.SendJson(type, json)` sends a payload that is already JSON;
  `BroadcastChannel.PostRaw(json)` posts JSON as an object and `OnJson` receives it
  parsed once, and `NetSession.Local` uses both. Between tabs this cut the referee's
  broadcast from about 2.4 ms to 0.5 ms and a client's receive from about 3 ms to under
  1 ms (string escaping and the second parse were the cost). Snapshots and positions travel
  as strings of whole numbers (centimetres, centiradians) for the same reason.
- Verified: `tools/e2e/galasin.mjs` passes all 38 checks three runs in a row (two tabs:
  sign-up, start from either tab, keyboard movement seen in the other tab, the line
  constraint, the safe home box, a tag that swaps the teams in both tabs, half trips and
  repeated homecomings scoring nothing, a round trip scoring one in turus, a win with
  Cheer and Sad; then eight kids with bots held at the same place in both tabs, 20
  snapshots a second, a watcher tab, the referee's tab closing mid-match with a bot taking
  the player over and the clock running on, the language toggle, the rules page, the
  phone layout, no console errors). Frames take 1.3-1.6 ms of CPU (p95 under 3 ms) at
  60 fps; the referee's C# tick 3-6 ms with two tabs sharing headless Chrome, about 2 ms
  alone. Every route of every sample renders with no console errors and the Meet, Rupa,
  Kamar Gelap, Siaga, Tilik and Loket checks pass; the solution builds with no warnings.
  Screenshots looked at and fixed (lobby camera hiding the players behind the sheet, the
  flagpole in front of the camera, the brand on a light sky, the role strip under the
  thumbs on phones, labels on the court plan).
- No runtime changes were needed.

## 2026-10-22: Loket AI assistant sample

- `samples/Loket`: a bilingual (Indonesian first, English on a toggle) front-desk assistant
  for Kelurahan Kemuning Raya, an invented neighbourhood office, answering from its own
  procedures with citations. Routes `/` and `/c/{id}` (the counter), `/dokumen` (the
  document archive), `/catatan` (staff notes), `/pengaturan` (provider, key, persona).
  Service-counter look: a queue board with the ticket number in marigold, conversations as
  numbered queue tickets, citations as red rubber stamps, tool calls as filled-in slips;
  Big Shoulders Display, Plus Jakarta Sans and Spline Sans Mono; light and dark; a drawer
  on phones.
- Chat: streaming with Stop (the HTTP request is aborted in the browser), Markdown that
  escapes everything before adding its own tags (tables, lists, code blocks with Copy,
  http/https/mailto links only), conversations with search, rename and delete in
  localStorage, export to Markdown and JSON, a persona editor with three presets, token and
  cost counters, images for vision models, voice input (Web Speech API) and spoken replies
  where the browser has them.
- Providers: an offline demo model (no key or network; it picks the same tools a real model
  would and streams word by word), Azure OpenAI, OpenAI, Anthropic, any OpenAI-compatible
  endpoint; a connection test. Tools: an exact decimal calculator that reads Indonesian
  number formats, the office clock in WIB with opening hours, document search, and a staff
  note. Documents: five seeded SOPs plus dropped or picked `.md`/`.txt`/`.pdf` (pdf.js),
  chunked per section and searched with BM25 and a light Indonesian stemmer; a citation
  opens its passage, and the archive opens on it highlighted.
- `Rustzor.AI`: tool calling. `ChatTool`, `ToolCall`, `ChatTurn` (with `StopReason`),
  `IToolChatModel.StreamTurnAsync` on `OpenAiChat` and `ClaudeChat` (tool definitions,
  streamed argument assembly, tool-result messages in each API's shape, usage from the
  stream), and `ToolAgent`, the run-tools-and-reply loop. `ChatMessage` gained
  `ToolCalls`/`ToolCallId`; existing signatures are unchanged.
- `Rustzor.Browser.Fetch`: `StreamAsync(request, onChunk, CancellationToken)` aborts the
  browser fetch (`fetch.abort`) and fails with `OperationCanceledException`.
- Verified: `tools/e2e/loket.mjs` passes all 22 offline checks three times in a row:
  streaming in pieces, Stop, Markdown, the calculator card (`15% * 2.400.000 = 360000`), a
  note, `<script>`/`<img onerror>` shown as text and never run, a dropped document found and
  cited with its passage opened, token counts, persistence across a reload, delete, and the
  OpenAI-compatible provider over HTTP against a mock that streams a tool call in pieces.
  Live with Azure OpenAI gpt-5-mini (key from an env var, never printed or stored in the
  repo): a real calculator call (`(3250000 * 17) / 100 = 552500`), 432 streamed content
  events in one answer, a cited document search, the provider's token counts; all passed.
  Every route renders with no console errors; the solution builds with no warnings; the
  other samples' pages render and the Meet, Rupa, Kamar Gelap, Siaga and Tilik checks pass.
  Screenshots looked at and fixed (drawer button on desktop, source sheet covering the
  answer, the demo quoting an unrelated procedure, number grouping, passage scrolling).
- Found while building it: gpt-5-mini spends hidden reasoning tokens against
  `max_completion_tokens`, so a long answer at 1200 came back empty with
  `finish_reason: "length"`; Loket now asks for 4096 and says so when a reply is cut off.
- Runtime (RustNetRuntime, local, not committed; Rustzor still pins 55de031, so the rev has
  to move before Loket runs from a clean checkout):
  - `crates/rustclr-core/src/loader.rs`: an explicit interface implementation on a
    constructed generic type (`EventCallback<T>`'s `IEventCallbackLike.Untyped`, reached
    by any `@onclick` on a `NavLink`) was not found; `MethodImpl` lookup now falls back to
    the open definition. `ExplicitGenericChecks`.
  - `crates/rustclr-bcl/src/extras.rs`: `String.IndexOf(string, int, StringComparison)`,
    `IndexOf(string, int, int, StringComparison)`, and an exact `IndexOf(char, int, int)`
    (without it the arity fallback read the count as a comparison, which broke Tilik's edge
    measurement until caught by its e2e). `StringSearchChecks`.
  - `crates/rustclr-core/src/interp.rs`: delegate `Invoke` roots the delegate's targets and
    arguments for the whole invocation list, so a handler that unsubscribes a later one no
    longer lets a collection free its receiver (a `MissingFieldException` on a page leaving
    during `LocationChanged`). `GcEventChecks`, also under constant collection in
    `crates/rustclr-bcl/tests/gc_natives.rs`.
  - Conformance 486 checks, 0 failures on .NET and on RustCLR; `cargo test --workspace`
    473 passed; `tests/embedded.sh` all targets build without std. Each check fails
    without its fix.

## 2026-10-22: Tilik CAD viewer sample

- `samples/Tilik`: a design-review viewer for the RW-63 two-stage gear reducer of a
  (fictional) Surabaya farm-machinery maker. Routes `/` (the model: assembly tree, 3D view,
  details) and `/bom` (the bill of materials, CSV download). Machine-shop look: steel
  neutrals, layout-dye violet, caution yellow for selection and pins; section cuts hatched
  per part and measurements drawn as dimension lines with feature-control frames.
- The model: 36 named parts in five groups, 45,000 triangles, 1.15 MB GLB with part number,
  material, density and make/buy in the glTF extras. Made in the user's Blender 5.2 through
  the Blender MCP server by `samples/Tilik/assets-src/make_rw63.py`: bmesh solids of
  revolution, involute spur gears (z14/z34 m2.5, z15/z38 m3, 6.15 : 1, meshing at 60 and
  79.5 mm centres), a split housing from exact booleans with a casting bevel. The script
  works in its own scene and removes it afterwards. No generated (Rodin) models were needed:
  a CAD review wants exact geometry.
- The engine (`rustzor.module.js`, WebGL2): GLB and STL parsing, per-part buffers, feature
  edges and wireframe from welded vertices, shaded/edges/wireframe/x-ray, section caps by a
  stencil pass per part with drafting hatch, ray-cast picking (including the caps),
  vertex snapping that prefers the corner nearest the hit surface, edge chaining, angle,
  orbit with inertia, pinch, view cube, orthographic, explode, note pins that fade when
  hidden, PNG export of the view with its overlay. C# owns the tree, visibility, selection,
  measurements, notes and saved views (localStorage), and the BOM.
- Verified: `tools/e2e/tilik.mjs` passes all 28 checks against the GLB itself (picking,
  hide and isolate in the draw list and pixels, the Y section, 140.00 mm between two bolt
  heads, a 36.00 mm edge and a 90.0° angle on the input key, explode, a note and a saved
  view across a reload, the CSV's 23 lines and 36 parts, an STL cube's 8 cm³, a PNG, no
  console errors). The model opens in about 0.45 s; orbiting draws a frame in 0.6 ms
  (p95 0.9 ms) and holds 60 fps in headless Chrome. Both routes render with no console
  errors in light, dark and at 400 px; the screenshots were looked at and fixed (view cube
  pitch, dim x-ray in dark, phone fit, tree part numbers, pins behind the model).
- Bugs found and fixed while building it: a new canvas kept its predecessor's size after
  coming back from another page; `Files.SaveTextAsync` opens the native save picker in
  Chrome, so the CSV uses a plain download.
- No runtime or library changes.

## 2026-10-22: Siaga Citarum GIS sample

- `samples/Siaga`: a flood map for a BPBD flood desk in the Bandung basin, styled as a
  topographic sheet (title block, contours, italic water names, dash-dot boundaries, a
  live graticule collar, a neatline), with the four alert levels on a river-gauge board.
  Routes `/` (the map) and `/laporan` (a printable situation report).
- Its own map engine in `rustzor.module.js`: Web Mercator, layers kept as Path2D in
  metres and drawn with one transform per frame, pan with inertia, wheel and pinch zoom
  to the pointer, label collision, heat map, hit testing, sketching and vertex handles,
  an optional OpenStreetMap background that turns itself off offline. C# owns layers,
  styles (single, categorized, graduated with quantile or equal breaks, heat), the
  attribute table, search, the user's features in IndexedDB, and every measurement and
  query: Haversine distance, spherical area, point in polygon, distance to lines and
  areas, buffer, select by area. GeoJSON and CSV import (pick, drop, paste) and GeoJSON
  export; geolocation with a clear message when denied.
- Data generated by `samples/Siaga/data/make-data.mjs` (about 1 MB, 46,000 vertices):
  contours from a modelled basin, kecamatan as a noisy Voronoi round their real seats,
  rivers and roads through real places, flood extents, gauges, posko, reports.
- Runtime: `System.IO.Path` (GetFileName, GetFileNameWithoutExtension, GetExtension,
  HasExtension, GetDirectoryName, ChangeExtension, Combine and Join) was missing; added
  in `crates/rustclr-bcl/src/paths.rs` with unit tests and `PathChecks` in the
  conformance fixture (479 checks, 0 failures on .NET; passes on RustCLR). Not committed
  in Vibe_Runtime yet; the pinned rev 2b19f7f lacks it, so importing a file needs it.
- Verified: `tools/e2e/siaga.mjs` passes all 27 checks (projection, pan and zoom,
  identify, table and map selection both ways, geodesic area and perimeter within 1%,
  a 3 km buffer and select by area against its own distance and point-in-polygon tests,
  GeoJSON round trip, vertex edit, reload, reset, location denied, no console errors).
  Panning and zooming over 45,827 vertices: 4.2 ms median, 6.8 ms p95 per frame. Every
  route renders with no console errors; the layout fits 400 px with no sideways scroll.

## 2026-10-22: Kamar Gelap photo-editor sample

- `samples/KamarGelap`: a Photoshop-like layered photo editor, styled as a
  darkroom (dark first; a contact-sheet light theme). Routes `/` (start: the
  sample, open a photo or a `.kamar` project, continue the autosaved picture,
  new canvas presets with a background) and `/edit` (the editor). The sample is
  a 2000 × 1500 Merapi dawn painted by the app, with a hue/saturation layer, a
  masked levels layer, a multiply vignette and a caption.
- C# owns the document (layers, adjustment settings, selection geometry,
  history order, tools); the app's `rustzor.module.js` owns the pixels: a 2D
  canvas per layer and mask, a WebGL2 compositor (eight blend modes, opacity,
  masks, layer offsets; adjustment layers as shaders), filters as shader
  passes, brush, eraser, clone stamp and gradient strokes in the pointer
  handler, flood fill, copy-on-write snapshots per history step, PNG/JPEG/WebP
  export, project files and an IndexedDB autosave. Layers under the active one
  are cached and a brush frame recomposites only the region it painted.
- Why the GPU: the interpreter runs about 1.4 µs per simple loop iteration, so
  one pass over 3 million pixels in C# would take about four seconds. Measured
  on the sample (Intel UHD 620, the GPU waited on): a brush frame 1.9 ms median,
  2.5 ms p95; Gaussian blur 20 px 50 ms (36 ms of it on the GPU, the rest the
  readback into the layer); sharpen 33 ms; noise 25 ms.
- Verified: `tools/e2e/kamargelap.mjs` passes 21 checks that read pixels back
  (stroke, multiply inside a selection only, black & white on and off restores
  every value, blur halves the terraces' variance, undo and redo, crop to
  1000 × 700, PNG decoded at that size, autosave after a reload, no console
  errors). Every route of every sample renders without console errors;
  `meet.mjs` passes; `rupa.mjs` passes (its 300-shape drag check sits at the
  16.7 ms frame budget on this laptop and missed once in six runs). The
  solution builds without warnings.
- RustNetRuntime (uncommitted, with the earlier rounds' changes):
  `"text".AsSpan(...)` (the span helper only took arrays), `Span<char>.ToString()`
  returning the text (registered with the full library, so the console tier's
  footprint stays under `MINIMAL_BCL_BYTES`), `int/long.Parse` and `TryParse`
  honouring `NumberStyles.HexNumber`, spans and providers, and
  `char.IsAsciiHexDigit`, `IsAsciiHexDigitLower/Upper`, `IsAsciiLetterOrDigit`,
  `Uri.IsHexDigit`. Conformance check `HexChecks.cs` (476 checks on .NET and on
  RustCLR); `cargo test --workspace` and `tests/embedded.sh` pass.

## 2026-10-22: Rupa design-tool sample

- `samples/Rupa`: a Figma-like vector design tool. Routes `/` (files kept in
  the browser, with thumbnails; new, open `.rupa.json`, delete, restore the
  sample) and `/file/{Id}` (the editor). Seed file: Lintas, three screens of an
  invented Jabodetabek commuter-rail app, four components, twelve colour styles.
- Editor: infinite canvas (Space/middle/trackpad pan, Ctrl+wheel and pinch
  zoom to the pointer, Shift+1/Shift+2); frame, rectangle, ellipse, line, pen,
  text and image tools; select, marquee, deep select, move with snapping and
  spacing readouts, eight resize handles, rotation, group, z-order, duplicate,
  copy/paste, nudge, undo/redo; layers with rename/hide/lock; properties incl.
  auto layout; components with instances that follow the main and keep text
  overrides, detach; colour styles; SVG and PNG export (fonts inlined);
  autosave to OPFS; Figma's shortcuts. Its own browser module handles canvas
  input (one message per animation frame), text measuring and export.
- Performance (interpreted, 300 shapes on the page, one pointer move per
  frame): about 12 ms of work per move dragging one shape, 11 ms dragging 167,
  11 ms dragging the whole frame; 56 fps in headless Chrome. Getting there:
  per-layer views that render only when their layer changes, a separate child
  list per container, the drag shown by the browser (C# redraws once on
  release), snapping by binary search over sorted edges, overlay guides as
  two paths, and the two library changes below.
- Library: `Rustzor.Components` renderer patches same-shaped child lists pairwise
  without building identity strings and tables; `Rustzor.Core` `JsonWriter`
  writes strings that need no escaping in one append (every interop call);
  `js/rustzor.js` creates `image`, `marker`, `filter` and the other missing
  SVG tags in the SVG namespace (an `<image>` drew nothing before).
- RustNetRuntime (uncommitted, with conformance checks in `SortChecks.cs`):
  `Array.Sort(keys, items)`, `(keys, items, comparer)` and `(array, index,
  length)`; built-in exceptions get .NET's hierarchy, so `catch
  (ArgumentException)` catches a runtime `ArgumentOutOfRangeException`;
  `new Dictionary(dictionary)` copies its source. Conformance 472/472 on .NET
  and RustCLR, `cargo test --workspace` and `tests/embedded.sh` pass.
- Verified: `tools/e2e/rupa.mjs` (32 checks), every route of every sample
  renders after the library changes, `meet.mjs` passes; screenshots by
  `tools/e2e/rupa-shots.mjs`.

## 2026-10-22: Ruang Redaksi video-call sample

- `samples/Meet`: video calls for Kabar Pesisir, a cooperative of five coastal
  newsrooms, between tabs of one browser with no server. Tabs in a room
  announce themselves on a `BroadcastChannel` every 1.5 s; for each pair the
  smaller id calls, so nobody offers twice; offers, answers and ICE
  candidates go over the same channel, then media and a data channel go peer
  to peer. Routes: `/` (rooms, with who is in each, live), `/r/{RoomId}`
  (pre-join check, then the call), `/recordings`.
- Pre-join: camera on a preview monitor with title-safe guides, the
  microphone on a 24-segment PPM, camera and microphone pickers, name strap
  and bureau, who is already in the room. The call: a grid sized with
  container query units, lower-third straps, a tally lamp on the active
  speaker from audio levels, mute, camera, screen share in a spotlight, chat,
  raised hands in order, reactions, the meeting's rundown moved for everyone,
  a timecode, leave or end for everyone. Recording mixes everyone's picture
  and voice into one 1280×720 video in the tab, shown to the others as REC.
  No camera: microphone only and a slate with initials; no devices at all:
  watch, listen and chat.
- Its own look: a news studio. Sofia Sans Extra Condensed straps and slugs,
  Onest, Martian Mono timecode; studio grey-blue with tally red and cue
  amber; picture areas stay dark in both themes.
- Libraries:
  - `Rustzor.Browser.WebRTC`: every connection has an audio and a video slot
    even with nothing to send (a peer without a camera still receives video,
    and a track can be added later); `ReplaceTrackAsync` (screen sharing
    without renegotiating); `OnDataOpen`/`DataOpen`; `Remote`;
    `RemoteStream.Level()` and `VideoSize`; `AttachTo(..., muted)`; the
    remote stream's handle and meter are released on `Dispose`.
  - `Rustzor.Browser.Media`: `MediaMixer` (several streams into one canvas
    grid with labels, and their sound mixed); `MediaRecorder` takes any
    stream handle and `FinishAsync` returns the size; microphone choice in
    `GetUserMediaAsync`; `HasAudio`/`HasVideo`; `OnEnded` (the browser's
    "Stop sharing"); level meters closed with their stream.
  - `tools/e2e/chrome.mjs`: one launcher for `probe.mjs` and `pages.mjs`;
    `RZ_FAKE_MEDIA=1` adds a fake camera, microphone and screen.
- Verified: warning-free build; every route renders with no console errors
  (`pages.mjs` with fake media); `node tools/e2e/meet.mjs` passes all 23
  checks: two tabs see each other's video, chat crosses the data channel, mute,
  a raised hand and a reaction show on the other side, the rundown moves for
  both, the tally lights, recording is announced and the saved 1280×720 video
  shows the call (94% of a sampled frame is the fake cameras' picture), screen
  share reaches the other tab and returns to the grid, a third tab without a
  camera sees the others and shows a slate, leaving removes the tile, ending
  for everyone ends the call for the others, and the call fits a 400 px phone
  without sideways scrolling. No runtime changes were needed.

## 2026-10-11: Jati Lestari ERP sample

- `samples/Erp`: ERP for a teak furniture workshop in Jepara, on `Rustzor.UI`
  and IndexedDB. Overview (cash, receivables, payables, stock value, what
  needs attention, sales against cost of sales, this month's profit and loss,
  stock by warehouse); sales (order, delivery note, invoice with PPN 11%,
  payment, overdue invoices); purchasing (order, goods receipt, bill payment,
  "reorder what is low"); production (bills of materials with wages, work
  orders from planned to finished, standard cost and margin); inventory in
  three warehouses at moving-average cost, stock cards and transfers; and
  accounting: journal, trial balance, profit and loss by period, balance
  sheet, cash expenses. Every action posts a balanced journal entry; the
  inventory page checks each stock group against its ledger account.
- Its own look: oiled-teak sidebar with grain, document numbers stencilled
  like export-crate marks (Big Shoulders Stencil), the order's paper trail as
  a row of crate tags; Hanken Grotesk and Fragment Mono; light and dark.
- Seed: eleven weeks played through the same actions (purchases, batches,
  sales, payments, rent and salaries), so every figure comes from a document.
  The simulation also runs on .NET and on `rustnet run` from a console
  harness; both produce the same history.
- RustNetRuntime: `DateTime.ParseExact` (one format or several) and
  `TryParseExact`, invariant culture, custom and standard formats; a
  conformance check (`DateChecks.cs`) and unit tests. Found while building:
  RustCLR's LINQ is eager (documented), so a key selector with side effects
  runs at the call; the seed draws its random numbers outside selectors.
- Verified in headless Chrome: every route renders with no console errors;
  a scripted cycle (purchase 2 m³ of teak and receive it, sell 4 chairs,
  deliver, invoice and collect, make 2 tables) checks the stock changes, each
  posting (inventory 29.000.000, PPN masukan 3.190.000, receivable 8.214.000,
  PPN keluaran 814.000, wages 1.700.000), the balanced trial balance and
  balance sheet, the ledger reconciliation, a reload keeping the data and the
  reset. No sideways scrolling at 400 px on any screen.

## 2026-10-11: release 0.1.0-preview.2

- All 45 packages at `0.1.0-preview.2`, the first release with `Rustzor.Cli`
  and `Rustzor.Templates`, so `dotnet tool install -g Rustzor.Cli --prerelease`
  works from nuget.org. Docs, READMEs and the catalog point at the new version.
- VS Code extension: publisher `GravicodeStudios`; the CLI runs through
  `execFile` with an argument list, never a shell. The Marketplace rejects the
  upload ("suspicious content") whatever the manifest, README, icon or snippets;
  it waits on Marketplace support. The `.vsix` from CI installs by hand.

## 2026-10-11: phase 5, tooling

- `Rustzor.Cli`, the `rustzor` command (a .NET tool): `new` (installs the
  templates of its own version when missing), `serve` (Kestrel dev server with
  SPA fallback and no-cache headers; rebuilds on save and reloads open pages
  through server-sent events; a failed build is shown over the page with
  project-relative paths), `publish` (with `--aot`, and a size report raw and
  gzipped), `add` (50 short names such as `ui`, `fetch`, `camera`), `info`.
- `Rustzor.Templates`: `rustzor` (Rustzor.UI shell with Home, Counter and
  Tasks in localStorage), `rustzor-empty`, `rustzorlib` (component, C# over a
  browser API and its `rustzor.module.js`). Packing writes the package
  version into each template.
- VS Code extension (`tools/vscode-rustzor`): commands for new project,
  serve and stop, publish (also AOT), add package (searchable list), info,
  install the CLI, docs; a serve button in the status bar; Razor, C# and
  JavaScript snippets. Tested inside VS Code (commands registered, Rustzor
  app detected); packed as a `.vsix` by CI.
- Package catalog: `docs/catalog/index.html` (search, group filters, copy
  buttons, both themes) and `docs/en|id/packages.md`, generated from the
  projects by `tools/e2e/make-catalog.mjs`; CI fails when they are stale.
  45 packages now, with icons for the two new ones.
- Verified: a CLI installed from the packed packages created all three
  templates; `serve` rebuilt in about 3 s and reloaded the open page, showed a
  syntax error over the page and cleared it after the fix; an app using a
  `rustzorlib` library got the library's browser module; `publish --aot`
  produced a 671 KB (gzipped) site. `scripts/tooling-smoke.sh` repeats this in CI.
- Docs: `docs/en/tooling.md` and `docs/id/tooling.md`; getting started, the
  READMEs, limitations, architecture and building from source updated.

## 2026-10-11: packages, documentation, release pipeline

**Published:** `0.1.0-preview.1`, all 43 packages, to nuget.org by the
`rustzor-v0.1.0-preview.1` tag (run 38132584251: CI at the release version,
package smoke test passed, 43 pushes). Rustzor now lives in
`Vibe_Framework/Rustzor`.

- Every package has its own icon (`assets/icons`, 43 icons from
  `tools/e2e/make-icons.mjs`: the Rustzor hex mark, a label per package, a
  colour per group) and a real package README (`assets/nuget-readme.md`).
- `scripts/pack.sh` packs all 43 packages at `0.1.0-preview.1` (or a given
  version). `Rustzor.Sdk` now carries `tools/Rustzor.Build` and a generated
  `Sdk/Version.props`, so its implicit `Rustzor.Components` reference always
  matches its own version. Fixed: an app on `Rustzor.Sdk` built as a library
  (the Razor SDK's `OutputType` won over the SDK's default).
- `scripts/package-smoke.sh` builds an app from the packed packages alone and
  runs it in headless Chrome; it passes.
- `Cargo.toml` takes RustNetRuntime from Vibe_Runtime pinned to commit
  `25cd43b` (the fixes above, pushed); `.cargo/config.toml` can point at a
  local checkout. Built from the pinned commit alone: same runtime.
- GitHub Actions: `eng/workflows/rustzor-ci.yml` (runtime, solution, pack,
  package smoke test) and `rustzor-publish.yml` (CI at the release version,
  then push to nuget.org with `NUGET_API_KEY`; tag `rustzor-v*` or manual
  with a dry run).
- Documentation: `README.md` and `README.id.md` with screenshots, and fifteen
  pages each in `docs/en` and `docs/id` (getting started, architecture,
  components, interop, UI kit, browser APIs, frameworks, integrations,
  networking, build modes, samples, AppGen, building from source,
  limitations). `CLAUDE.md` now has the real commands.

## 2026-10-11: API Playground, SignalR and gRPC-Web clients

- New library `Rustzor.Net.SignalR`: an ASP.NET Core SignalR client with the
  JSON hub protocol over WebSockets (negotiate, handshake, `SendAsync`,
  `InvokeAsync<T>`, `StreamAsync<T>`, typed `On<T1..T3>`, pings, automatic
  reconnect, a `Frame` event for logging).
- New library `Rustzor.Net.GrpcWeb`: gRPC-Web over fetch
  (`application/grpc-web+proto`) with unary and server-streaming calls,
  cancellation, trailers and `RpcException`, frames read as they stream in,
  and a small protobuf `ProtoWriter`/`ProtoReader` for hand-written messages.
- `samples/ApiPlayground`: an ASP.NET Core .NET 10 server (REST on
  `/api/books`, a raw WebSocket on `/ws`, a SignalR hub on `/hubs/chat`, the
  gRPC service `playground.Inventory` through `UseGrpcWeb`) that also serves
  the Rustzor client. The client has one workspace per protocol and a "wire"
  log of every request, response and frame. Every flow was driven in Chrome:
  REST 200/201/404, WebSocket echo and ticks, SignalR rooms, a result, a
  stream and a hub error, gRPC unary, NOT_FOUND, two streams and a cancel.
  Screenshots: `docs/images/sample-api-*.png`.
- RustNetRuntime fixes found by the playground (conformance 463 checks,
  cross-assembly fixture 8, `cargo test --workspace` 471 passing):
  - Overloads that differ only in generic arity across assemblies bound to
    the wrong one (`On<T>(string, Action<T>)` ran as `On(string, Action<object[]>)`).
  - `CancellationToken` and `CancellationTokenSource` had no members; now
    `Token`, `Cancel`, `IsCancellationRequested`, `CanBeCanceled`,
    `Register` (newest first, as .NET), `ThrowIfCancellationRequested` and
    `OperationCanceledException` (which `TaskCanceledException` derives from).
  - `Enumerable.AsEnumerable` and `Encoding.GetString(byte[], int, int)` added.

## 2026-10-11: decimal, Jack's add_package, and the first sample app

- Sample 1 of 13, `samples/Crm` (Nusantara CRM): overview with funnel, forecast
  and needs-attention list; deal board with drag and drop between stages;
  companies with detail pages (deals, people, activities); contacts; activity
  timeline grouped by due date; SQL reports with an ask-the-database box.
  Data lives in SQLite (`Rustzor.Data`) persisted in the browser. Checked with
  `tools/e2e/pages.mjs` (all 7 routes render, no console errors) and
  `probe.mjs` flows: drag a deal, change stage, add deal/company/contact/
  activity, tick activities, filter by kind, run, refuse and fail SQL; changes
  survive a reload. Screenshots: `docs/images/sample-crm*.png`.
- Sample 2 of 13, `samples/Pos` (Kedai Senja POS): café till with a product
  grid by category, drink options (size, hot or iced, sugar, extras), the
  open order drawn as a thermal-paper ticket, promo codes, PB1 10% tax,
  rounding to Rp 100, cash with tender buttons and change, QRIS, card with an
  EDC approval code, printable 58 mm receipt, order history with void and
  reprint, shift report (sales by hour, by method, best sellers, cash drawer
  count and close), menu editor with sold-out switch, F2 search and F9
  charge. Data in IndexedDB (`Rustzor.Data`). Every flow driven with
  `probe.mjs`; works at 400 px with a bottom order bar. Screenshots:
  `docs/images/sample-pos*.png`.
- Sample 4 of 13, `samples/Chat` (Serambi, Studio Lontar's team chat): each
  browser tab signs in as a person, and tabs talk through `BroadcastChannel`
  with messages kept in IndexedDB, so two tabs chat live with no server.
  Channels and direct messages with unread counts and a "new" line, threads,
  reactions, pins, edit and delete, image attachments, search, typing
  indicators across tabs, Markdown-lite with escaped HTML, @mentions, and
  three simulated teammates who answer when mentioned or messaged. Driven
  with two Playwright pages in one browser context. Screenshots:
  `docs/images/sample-chat*.png`.
- RustNetRuntime fixes found by the chat (conformance 460 checks, new
  `ActivatorChecks.cs` and `TextChecks.cs`):
  - `Activator.CreateInstance` of a framework collection skipped its native
    constructor, so a `Dictionary<,>` built by the JSON reader ignored writes.
  - Half of a surrogate pair vanished in `char.ToString()`,
    `StringBuilder.Append(char)`, `StringBuilder.Append(string)` and
    `string.Concat` over chars: every emoji was lost when text was rebuilt one
    char at a time. `char.ConvertFromUtf32`, `ConvertToUtf32`, `IsSurrogate`,
    `IsHighSurrogate`, `IsLowSurrogate` and `IsSurrogatePair` added.
  - A boxed `char` or `bool` printed as a number (`(object)'x'` was "120").
- Sample 3 of 13, `samples/Dashboard` (Arus, Java–Bali grid operations): a
  simulated power system ticking every 2 s, with merit-order dispatch,
  frequency, spinning reserve, renewables share and carbon intensity;
  24-hour stacked generation and mix charts through `Rustzor.Charts.ECharts`;
  a one-line diagram of the 500 kV backbone where dashes run with the flow
  and colour shows loading, with a region drill-down; a plant fleet table;
  demand against forecast, daily peaks and a week-by-hour heatmap; an alarm
  log with acknowledgement; and a "lose a unit" drill that trips a plant
  (the frequency dips to about 49.75 Hz and recovers within 30 s). Screenshots:
  `docs/images/sample-dashboard*.png`.
- RustNetRuntime fixes found by the dashboard (conformance now 456 checks,
  new `EnumChecks.cs`; `cargo test --workspace` 471 passing):
  - Enum arrays of six or more elements (initialised from an image blob by
    `RuntimeHelpers.InitializeArray`) came back all zeros, so
    `static readonly Fuel[] All = { ... }` held six copies of the first value.
  - A boxed enum or plain struct compared and hashed by reference
    (`object.Equals`, `GetHashCode`), so `HashSet<object>` held duplicates.
  - `Enum.CompareTo` was missing.
- `ElementReference.ScrollIntoView(block:)` takes "start", "center" or "end";
  `probe.mjs` has `FULL=0` for viewport-only screenshots.
- RustNetRuntime: `System.Decimal` (96-bit mantissa, .NET rounding, parse and
  format, `Math` overloads, LINQ `Sum`/`Average`), checked by conformance
  `DecimalChecks.cs` (453 checks on .NET, interpreted and JIT;
  `cargo test --workspace` 471 passing).
- Rustzor: `@bind` for `decimal`, `int?`, `double?`, `decimal?`;
  `Toasts.Warning`/`Toasts.Info`; failed async JS operations report the JS
  message alone (no `async:` prefix); `StatCard` sparkline uses the accent when
  there is no delta (it was red).
- RustzorAppGen: Jack has `rustzor.add_package` (project or package reference
  plus `_Imports.razor`). With real Azure gpt-5-mini Jack built a tip
  calculator on `decimal` and added a package on request; both ran.
- New `tools/e2e/pages.mjs <base> <outdir> routes...`: screenshot every route
  and fail on console errors.

## 2026-10-11: RustzorAppGen templates, and the bugs they found

- RustzorAppGen (`tools/RustzorAppGen`): Avalonia editor with explorer, editor,
  logs, status bar, settings in `app.config`, and Jack (Semantic Kernel tools
  over OpenAI, Azure OpenAI, Claude, Gemini, Ollama).
- 21 templates, each generated, built and opened in headless Chrome by
  `tools/RustzorAppGen/scripts/test-templates.sh` (21 of 21 pass):
  - Game: arcade-breakout, space-dodger, physics-sandbox.
  - Science: lorenz-explorer, stats-lab, periodic-table.
  - Work: kanban-board (IndexedDB, drag and drop), invoice-maker (live paper
    preview, print, CSV, history), crm-lite (contacts, pipeline, follow-ups).
  - Industry: machine-monitor (live telemetry, OEE, alarms), warehouse-inventory
    (SQLite, movements, SQL console).
  - Education: quiz-master (timed, streaks), math-flashcards (Leitner boxes,
    mastery map).
  - Simulator: epidemic-sir (SEIR with RK4), solar-system (Kepler orbits).
  - Tools: markdown-notes, unit-converter, pomodoro-timer.
  - AI: ai-chat (OpenAI, Azure, Claude, Ollama, Chrome built-in, offline demo);
    checked against real Azure OpenAI gpt-5-mini, streaming and Markdown.
  - Data: sales-dashboard (filters, period comparison, CSV import/export).
  - blank.
  Interactive flows of each were driven with `tools/e2e/probe.mjs` (now has
  `drag` and `eval` steps).
- More Rustzor fixes: `ElementReference.FocusAsync()`; `GameView` re-fits its
  canvas when the layout changes (it stretched); error logs print the stack.
- More RustNetRuntime fixes (conformance 446 checks, cross-assembly 7, a new GC
  stress test, `cargo test --workspace` 465 passing):
  - Garbage collection: `newobj` collected after popping the constructor's
    arguments, so `new Tag("t" + i)` could lose its string; a native's
    arguments and the results of managed callbacks it makes were unrooted.
    `crates/rustclr-bcl/tests/gc_natives.rs` runs LINQ and constructors under a
    collector that runs constantly.
  - `System.Text.RegularExpressions`: a new .NET-compatible engine.
  - `Random(seed)` reproduces .NET's sequences; `new Random()` differs per run.
  - `string.Length`, `s[i]`, `Substring` and `StringBuilder[i]` no longer copy
    the whole string per call (a 90 KB JSON parse went from 62 s to 0.65 s).
  - `Exception.ToString()` includes the stack trace.
- Rustzor fixes:
  - `Json` deserializes `List<T>`, arrays, dictionaries, enums, nullables,
    `DateTimeOffset`, `Guid`, `TimeSpan`; a property the JSON has no usable
    value for keeps its initial value (lists used to come back null).
    Serializing stops with a clear error at 64 levels instead of overflowing.
    `Json.DeserializeDictionary<T>` added.
  - Library stylesheets load before the app's own, so `app.css` and
    `template.css` win over `Rustzor.UI` at equal specificity.
  - `@onclick:stopPropagation` works on an element with no `@onclick`.
  - AppGen: a project named like a generated type (`App`, `Home`) gets a
    `Site` suffix for its namespace; new `.cs` files use the project namespace.
- RustNetRuntime fixes (uncommitted; conformance 436 checks, cross-assembly
  fixture 6 checks and now compiled unoptimised, `cargo test --workspace`
  457 passing, no_std targets build):
  - `await` in a Debug build: a class state machine resumed with a pointer
    instead of itself, so every field read after the first real suspension
    was null. Every `dotnet build` app with async I/O hit this.
  - Interface dispatch onto an override in another assembly whose parameter
    is a library struct ran the base method (`IComponent.SetParametersAsync`
    on a page never reached the page's override).
  - `DateTimeOffset` (UTC and host offsets), `Guid.ToString("N"/"B"/"P")`,
    `Guid.TryParse`, `TimeSpan.Parse`, static fields `TimeSpan.Zero`,
    `DateTime.MinValue`, `Guid.Empty` and friends.
  - Reflection: `PropertyType`/`FieldType`/`ParameterType`/`ReturnType` keep
    framework generic arguments and array element types, `GetElementType`,
    `GetIndexParameters`, `Nullable.GetUnderlyingType`, `Array.CreateInstance`,
    `Array.SetValue/GetValue`, `Enum.ToObject`, non-generic `IList` and
    `IDictionary`, `Convert.ToInt32(object)` on a boxed enum.

## 2026-10-11: frameworks, interpreter performance, runtime fixes

- Four frameworks in `src/Frameworks`, all building with 0 warnings:
  - `Rustzor.Game`: ECS `World` (sparse-set component stores, systems),
    fixed-step `GameLoop`, `Input` (keyboard/pointer/gamepad in one bridge
    call per frame), `PhysicsWorld` (circles/boxes, impulses, friction,
    spatial hash, raycasts, triggers), `Camera2D`, `Particles`, `Tweens`,
    `Timers`, `Sfx`, `NetSession` (BroadcastChannel or WebSocket relay),
    and a `GameView` component.
  - `Rustzor.Graphics`: `Scene2D` (nodes, pan/zoom viewport, hit testing,
    selection handles, SVG and JSON export), `PixelOps` (AOT-friendly image
    filters), `Scene3D` + `Renderer3D` on WebGL 2 (primitives, OBJ loader,
    orbit camera, ray picking, Lambert/hemisphere lighting, grid).
  - `Rustzor.Data`: typed IndexedDB stores, SQLite (sql.js) with
    persistence, DuckDB WASM, CSV.
  - `Rustzor.AI`: OpenAI/Azure/Ollama-compatible and Claude chat with
    streaming, conversations, embeddings, `VectorStore`, `RagPipeline`,
    local inference (transformers.js, Chrome built-in model).
- Checked in Chrome with `tests/FrameworksSmoke`: game runs with physics and
  particles; 2D scene hit test and selection, 3D render and pick, pixel ops;
  IndexedDB/SQLite/DuckDB queries return the right rows; AI page against
  **real Azure OpenAI (gpt-5-mini)**: streaming chat, completion, and RAG with
  citation all succeed. Claude returns 400 for the test key because it is not
  scoped to a workspace (`ClaudeChat` now accepts a `workspaceId`).
- Interpreter performance (RustNetRuntime): flat offset table for branches,
  no `Arc` clone per instruction, `RowMap` (dense vectors) for every
  row-keyed token table, cached native bindings per method, pooled frame
  vectors, precomputed local defaults, reused struct constructor cells,
  arithmetic/compare fast paths, and `StringBuilder.Append` in place (it was
  quadratic). Calls ~2.7x faster, `List<T>` 2x, physics 2x, canvas command
  batches 35x; allocations in the physics benchmark 327k -> 4.9k.
  Remaining: per-instruction dispatch (~40 cycles) and struct-heavy code;
  physics with many bodies should move to an AOT-compiled array core.
- Runtime correctness fixes, each with a conformance check (fixture now 425
  checks) plus a new two-assembly fixture (`tests/fixtures/CrossAssembly`):
  generic constructions and generic method calls over the caller's type
  parameters, `typeof(T)`/`new T()` inside async state machines, interface
  dispatch across assemblies, exception subclasses losing `Message`,
  record-struct `ToString` in interpolation, `TickCount64`, `WebUtility`,
  `Array.Clone`, interpolated `StringBuilder.Append`, `string.Create`,
  `Convert.ToByte(s, base)`, `double.CompareTo`. `cargo test --workspace`:
  457 passing; no_std targets build; minimal tier threshold 253,700 bytes.

## 2026-10-11: UI and chart integrations

- Six integration libraries in `src/Integrations`:
  `Rustzor.Charts.ChartJs`, `Rustzor.Charts.ECharts`, `Rustzor.Charts.D3`,
  `Rustzor.UI.Bootstrap`, `Rustzor.UI.Tailwind`, `Rustzor.UI.Mui`.
  Each loads its library from a CDN at a pinned version on first use;
  `window.RustzorCdn` points them at a mirror for offline apps.
- Checked in Chrome with `tests/IntegrationsSmoke`: every chart kind renders,
  chart clicks reach C#, Bootstrap tabs/accordion/dropdown/pagination/modal/toasts
  work, Tailwind classes compile and bind, MUI text field/select/switch/tabs/
  card slots/app bar round-trip through C#.
- RustNetRuntime fixes found by this work (in `Vibe_Runtime/RustNetRuntime`,
  uncommitted, conformance fixture now 417 checks, `cargo test --workspace`
  456 passing, no_std targets still build):
  - Arrays, strings and the native collections now satisfy their interfaces
    for `is`/`as`/casts (`list is IEnumerable` was false).
  - `IEnumerable<T>.GetEnumerator()` on an array through the interface.
  - Non-generic `IDictionary` and `DictionaryEntry`.
  - Explicit-interface natives (`Dictionary.IDictionary.GetEnumerator`).
  - Classes deriving from `Dictionary`/`List` dispatch to the native base.
  - Values returned as `object` by `IEnumerator.Current`,
    `PropertyInfo.GetValue` and `FieldInfo.GetValue` are boxed, so
    `o is double` works.

## Earlier work (before this log)

- Phase 1 complete and verified in a browser: runtime on wasm32, Razor
  components with events, `@bind`, routing, forms, DI; `dotnet build`
  produces a runnable site through the Rustzor SDK.
- AOT tier: IL to WebAssembly compiler; output matches dotnet; about 37x
  faster than the interpreter on the benchmark (`tests/AotBench`).
- 27 `Rustzor.Browser.*` libraries compile.
- `Rustzor.UI` design system renders correctly (`tests/UiSmoke`).
