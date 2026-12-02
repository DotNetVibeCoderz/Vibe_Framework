# Keterbatasan

Rustzor menjalankan IL Anda di RustNetRuntime, bukan di runtime milik Microsoft. Sebagian besar kode C# berjalan tanpa perubahan; halaman ini mendaftar yang tidak, agar Anda bisa merencanakan solusinya. Saat Anda menemukan sesuatu yang belum ada, pesan error-nya menyebutkannya dengan jelas: `no implementation for System.X::Method(...)`.

## Runtime

RustBCL, base class library-nya, mencakup apa yang paling sering dipakai aplikasi: string dan formatting (termasuk format angka dan tanggal untuk 48 culture), collection dan LINQ, `Task`, `async`/`await` dan cancellation, reflection (type, property, attribute, `Activator`), `decimal`, `DateTime`, `DateTimeOffset`, `TimeSpan`, `Guid`, `Random`, `Math`, regular expression, `StringBuilder`, `Encoding` (UTF-8 dan ASCII), `BitConverter`, `Convert` (termasuk base64), span, record, `HttpClient`, `System.Text.Json`, data annotations, expression tree, serta `Immutable*`, `Concurrent*`, dan `ObservableCollection`. Kelompok terakhir ini adalah assembly yang hanya ikut dikirim jika aplikasi memakainya.

Tidak tersedia:

- **File system dan process**: `System.IO.File`, `Directory`, `Process`. Gunakan `Rustzor.Browser.FileSystem` dan `Rustzor.Browser.Storage`.
- **Socket**: gunakan `HttpClient`, `WebSocketClient`, `Rustzor.Net.SignalR`, dan `Rustzor.Net.GrpcWeb`.
- **Sebagian `System.Text.Json`**: source generation (`JsonSerializerContext`, `JsonTypeInfo`) dan `ReferenceHandler.Preserve`. Selebihnya bekerja lewat reflection.
- **Thread**: browser hanya memberi halaman satu thread. `Task.Run` berjalan di thread itu; gunakan `Rustzor.Browser.Workers` untuk pekerjaan paralel di JavaScript.
- **Culture**: aplikasi mulai dengan culture invariant, bukan culture milik browser; [atur culture yang Anda inginkan](components.md#culture). Format dan nama untuk 48 culture sudah disertakan, semuanya dengan kalender Gregorian; nama lain memakai data bahasanya atau data invariant.
- **Regular expression**: semuanya didukung kecuali `RegexOptions.RightToLeft`.
- **Pengurutan menurut culture**: string diurutkan secara ordinal kecuali Anda memberi comparer.

Daftar resmi dari runtime, yang selalu diperbarui, ada di [Vibe_Runtime/RustNetRuntime/docs/limitations.md](https://github.com/DotNetVibeCoderz/Vibe_Runtime/blob/main/RustNetRuntime/docs/limitations.md).

## Model komponen

Lihat [perbedaan dengan Blazor](components.md#perbedaan-dengan-blazor).

## Tooling

- `rustzor serve` mem-build ulang dan me-reload seluruh halaman setiap kali Anda menyimpan, lalu mengembalikan field komponen dan service setelah reload (lihat [tooling](tooling.md)). State yang tidak berada di field berisi data sederhana (WebSocket yang terbuka, piksel kanvas, timer yang berjalan) dimulai dari awal.
- Debugging C# berjalan di halaman lewat `rustzor dap` ([debugging](debugging.md)), tanpa pause, evaluasi ekspresi, atau exception breakpoint; unhandled exception dicetak di console browser beserta managed stack trace-nya.

## Performa

Interpreter-nya cukup cepat untuk aplikasi bisnis, dashboard, dan game 2D pada 60 frame per detik, tetapi loop numerik yang padat berjalan beberapa kali lebih lambat dibandingkan di .NET. Untuk kasus seperti itu, [mode AOT](aot.md) mengompilasi method yang bisa diterimanya (angka, array, struct, objek, field static) ke WebAssembly.

Pemuatan pertama mengunduh sekitar 2,7 MB untuk runtime (sekitar 770 KB jika server mengompresinya) ditambah assembly Anda; keduanya di-cache setelahnya.
