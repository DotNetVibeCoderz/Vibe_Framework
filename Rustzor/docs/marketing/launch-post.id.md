![Rustzor: aplikasi C# Razor di browser, ditenagai Rust dan WebAssembly](images/banner-launch-1536x1024.png)

# Rustzor 0.1.0-preview.4: debug C# langsung di browser, state tetap saat menyimpan, dan kode panas 35× lebih cepat

*Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.*

Rustzor membuat aplikasi web dengan cara yang sudah dikenal developer C#: komponen Razor, class biasa, `async`/`await`, LINQ, dependency injection. `dotnet build` mengubahnya menjadi situs statis, dan di browser assembly Anda berjalan di atas **RustNetRuntime**, runtime ECMA-335 yang ditulis dengan Rust dan dikompilasi ke WebAssembly. Tanpa Mono, tanpa runtime di server, dan tanpa perlu menulis JavaScript kecuali Anda mau.

Preview 4 berfokus pada keseharian membangun aplikasi: debugging, reload, dan kecepatan.

## Debug C# di browser, dari editor Anda

![Debug C# di browser](images/card-debugging-1024.png)

Pasang breakpoint di sebuah baris file `.razor` atau `.cs`, klik tombol di halaman, dan halaman berhenti di baris itu. Editor menampilkan call stack, local dan argumen, serta field komponen (`_count = 3`); Anda bisa step over, into dan out, lalu continue.

Tersedia di tiga editor:

- **VS Code**: extension Rustzor (0.2.0) menambahkan debugger `rustzor`. Tekan F5.
- **Visual Studio 2022 dan 2026**: extension Rustzor menambahkan *Debug › Debug Rustzor App in Browser*.
- **Rider dan IntelliJ IDEA**: plugin Rustzor tersambung ke debugger plugin gratis LSP4IJ.

Di balik ketiganya ada `rustzor dap`, server Debug Adapter Protocol: ia mem-build dan menyajikan aplikasi Anda, dan runtime di halaman berhenti di breakpoint Anda. Baris dan nama variabel diambil dari portable PDB yang memang sudah ditulis .NET SDK. Ini versi pertama: belum ada tombol pause, evaluasi ekspresi, maupun exception breakpoint.

## Simpan, build ulang, state tetap

![Hot reload yang mempertahankan state](images/card-hot-reload-1024.png)

`rustzor serve` sejak awal mem-build ulang dan me-reload halaman setiap kali Anda menyimpan. Sekarang halaman kembali seperti yang Anda tinggalkan: counter, form yang setengah terisi, daftar yang sudah ditambah, keranjang di service singleton, dan posisi scroll. Sebelum reload, field komponen dan service dicatat; sesudahnya, setiap komponen di tempat yang sama mendapatkannya kembali. Parameter tetap datang dari parent sesuai kode yang baru.

## Kompilasi ahead-of-time, langsung di memori runtime

![35× lebih cepat dengan AOT](images/card-aot-1024.png)

Build dengan `-p:RustzorAot=true` dan method yang bisa diterima compiler dikompilasi ke WebAssembly. Di preview 4 cakupannya jauh lebih luas dari sekadar kernel numerik: instance method, class dan struct Anda sendiri, array berisi struct, field static, string, `ref` local dan rekursi. Kode hasil kompilasi membaca dan menulis objek Anda di tempat runtime menyimpannya, tanpa menyalin apa pun.

Di benchmark bawaan Rustzor (`tests/AotBench`), program yang sama mencetak keluaran yang sama di .NET, secara interpreted, dan setelah dikompilasi AOT, dengan waktu sekitar **1.700 ms interpreted dan 50 ms terkompilasi**. Seberapa besar keuntungan sebuah aplikasi bergantung pada berapa banyak waktunya di method terkompilasi: kode yang merender komponen dan memanggil browser tetap di-interpret. Method yang tidak bisa dikompilasi tetap berjalan di interpreter persis seperti sebelumnya, jadi AOT hanya mengubah kecepatan, tidak pernah hasil.

## Dan masih ada lagi

- **Renderer WebGPU**: `Rustzor.Graphics` menggambar scene 3D dengan WebGPU bila browser mendukungnya, dan dengan WebGL 2 bila tidak, dengan hasil gambar yang sama.
- **Komponen**: `DataAnnotationsValidator`, `InputRadioGroup`, `InputFile`, `Virtualize`, `HeadContent`, section, `ErrorBoundary`, route constraint dan query parameter.
- **Class library**: `System.Text.Json`, `HttpClient` lewat `fetch`, data annotations, dan 48 kultur termasuk `id-ID`.
- **API browser**: setiap pustaka `Rustzor.Browser.*` kini punya uji di Chrome, dari Workers dan Push sampai WebXR, USB dan Bluetooth (API perangkat diuji dengan mock).
- **Diuji di setiap push**: CI di GitHub mem-build runtime dan solusinya lalu menjalankan ketiga belas aplikasi sampel di Chrome pada Linux.

## Apa yang bisa dibuat

Repositori berisi tiga belas aplikasi sampel, masing-masing dengan uji end-to-end-nya: CRM, ERP, kasir (POS), panggilan video, aplikasi desain, editor foto, peta banjir GIS, review desain CAD, asisten resepsionis berbasis AI, game 3D multiplayer gobak sodor, dan digital twin instalasi pengolahan air.

![Digital twin Bening](../images/sample-bening.png)

## Coba sekarang

```bash
dotnet tool install -g Rustzor.Cli --prerelease
rustzor new app Toko
cd Toko
rustzor serve
```

- Kode dan dokumentasi: https://github.com/DotNetVibeCoderz/Vibe_Framework/tree/main/Rustzor
- Paket: https://www.nuget.org/packages?q=Rustzor
- VS Code: cari **Rustzor** di panel Extensions
- Visual Studio: Extensions › Manage Extensions › **Rustzor**
- Rider dan IntelliJ IDEA: Settings › Plugins › **Rustzor** (bersama LSP4IJ)

Rustzor masih preview: API bisa berubah sebelum 1.0, dan [halaman batasan](../id/limitations.md) menjelaskan apa yang belum ada. Issue dan masukan sangat kami tunggu di GitHub.

*Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.*
