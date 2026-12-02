# Rustzor marketing kit · Paket materi pemasaran Rustzor

Material for announcing **Rustzor 0.1.0-preview.4** and introducing the product: a launch article, a fact sheet, social posts and images. English and Bahasa Indonesia.

Materi untuk mengumumkan **Rustzor 0.1.0-preview.4** dan memperkenalkan produknya: artikel peluncuran, lembar fakta, unggahan media sosial dan gambar. Dalam Bahasa Inggris dan Bahasa Indonesia.

> Built by Gravicode Studios, led by Kang Fadhil. · Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.

## Contents · Isi

| File | What · Isi |
| --- | --- |
| [launch-post.en.md](launch-post.en.md) | Launch article for a blog, dev.to or Medium |
| [launch-post.id.md](launch-post.id.md) | Artikel peluncuran untuk blog, dev.to atau Medium |
| [fact-sheet.md](fact-sheet.md) | One-page facts for press and partners, in both languages · Lembar fakta satu halaman, dua bahasa |
| [social-kit.en.md](social-kit.en.md) | Posts for X, LinkedIn, Facebook, Reddit and Discord, with the image to use for each |
| [social-kit.id.md](social-kit.id.md) | Unggahan untuk X, LinkedIn, Facebook, Instagram dan grup komunitas, dengan gambar untuk masing-masing |

## Images · Gambar

Generated for this kit (GPT Image, then checked by eye for wrong text). Brand colours: burnt orange `#f74c00` on charcoal `#0f1115`.

Dibuat untuk paket ini (GPT Image, lalu diperiksa satu per satu agar tidak ada teks yang salah). Warna merek: oranye `#f74c00` di atas arang `#0f1115`.

| Image · Gambar | Size · Ukuran | Use · Untuk |
| --- | --- | --- |
| ![](images/banner-launch-1536x1024.png) `images/banner-launch-1536x1024.png` | 1536 × 1024 | Article header, LinkedIn, Facebook, X · Header artikel, LinkedIn, Facebook, X |
| ![](images/card-aot-1024.png) `images/card-aot-1024.png` | 1024 × 1024 | The AOT speed-up · Percepatan AOT |
| ![](images/card-debugging-1024.png) `images/card-debugging-1024.png` | 1024 × 1024 | Debugging in VS Code, Visual Studio and Rider |
| ![](images/card-hot-reload-1024.png) `images/card-hot-reload-1024.png` | 1024 × 1024 | Hot reload that keeps state · Hot reload yang mempertahankan state |
| ![](images/card-rilis-id-1024.png) `images/card-rilis-id-1024.png` | 1024 × 1024 | Indonesian release card · Kartu rilis berbahasa Indonesia |
| ![](images/story-architecture-1024x1536.png) `images/story-architecture-1024x1536.png` | 1024 × 1536 | Instagram/WhatsApp story: the layers and the install command · Story: lapisan dan perintah instalasi |

Real screenshots of the sample apps are in [`../images`](../images) (for example `sample-bening.png`, `sample-tilik.png`, `sample-kamargelap.png`, `sample-galasin.png`); use them where a post shows what people can build.

Tangkapan layar asli aplikasi sampel ada di [`../images`](../images) (misalnya `sample-bening.png`, `sample-tilik.png`, `sample-kamargelap.png`, `sample-galasin.png`); pakai untuk unggahan yang menunjukkan apa yang bisa dibuat.

## Facts to keep straight · Fakta yang harus tepat

Every number here is measured and recorded in [`Progress.md`](../../Progress.md); do not round them up or add ones that are not there.

Setiap angka di sini terukur dan tercatat di [`Progress.md`](../../Progress.md); jangan dibulatkan ke atas dan jangan menambah angka yang tidak ada di sana.

- It is a **preview**: APIs may change before 1.0. · Masih **preview**: API bisa berubah sebelum 1.0.
- AOT: the benchmark (`tests/AotBench`) runs in about 1,700 ms interpreted and 50 ms compiled, on Node on a desktop machine. Apps gain as much as their time is in compiled methods. · Benchmark `tests/AotBench`: sekitar 1.700 ms interpreted dan 50 ms terkompilasi, di Node pada mesin desktop. Keuntungan aplikasi tergantung seberapa banyak waktunya di method yang terkompilasi.
- Runtime: about 2.7 MB, about 770 KB compressed. · Runtime: sekitar 2,7 MB, sekitar 770 KB terkompresi.
- Debugging has no pause, no expression evaluation and no exception breakpoints yet. · Debugging belum punya pause, evaluasi ekspresi dan exception breakpoint.
- Rustzor is not Microsoft's Blazor: it runs Razor components on its own runtime. Say "Razor components", not "Blazor". · Rustzor bukan Blazor buatan Microsoft: ia menjalankan komponen Razor di runtime-nya sendiri. Sebut "komponen Razor", bukan "Blazor".
