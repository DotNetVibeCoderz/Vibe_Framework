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

Dengan plugin gratis **LSP4IJ**, yang bisa menjalankan server DAP apa pun:

1. Pasang CLI: `dotnet tool install -g Rustzor.Cli`.
2. Settings → Build, Execution, Deployment → Debugger → **Debug Adapter Protocol** → **+**. Beri nama Rustzor; **Command**: `rustzor dap`.
3. **Mappings**: pola nama file `*.razor` dan `*.cs`.
4. **Configuration**: parameter DAP dari [`tools/editors/jetbrains-dap/launch.json`](../../tools/editors/jetbrains-dap/launch.json), dengan `project` diisi folder aplikasi Anda.
5. Jalankan konfigurasi tersebut dengan Debug.

[`tools/editors/jetbrains-dap`](../../tools/editors/jetbrains-dap) berisi hal yang sama dalam bentuk template LSP4IJ (`template.json`, `launch.json`).

## Visual Studio

Visual Studio menjalankan server DAP lewat Debug Adapter Host-nya:

1. Pasang CLI: `dotnet tool install -g Rustzor.Cli`.
2. Salin [`tools/editors/visualstudio/launch.json`](../../tools/editors/visualstudio/launch.json); isi `$adapter` dengan path lengkap `rustzor.exe` (`%USERPROFILE%\.dotnet\tools\rustzor.exe`) dan `project` dengan aplikasi Anda.
3. View → Other Windows → Command Window: `DebugAdapterHost.Launch /LaunchJson:"C:\path\to\launch.json"`.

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

`node tools/e2e/debug.mjs` menjalankan `rustzor dap` seperti editor, terhadap `tests/HotReloadSmoke` di Chrome: breakpoint dipasang dan dipindah ke kode, berhenti saat klik, stack, field komponen, step ke baris berikutnya dengan nilai local, objek aplikasi dengan field bernama, breakpoint diubah saat halaman berjalan, dan continue. Kontribusi extension VS Code diperiksa di dalam VS Code oleh `tools/vscode-rustzor/test/suite.js`. Setup JetBrains dan Visual Studio ditulis dari manual kedua tool itu dan belum dijalankan di sini.
