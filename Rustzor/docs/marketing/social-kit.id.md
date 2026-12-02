# Paket media sosial (Bahasa Indonesia)

Teks siap unggah untuk peluncuran 0.1.0-preview.4. Setiap unggahan menyebut gambarnya (di [`images/`](images)). Tautan: https://github.com/DotNetVibeCoderz/Vibe_Framework/tree/main/Rustzor

Hashtag pilihan: #dotnet #csharp #webassembly #programmerindonesia #developerindonesia #opensource #webdev

---

## X (Twitter): utas peluncuran

**1/6** · gambar: `card-rilis-id-1024.png`
> Rustzor 0.1.0-preview.4 sudah rilis 🎉
> Bikin aplikasi web pakai C# dan komponen Razor, berjalan di RustNetRuntime: runtime .NET yang ditulis dengan Rust dan dikompilasi ke WebAssembly.
> Rilis ini: debugging di editor, hot reload yang menyimpan state, dan compiler AOT yang jauh lebih luas. 🧵

**2/6** · gambar: `card-debugging-1024.png`
> Pasang breakpoint di file .razor atau .cs, klik di halaman, dan halaman berhenti di baris itu. Stack, variabel dan field komponen tampil di editor, plus step over/into/out.
> Di VS Code, Visual Studio 2022/2026, Rider dan IntelliJ IDEA.

**3/6** · gambar: `card-hot-reload-1024.png`
> `rustzor serve` build ulang setiap kali Anda menyimpan, dan sekarang halaman kembali seperti semula: counter, form yang setengah diisi, daftar, keranjang di service, bahkan posisi scroll.

**4/6** · gambar: `card-aot-1024.png`
> AOT sekarang bisa mengompilasi instance method, class, struct, field static, string dan rekursi, langsung di memori runtime.
> Di benchmark kami: ~1.700 ms interpreted → ~50 ms terkompilasi, keluarannya sama persis dengan .NET.

**5/6** · gambar: `../images/sample-galasin.png`
> Juga baru: renderer WebGPU (WebGL 2 sebagai cadangan), DataAnnotationsValidator, Virtualize, InputFile, section, System.Text.Json, HttpClient lewat fetch, dan 48 kultur termasuk id-ID.
> 13 aplikasi sampel, semuanya diuji di Chrome setiap push. Ada game gobak sodor 3D multiplayer juga 😄

**6/6**
> Coba sekarang:
> dotnet tool install -g Rustzor.Cli --prerelease
> rustzor new app Toko && cd Toko && rustzor serve
> Masih preview, masukan sangat ditunggu 👇
> https://github.com/DotNetVibeCoderz/Vibe_Framework/tree/main/Rustzor
> #dotnet #csharp #programmerindonesia

---

## LinkedIn · gambar: `banner-launch-1536x1024.png`

> **Rustzor 0.1.0-preview.4: C# di browser, sekarang dengan debugger**
>
> Rustzor memungkinkan developer C# membuat aplikasi web dengan komponen Razor dan tool yang sudah biasa dipakai. Di browser, assembly Anda berjalan di RustNetRuntime, runtime ECMA-335 yang ditulis dengan Rust dan dikompilasi ke WebAssembly: tanpa Mono, tanpa runtime di server.
>
> Yang baru di preview 4:
> 🐞 **Debugging di editor.** Breakpoint di file .razor dan .cs menghentikan halaman; lihat stack, variabel dan field komponen; jalankan baris demi baris. Di VS Code, Visual Studio 2022/2026, Rider dan IntelliJ IDEA.
> 🔁 **Hot reload yang menyimpan state.** Simpan, dan halaman kembali lengkap dengan counter, form, daftar dan posisi scroll-nya.
> ⚡ **AOT yang lebih luas.** Class, struct, field static, string dan rekursi dikompilasi ke WebAssembly dan bekerja langsung di memori runtime. Di benchmark kami: sekitar 1.700 ms interpreted, 50 ms terkompilasi.
> 🧊 **WebGPU** untuk grafis 3D, dengan WebGL 2 sebagai cadangan.
>
> Tiga belas aplikasi sampel (CRM, ERP, kasir, panggilan video, editor foto, peta banjir GIS, viewer CAD, game multiplayer, digital twin instalasi air) menunjukkan apa yang bisa dibuat, dan semuanya diuji di Chrome setiap kali ada push.
>
> Ini masih preview: API bisa berubah, dan dokumentasinya jujur menyebut apa yang belum ada. Kalau Anda menulis C#, luangkan sepuluh menit:
> `dotnet tool install -g Rustzor.Cli --prerelease`
>
> https://github.com/DotNetVibeCoderz/Vibe_Framework/tree/main/Rustzor
>
> Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.
> #dotnet #csharp #webassembly #developerindonesia

---

## Facebook / grup komunitas (WhatsApp, Telegram, Discord) · gambar: `card-rilis-id-1024.png`

> Halo teman-teman developer! 👋
> Rustzor preview terbaru sudah rilis. Sekarang C# Anda bisa di-debug langsung di browser: pasang breakpoint di komponen Razor, klik di halaman, dan editor berhenti di sana lengkap dengan isi variabelnya. Bisa di VS Code, Visual Studio dan Rider.
> Plus: hot reload yang tidak menghapus state, compiler AOT yang lebih cepat, dan grafis WebGPU.
> Mulai: `dotnet tool install -g Rustzor.Cli --prerelease`
> Dokumentasi tersedia dalam Bahasa Indonesia 🇮🇩
> https://github.com/DotNetVibeCoderz/Vibe_Framework/tree/main/Rustzor

---

## Instagram

**Story** · gambar: `story-architecture-1024x1536.png`
> Teks stiker: "C# di browser, ditenagai Rust 🦀" · tautan ke repo GitHub

**Feed (carousel)** · gambar berurutan: `card-rilis-id-1024.png`, `card-debugging-1024.png`, `card-hot-reload-1024.png`, `card-aot-1024.png`
> Rustzor 0.1.0-preview.4 sudah rilis! Geser untuk lihat yang baru 👉
> 1️⃣ Debugging C# langsung di browser
> 2️⃣ Hot reload yang menyimpan state
> 3️⃣ AOT sampai 35× lebih cepat di benchmark kami
> Tautan di bio. Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.
> #dotnet #csharp #webassembly #programmerindonesia

---

## Unggahan singkat (untuk kanal apa pun)

- ⚡ C# dikompilasi ahead-of-time ke WebAssembly, langsung di memori runtime. ~1.700 ms → ~50 ms di benchmark kami. Rustzor preview 4. · `card-aot-1024.png`
- 🐞 Breakpoint di file .razor → halaman berhenti → editor menampilkan field komponen. Rustzor preview 4. · `card-debugging-1024.png`
- 🔁 Simpan. Build ulang. State tetap. `rustzor serve`. · `card-hot-reload-1024.png`
- 🧱 Runtime Rust, C# Anda, UI Razor, semua API browser. Satu perintah untuk mulai: `dotnet tool install -g Rustzor.Cli --prerelease` · `story-architecture-1024x1536.png`
