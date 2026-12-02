# Component, routing, dan form

`Rustzor.Components` adalah model component yang kompatibel dengan Blazor. Jika Anda sudah mengenal Blazor WebAssembly, Anda sudah mengenal hampir semuanya: sintaks `.razor` yang sama, base class yang sama, dan lifecycle yang sama. Halaman ini mencantumkan apa saja yang tersedia dan, sama rincinya, apa yang belum.

## Component

- `ComponentBase` dengan `OnInitialized(Async)`, `OnParametersSet(Async)`, `OnAfterRender(Async)`, `ShouldRender`, `StateHasChanged`, `InvokeAsync`, `SetParametersAsync`.
- `[Parameter]`, `[CascadingParameter]`, `[Parameter(CaptureUnmatchedValues = true)]`, `[EditorRequired]`, `[Inject]`.
- `RenderFragment` dan `RenderFragment<T>` (child content dan template), `@key`, `@ref` (`ElementReference` dan reference ke component).
- Event: `@onclick`, `@oninput`, `@onchange`, `@onkeydown`, `@onsubmit`, drag and drop, event pointer dan focus, dengan `:preventDefault` dan `:stopPropagation`. `EventCallback` dan `EventCallback<T>`.
- `@bind`, `@bind-Value`, `@bind:event`, dan `@bind:format` untuk `string`, `bool`, `int`, `long`, `double`, `decimal`, `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, `Guid`, enum, dan bentuk nullable-nya; array dari type tersebut untuk `<select multiple>`.
- `LayoutComponentBase` dan `@layout`, `DynamicComponent`.
- `CascadingValue<T>`: berdasarkan type atau `Name`. Nilai baru sampai ke setiap turunan yang memakainya, baik component di antaranya di-render ulang maupun tidak; `IsFixed` mematikannya. `builder.Services.AddCascadingValue(...)` menyediakan satu nilai untuk seluruh aplikasi.
- `ErrorBoundary`, dengan `ErrorContent`, `Recover()`, dan `MaximumErrorCount`: menangkap exception dari rendering, method lifecycle, event handler (juga setelah `await`), dan `DispatchExceptionAsync`.
- `Virtualize<T>`: me-render hanya baris yang terlihat dari daftar sepanjang apa pun, dari `Items` atau `ItemsProvider`, dengan `Placeholder`, `EmptyContent`, `ItemSize`, `OverscanCount`, `SpacerElement`, dan `RefreshDataAsync`.
- `SectionOutlet` dan `SectionContent`: sebuah halaman menaruh tombolnya di toolbar milik layout.
- `PageTitle`, dan `HeadContent` untuk elemen head lainnya. `HeadContent` memerlukan `builder.RootComponents.Add<HeadOutlet>("head::after")`.
- `MarkupString` untuk HTML yang tepercaya.
- `ElementReference.FocusAsync()`.

```razor
@page "/todo"

<input @bind="draft" @bind:event="oninput" @onkeydown="Key" placeholder="What needs doing?" />
<ul>
    @foreach (var item in items)
    {
        <li @key="item.Id" class="@(item.Done ? "done" : "")" @onclick="() => item.Done = !item.Done">@item.Text</li>
    }
</ul>

@code {
    private sealed class Item { public int Id; public string Text = ""; public bool Done; }
    private readonly List<Item> items = new();
    private string draft = "";

    private void Key(KeyboardEventArgs e)
    {
        if (e.Key != "Enter" || draft.Trim().Length == 0) return;
        items.Add(new Item { Id = items.Count + 1, Text = draft.Trim() });
        draft = "";
    }
}
```

## Hosting dan dependency injection

```csharp
var builder = RustzorHostBuilder.CreateDefault(args);
builder.Services.AddSingleton<Catalog>();
builder.Services.AddScoped<ICart, Cart>();
builder.Services.AddTransient(sp => new Clock(sp.GetRequiredService<Catalog>()));
builder.RootComponents.Add<App>("#app");
await builder.Build().RunAsync();
```

`AddSingleton`, `AddScoped`, dan `AddTransient` tersedia dalam bentuk generic, interface-ke-implementasi, dan factory; `AddSingleton` juga menerima instance. Component menerima service dengan `@inject` atau `[Inject]`. `NavigationManager` sudah didaftarkan untuk Anda.

## Routing

`Router`, `RouteView`, `LayoutView`, `NavLink` (dengan `NavLinkMatch`), dan `PageTitle` bekerja seperti di Blazor.

- Route template: literal, parameter `{id}`, opsional `{id?}`, dan catch-all `{*path}` / `{**path}`.
- Constraint: `int`, `long`, `double`, `float`, `decimal`, `bool`, `datetime`, `guid`, `alpha`, `min(n)`, `max(n)`, `range(a,b)`, `length(n)`, `length(a,b)`, `minlength(n)`, `maxlength(n)`, `required`, `file`, dan `nonfile`, yang bisa dirangkai seperti `{id:int:min(1)}`. Nilainya diterima dengan type-nya sendiri. Nama di luar daftar ini menjadi error saat startup. `regex` tidak didukung.
- `[SupplyParameterFromQuery]` pada property component mana pun, bukan hanya halaman: nilainya mengikuti alamat. `NavigationManager.GetUriWithQueryParameter(s)` membuat alamat berikutnya.
- `OnNavigateAsync` dan `Navigating` pada `Router`, serta `FocusOnNavigate` untuk pembaca layar.
- `NavigationManager`: `Uri`, `BaseUri`, `NavigateTo(uri, forceLoad, replace)`, `LocationChanged`, `ToAbsoluteUri`, `ToBaseRelativePath`, `Refresh`.
- Halaman dari assembly lain: `AdditionalAssemblies` pada `Router`.

Parameter yang tidak ada di URL baru kembali ke nilai default-nya.

Ketika router memakai ulang sebuah halaman untuk URL baru (`/companies/1` ke `/companies/2`), component-nya tidak dibuat ulang: gunakan `OnParametersSet(Async)` untuk memuat ulang data, sama seperti di Blazor.

## Form

`EditForm` (dengan `Model` atau `EditContext`, `OnSubmit`, `OnValidSubmit`, `OnInvalidSubmit`), `InputText` (dengan `Immediate`), `InputTextArea`, `InputNumber<T>`, `InputDate<T>` (tanggal, bulan, jam, atau keduanya), `InputCheckbox`, `InputSelect<T>` (dengan array sebagai `T`, beberapa pilihan bisa diambil), `InputRadioGroup<T>` dengan `InputRadio<T>`, `InputFile`, `DataAnnotationsValidator`, `ValidationSummary`, dan `ValidationMessage`.

```razor
@using System.ComponentModel.DataAnnotations

