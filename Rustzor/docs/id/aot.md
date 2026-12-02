# Mode build: interpreted dan AOT

Rustzor punya dua mode build. Keduanya menghasilkan situs statis dan berjalan di runtime yang sama.

| | Interpreted (default) | AOT (`-p:RustzorAot=true`) |
| --- | --- | --- |
| Yang menjalankan kode Anda | IL interpreter milik RustNetRuntime | Method yang bisa diterima compiler AOT: WebAssembly hasil kompilasi. Sisanya: interpreter |
| Waktu build | Cepat | Ada tambahan langkah kompilasi (satu-dua detik) |
| Ukuran unduhan | `rustzor.wasm` + DLL Anda | Sama, ditambah `app.aot.wasm` yang kecil |
| Reflection, dispatch `dynamic`, seluruh BCL | Ya | Ya (method-method tersebut tetap di-interpret) |
| Paling cocok untuk | Aplikasi bisnis, form, dashboard, development | Game, simulasi, pengolahan gambar, matematika |

## Mengaktifkan AOT

```bash
dotnet build -p:RustzorAot=true
dotnet publish -c Release -p:RustzorAot=true
```

atau di file project:

```xml
<PropertyGroup>
  <RustzorAot>true</RustzorAot>
</PropertyGroup>
```

## Apa yang dikompilasi

Compiler AOT (`Rustzor.Build aot`) memeriksa setiap method di assembly Anda sendiri (bukan `Rustzor.*`, `System.*`, atau `Microsoft.*`). Sebuah method, static maupun instance, dikompilasi bila semua yang dilakukannya bisa diterjemahkan:

- **Tipe**: primitif (`bool`, `char`, tipe-tipe integer, `float`, `double`), enum, `string`, class dan struct Anda sendiri, serta array satu dimensi dari semua itu.
- **Kode**: aritmetika, perbandingan, konversi, percabangan, `switch`; elemen array, juga lewat `ref` (`ref var p = ref items[i]`, `a[i] += x`); field objek dan struct; field static; `new` untuk struct, dan `new T[n]` di luar loop; `string.Length`, `s[i]`, `==`, `string.IsNullOrEmpty`, `string.Empty` dan literal string; `Math` dan `MathF`; pemanggilan method lain yang terkompilasi, termasuk yang rekursif; `throw new ArgumentException("…")`, begitu juga dengan `InvalidOperationException` dan `NotSupportedException`.
- **Fault** menjadi exception yang sama dengan yang akan dilempar interpreter, dengan pesan yang sama: indeks di luar batas, null reference, pembagian dengan nol, overflow, rekursi yang terlalu dalam (`StackOverflowException`) dan `Math.Clamp` dengan `min > max`.

Yang ditolak, sehingga method tetap berjalan di interpreter:

- exception handler (`try`, `using`, `foreach` atas sebuah list), generic, boxing, lambda dan delegate, `object`, interface, cast `is`/`as`;
- membuat objek (`new Foo()` untuk class), string yang dirangkai (`+`, interpolasi), dan pemanggilan ke framework selain yang di atas;
- pemanggilan virtual yang bisa jatuh ke override, dan tipe yang base class-nya berasal dari assembly lain (misalnya `ComponentBase` milik komponen);
- struct yang punya field referensi, atau layout eksplisit;
- `new T[n]` di dalam loop (tidak ada koleksi sampah selama kode terkompilasi berjalan, jadi ia tidak boleh mengalokasi berulang-ulang).

Method yang memanggil method yang ditolak ikut ditolak. Karena method yang ditolak berjalan persis seperti sebelumnya, AOT hanya bisa mengubah kecepatan, tidak pernah hasil.

Build menulis `obj/<config>/net10.0/rustzor-aot/aot-report.txt`, berisi setiap method beserta statusnya (compiled atau interpreted) dan alasannya. Baca untuk melihat jalur panas mana yang memenuhi syarat; sering kali perubahan kecil sudah memindahkan sebuah loop ke kode terkompilasi: taruh pekerjaan numerik di method tersendiri, pakai array (atau simpan `T[]`), dan biarkan format serta logging di pemanggilnya.

```csharp
struct Particle { public double X, Y, Vx, Vy; public int Bounces; }

static class Physics
{
    public static double Gravity = 9.81;

    // Dikompilasi: struct dalam array, field static, ref local.
    public static void Step(Particle[] ps, double dt)
    {
        for (var i = 0; i < ps.Length; i++)
        {
            ref var p = ref ps[i];
            p.Vy -= Gravity * dt;
            p.X += p.Vx * dt;
            p.Y += p.Vy * dt;
            if (p.Y < 0) { p.Y = -p.Y; p.Vy = -p.Vy * 0.9; p.Bounces++; }
        }
    }
}
```

## Cara kerjanya

Kode terkompilasi bekerja di memori runtime itu sendiri: modul AOT mengimpor memori `rustzor.wasm`, sehingga elemen array, field objek dan field static dibaca dan ditulis di tempat runtime menyimpannya. Tidak ada yang disalin saat masuk maupun keluar, dan method yang melihat satu elemen dari array besar hanya membayar satu kali baca. Ini aman karena tidak ada yang berpindah selama kode terkompilasi berjalan: ia tidak pernah memanggil balik interpreter, jadi tidak ada koleksi sampah dan tidak ada tipe yang dimuat, dan setiap akses array diperiksa terhadap panjang array.

Kode terkompilasi tahu bagaimana runtime menata sebuah nilai di memori. `scripts/build-runtime.sh` menanyakannya ke runtime dan menulis jawabannya ke `aot-layout.txt` di sebelahnya; compiler membacanya dan mencantumkannya di manifest. Runtime dengan layout lain tidak memasang apa pun, dan aplikasi berjalan interpreted: modul yang basi hanya mengorbankan kecepatan, tidak pernah kebenaran.

Aritmetika `float` dibulatkan ke presisi tunggal setelah setiap operasi, seperti di .NET, dan konversi dari floating point ke integer bersifat saturasi (.NET 9 ke atas).

## Seberapa cepat

`tests/aot.sh` menjalankan `tests/AotBench` (kernel numerik, struct dalam array, objek, string, field static, rekursi dan fault) di .NET, secara interpreted dan terkompilasi AOT, dan gagal bila keluarannya berbeda. Di Node 24 pada mesin desktop:

| | Waktu |
| --- | --- |
| Interpreted | sekitar 1.700 ms |
| AOT | sekitar 50 ms |

Seberapa besar keuntungan sebuah aplikasi bergantung pada berapa banyak waktunya dihabiskan di method terkompilasi: kode yang merender komponen dan memanggil browser tetap di-interpret.

## Mode mana yang berjalan

Bila `boot.json` menyebut modul AOT, `rustzor.js` memuatnya setelah assembly; baris console saat start menyebut berapa method yang dipasang, dan `Rustzor.runtime.stats()` menghitung `aotCalls`. Untuk membandingkan, jalankan halaman dengan interpreter saja:

```js
start({ interpretOnly: true });
```
