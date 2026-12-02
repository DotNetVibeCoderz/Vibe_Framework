# Debugging C# di browser

Breakpoint di file `.razor` dan `.cs` menghentikan aplikasi di halaman; editor menampilkan stack, local dan argumen, serta field komponen dan objek Anda sendiri; Anda bisa step over, into dan out per baris, lalu continue.

```
editor ──DAP (stdin/stdout)──> rustzor dap ──HTTP──> halaman (rustzor.wasm)
```

`rustzor dap` adalah server [Debug Adapter Protocol](https://microsoft.github.io/debug-adapter-protocol/). Perintah `launch`-nya mem-build aplikasi dalam mode Debug, menyajikannya seperti `rustzor serve` (rebuild saat menyimpan, dan state tetap saat reload), lalu membukanya di browser. Saat halaman dimuat, debugger runtime dipasang dengan breakpoint yang Anda set. Baris diubah menjadi offset IL, dan offset IL kembali menjadi baris, dari portable PDB yang ditulis .NET SDK di sebelah assembly Anda; file Razor juga bisa karena kode hasil generate membawa directive `#line` kembali ke file `.razor`.

Saat runtime mencapai breakpoint, halaman menunggu: runtime bertanya ke development server apa langkah berikutnya lewat request sinkron, yang ditahan server sampai Anda continue atau step. Halaman tidak merespons selama berhenti, sama seperti aplikasi yang dihentikan debugger native.

## VS Code

[Extension Rustzor](tooling.md#visual-studio-code) menyediakan debugger `rustzor`. Tekan F5 di aplikasi Rustzor, atau tambahkan ke `.vscode/launch.json`:

```json
{
  "type": "rustzor",
  "request": "launch",
  "name": "Rustzor: debug in the browser",
  "project": "${workspaceFolder}"
}
```

| Opsi | Default | |
| --- | --- | --- |
| `project` | proyek dari file yang terbuka | `.csproj` aplikasi atau foldernya |
| `port` | `5080` (`rustzor.port`) | port development server |
| `openBrowser` | `true` | buka aplikasi di browser default |
| `stopOnEntry` | `false` | berhenti di baris pertama `Main` |

Extension menjalankan `rustzor` dari `PATH`, atau dari setting `rustzor.cliPath`.

## JetBrains Rider dan IntelliJ IDEA

Plugin **Rustzor** (`tools/jetbrains-rustzor`) menambahkan server Rustzor ke dukungan Debug Adapter Protocol milik plugin gratis **LSP4IJ**, untuk Rider 2024.2 ke atas dan IDE JetBrains lainnya:

1. Pasang CLI: `dotnet tool install -g Rustzor.Cli --prerelease`.
2. Pasang **LSP4IJ** dan plugin **Rustzor** (Settings › Plugins; atau *Install Plugin from Disk* dengan `rustzor-jetbrains-<versi>.zip`).
3. Run › Edit Configurations › **+** › **Debug Adapter Protocol**; sebagai server pilih **Rustzor (C# in the browser)**. Launch configuration-nya dimulai sebagai `{"type":"rustzor","request":"launch","project":"${workspaceFolder}","port":5080,"openBrowser":true}`.
4. Pasang breakpoint di file `.razor` dan `.cs` lalu debug konfigurasi itu.

Plugin menjalankan `rustzor dap` lewat stdin dan stdout (global tool, `rustzor` di `PATH`, atau `RUSTZOR_PATH`), memberi tahu LSP4IJ bahwa server langsung siap (tidak ada port atau baris log yang ditunggu), dan meneruskan launch configuration dengan `${workspaceFolder}` sudah terisi.

Build dengan `gradle buildPlugin` di `tools/jetbrains-rustzor` (Gradle 9, JDK 21); `gradle test` memeriksa command line dan parameter peluncuran, dan `gradle verifyPlugin` menjalankan plugin verifier JetBrains: kompatibel dengan Rider 2026.3 dan IntelliJ IDEA 2025.3 (dengan catatan bahwa LSP4IJ menandai DAP API-nya experimental). Di lingkungan uji headless IntelliJ, LSP4IJ menjalankan `rustzor dap` dari plugin dan menyelesaikan handshake `initialize`; sesi utuh tidak berjalan di sana, karena LSP4IJ menyambung di bawah progress modal pada thread yang dipegang uji itu sendiri. Sesi sampai breakpoint belum dijalankan di Rider atau IntelliJ IDEA di sini.

## Visual Studio

Extension **Rustzor** untuk Visual Studio 2022 dan 2026 (`tools/visualstudio-rustzor`) menambahkan **Debug › Debug Rustzor App in Browser**:

1. Pasang CLI: `dotnet tool install -g Rustzor.Cli --prerelease`.
2. Pasang extension-nya: Extensions › Manage Extensions, cari **Rustzor** ([`GravicodeStudios.rustzor-visualstudio`](https://marketplace.visualstudio.com/items?itemName=GravicodeStudios.rustzor-visualstudio)), atau klik dua kali `Rustzor.VisualStudio.vsix`.
3. Buka proyek atau folder aplikasi, pasang breakpoint di file `.razor` dan `.cs`, lalu pilih **Debug › Debug Rustzor App in Browser**.

Perintah itu menulis launch.json untuk startup project (atau proyek dokumen yang aktif, atau folder yang terbuka) dan menjalankan `rustzor dap` lewat Debug Adapter Host Visual Studio (`DebugAdapterHost.Launch`). Di Command Window ia menerima opsi: `Rustzor.DebugInBrowser /port:5081 /project:"C:\app\App.csproj" /noBrowser`. Ia menemukan `rustzor` sebagai global tool, di `PATH`, atau di `RUSTZOR_PATH` (sebuah `.exe`, atau `.dll` CLI).

Tanpa extension, Debug Adapter Host juga bisa menjalankannya dari launch.json: salin [`tools/editors/visualstudio/launch.json`](../../tools/editors/visualstudio/launch.json), isi `$adapter` dan `project`, lalu jalankan `DebugAdapterHost.Launch /LaunchJson:"C:\path\to\launch.json"` di Command Window.

Build extension-nya dengan MSBuild Visual Studio: `msbuild tools/visualstudio-rustzor -restore -p:Configuration=Release`. `tools/visualstudio-rustzor/test/Test-Extension.ps1 [-Version 2022|18]` memeriksanya di Visual Studio sendiri, di hive tersendiri: memasang VSIX, membuka `tests/HotReloadSmoke`, memasang breakpoint di App.razor lewat DTE, menjalankan perintahnya, mengklik tombol di Chrome, lalu memeriksa Visual Studio berhenti di baris dalam `App.Buy` dengan field komponen (`_count` = 3), kemudian continue dan klik selesai. Lulus di Visual Studio 2022 17.14 dan 2026 18.10.

## Yang terlihat

- **Stack**: method Anda beserta file dan barisnya; frame framework ditampilkan tanpa sumber.
- **Locals**: argumen (dengan `this`), dan local yang dinamai PDB; variabel sementara compiler tidak ditampilkan.
- **Nilai**: angka, `bool`, `char`, string, `null`; array dan objek bisa dibuka sampai tiga tingkat dan 100 anak. Field tipe Anda sendiri bernama, field base class dari assembly Anda lebih dulu; field `ComponentBase` milik komponen tidak ditampilkan. Objek tipe library (`List<T>`, `Dictionary`) menampilkan field internalnya menurut posisi.
- **Stepping** per baris, dan hanya di kode Anda (*Just My Code*): step yang keluar dari kode Anda berlanjut sampai kembali ke dalamnya.

## Batasan

| | |
| --- | --- |
| Tidak ada pause | halaman yang berjalan tidak bisa diinterupsi; pasang breakpoint di tempat ia harus berhenti |
| Tidak ada ekspresi | watch window dan debug console tidak mengevaluasi; panel Variables berisi nilainya |
| Tidak ada exception breakpoint | unhandled exception dicetak di console dengan managed stack-nya, seperti tanpa debugger |
| Hanya interpreted | method yang dikompilasi [mode AOT](aot.md) tidak berhenti; debug build Debug, yang tidak memakai AOT |
| Satu halaman | halaman yang terakhir dimuat setelah `launch` yang di-debug |
| Breakpoint yang diset saat berjalan | sampai ke halaman dalam sesaat lewat event stream server |

`node tools/e2e/debug.mjs` menjalankan `rustzor dap` seperti editor, terhadap `tests/HotReloadSmoke` di Chrome: breakpoint dipasang dan dipindah ke kode, berhenti saat klik, stack, field komponen, step ke baris berikutnya dengan nilai local, objek aplikasi dengan field bernama, breakpoint diubah saat halaman berjalan, dan continue. Kontribusi extension VS Code diperiksa di dalam VS Code oleh `tools/vscode-rustzor/test/suite.js`, dan extension Visual Studio oleh `Test-Extension.ps1` di atas. `RUSTZOR_DAP_LOG=<file>` membuat `rustzor dap` menulis setiap pesan dua arah ke sebuah file, untuk saat editor dan adapter tidak sepakat.