<EditForm Model="model" OnValidSubmit="Save">
    <DataAnnotationsValidator />
    <InputText @bind-Value="model.Email" />
    <ValidationMessage For="() => model.Email" />
    <InputNumber @bind-Value="model.Seats" />
    <ValidationMessage For="() => model.Seats" />
    <button>Simpan</button>
</EditForm>

@code {
    private readonly Signup model = new();

    private sealed class Signup
    {
        [Required, EmailAddress] public string? Email { get; set; }
        [Range(1, 8)] public int Seats { get; set; } = 1;
    }

    private void Save() { }
}
```

Sebuah input mendapat class `modified`, `valid`, dan `invalid`, serta `aria-invalid`. Teks yang tidak bisa di-parse tetap ada di kotaknya bersama sebuah pesan, dan form tidak valid sampai teks itu bisa di-parse.

Untuk aturan sendiri, gunakan `ValidationMessageStore` dengan `OnValidationRequested` seperti di Blazor, atau `EditContext.AddValidator` yang lebih singkat, yang mengembalikan pasangan (field, pesan) untuk setiap masalah; `ValidationMessage Field="Email"` menyebut field dengan namanya:

```csharp
context = new EditContext(model).AddValidator(_ => Problems());

IEnumerable<KeyValuePair<string, string>> Problems()
{
    if (model.Until < model.From) yield return new("Until", "Akhir lebih dulu daripada awal.");
}
```

`InputFile` memberi `IBrowserFile`. `OpenReadStream(maxAllowedSize)` membacanya dari browser sepotong demi sepotong, dan hanya secara asinkron; `RequestImageFileAsync` meminta browser mengecilkan gambar lebih dulu. File dari satu pilihan dilepas ketika pengguna memilih lagi.

## HTTP

`HttpClient` bekerja di atas `fetch`, dengan extension `System.Net.Http.Json`, response streaming, timeout, dan cancellation. Lihat [networking](networking.md#httpclient).

## Culture

Atur culture sebelum halaman pertama dirender, di `Program.cs`:

```csharp
using System.Globalization;

CultureInfo.CurrentCulture = new CultureInfo("id-ID");
```

```razor
@total.ToString("C0")                          @* Rp15.000 *@
@day.ToString("dddd, d MMMM yyyy")             @* Senin, 17 Agustus 2026 *@
@total.ToString("N0", CultureInfo.GetCultureInfo("en-US"))   @* 15,000 *@
```

Untuk mengikuti browser, berikan `navigator.language` (`JsObject.Eval("navigator.language").AsString()`). Jika pengguna mengganti bahasa, atur `CultureInfo.CurrentCulture` lalu render ulang. `CultureInfo`, `NumberFormatInfo`, dan `DateTimeFormatInfo` bisa di-clone lalu diubah seperti di .NET.

Teks untuk dibaca mesin harus meminta culture invariant, seperti di aplikasi .NET mana pun: `$"width:{w.ToString(CultureInfo.InvariantCulture)}px"`.

## Perbedaan dengan Blazor

- `ValidationMessage` tidak generic. Tulis `For="() => model.X"` tanpa `TValue`.
- `DataAnnotationsValidator` memeriksa property milik model itu sendiri, bukan milik objek di dalamnya, seperti Blazor sebelum .NET 10.
- `SectionContent` di-render di outlet-nya, sehingga `[CascadingParameter]` di dalamnya dicari dari sana.
- Culture aktif adalah invariant sampai aplikasi mengaturnya. `@bind` dan input form selalu memakai format milik browser, dan angka di dalam attribute ditulis dengan `.`.
- Tidak ada server: `FormName`, `Enhance`, dan render mode diterima atau diabaikan, sedangkan `AuthorizeView`, `CascadingAuthenticationState`, dan `NavigationLock` tidak ada.

Selengkapnya tentang cakupan runtime: [keterbatasan](limitations.md).
