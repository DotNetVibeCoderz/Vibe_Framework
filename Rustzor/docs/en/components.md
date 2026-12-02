# Components, routing and forms

`Rustzor.Components` is a Blazor-compatible component model. If you know Blazor WebAssembly, you know almost all of it: the same `.razor` syntax, the same base classes and the same lifecycle. This page lists what is there and, as precisely, what is not.

## Components

- `ComponentBase` with `OnInitialized(Async)`, `OnParametersSet(Async)`, `OnAfterRender(Async)`, `ShouldRender`, `StateHasChanged`, `InvokeAsync`, `SetParametersAsync`.
- `[Parameter]`, `[CascadingParameter]`, `[Parameter(CaptureUnmatchedValues = true)]`, `[EditorRequired]`, `[Inject]`.
- `RenderFragment` and `RenderFragment<T>` (child content and templates), `@key`, `@ref` (`ElementReference` and component references).
- Events: `@onclick`, `@oninput`, `@onchange`, `@onkeydown`, `@onsubmit`, drag and drop, pointer and focus events, with `:preventDefault` and `:stopPropagation`. `EventCallback` and `EventCallback<T>`.
- `@bind`, `@bind-Value`, `@bind:event` and `@bind:format` for `string`, `bool`, `int`, `long`, `double`, `decimal`, `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, `Guid`, enums and their nullable forms; arrays of them for a `<select multiple>`.
- `LayoutComponentBase` and `@layout`, `DynamicComponent`.
- `CascadingValue<T>`: by type or by `Name`. A new value reaches every descendant that takes it, whether or not the components between re-render; `IsFixed` turns that off. `builder.Services.AddCascadingValue(...)` supplies one to the whole app.
- `ErrorBoundary`, with `ErrorContent`, `Recover()` and `MaximumErrorCount`: catches exceptions from rendering, lifecycle methods, event handlers (also after an `await`) and `DispatchExceptionAsync`.
- `Virtualize<T>`: renders the rows in sight of a list of any length, from `Items` or an `ItemsProvider`, with `Placeholder`, `EmptyContent`, `ItemSize`, `OverscanCount`, `SpacerElement` and `RefreshDataAsync`.
- `SectionOutlet` and `SectionContent`: a page puts its buttons in the layout's toolbar.
- `PageTitle`, and `HeadContent` for other elements of the head. `HeadContent` needs `builder.RootComponents.Add<HeadOutlet>("head::after")`.
- `MarkupString` for trusted HTML.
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

## Hosting and dependency injection

```csharp
var builder = RustzorHostBuilder.CreateDefault(args);
builder.Services.AddSingleton<Catalog>();
builder.Services.AddScoped<ICart, Cart>();
builder.Services.AddTransient(sp => new Clock(sp.GetRequiredService<Catalog>()));
builder.RootComponents.Add<App>("#app");
await builder.Build().RunAsync();
```

`AddSingleton`, `AddScoped` and `AddTransient` come in generic, interface-to-implementation and factory forms; `AddSingleton` also takes an instance. Components receive services with `@inject` or `[Inject]`. `NavigationManager` is registered for you.

## Routing

`Router`, `RouteView`, `LayoutView`, `NavLink` (with `NavLinkMatch`) and `PageTitle` work as in Blazor.

- Route templates: literals, parameters `{id}`, optional `{id?}` and catch-all `{*path}` / `{**path}`.
- Constraints: `int`, `long`, `double`, `float`, `decimal`, `bool`, `datetime`, `guid`, `alpha`, `min(n)`, `max(n)`, `range(a,b)`, `length(n)`, `length(a,b)`, `minlength(n)`, `maxlength(n)`, `required`, `file` and `nonfile`, chained as in `{id:int:min(1)}`. The value arrives with its own type. A name that is not one of these is an error at startup. `regex` is not supported.
- `[SupplyParameterFromQuery]` on a property of any component, not only a page: it follows the address. `NavigationManager.GetUriWithQueryParameter(s)` makes the next one.
- `OnNavigateAsync` and `Navigating` on the `Router`, and `FocusOnNavigate` for screen readers.
- `NavigationManager`: `Uri`, `BaseUri`, `NavigateTo(uri, forceLoad, replace)`, `LocationChanged`, `ToAbsoluteUri`, `ToBaseRelativePath`, `Refresh`.
- Pages from other assemblies: `AdditionalAssemblies` on the `Router`.

A parameter that the new URL does not have goes back to its default.

When the router reuses a page for a new URL (`/companies/1` to `/companies/2`), the component is not recreated: use `OnParametersSet(Async)` to reload, as in Blazor.

## Forms

`EditForm` (with `Model` or `EditContext`, `OnSubmit`, `OnValidSubmit`, `OnInvalidSubmit`), `InputText` (with `Immediate`), `InputTextArea`, `InputNumber<T>`, `InputDate<T>` (dates, months, times, or both), `InputCheckbox`, `InputSelect<T>` (with an array as `T` it takes several), `InputRadioGroup<T>` with `InputRadio<T>`, `InputFile`, `DataAnnotationsValidator`, `ValidationSummary` and `ValidationMessage`.

```razor
@using System.ComponentModel.DataAnnotations

<EditForm Model="model" OnValidSubmit="Save">
    <DataAnnotationsValidator />
    <InputText @bind-Value="model.Email" />
    <ValidationMessage For="() => model.Email" />
    <InputNumber @bind-Value="model.Seats" />
    <ValidationMessage For="() => model.Seats" />
    <button>Save</button>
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

An input gets the classes `modified`, `valid` and `invalid`, and `aria-invalid`. What cannot be parsed stays in the box with a message, and the form is invalid until it can.

For rules of your own, use a `ValidationMessageStore` with `OnValidationRequested` as in Blazor, or the shorter `EditContext.AddValidator`, which returns a (field, message) pair for every problem; `ValidationMessage Field="Email"` names a field by its name:

```csharp
context = new EditContext(model).AddValidator(_ => Problems());

IEnumerable<KeyValuePair<string, string>> Problems()
{
    if (model.Until < model.From) yield return new("Until", "The end is before the start.");
}
```

`InputFile` gives `IBrowserFile`s. `OpenReadStream(maxAllowedSize)` reads one from the browser in pieces, and only asynchronously; `RequestImageFileAsync` lets the browser scale an image first. The files of a choice are released when the user makes another.

## HTTP

`HttpClient` works over `fetch`, with the `System.Net.Http.Json` extensions, streaming responses, timeouts and cancellation. See [networking](networking.md#httpclient).

## Cultures

Set the culture before the first page renders, in `Program.cs`:

```csharp
using System.Globalization;

CultureInfo.CurrentCulture = new CultureInfo("id-ID");
```

```razor
@total.ToString("C0")                          @* Rp15.000 *@
@day.ToString("dddd, d MMMM yyyy")             @* Senin, 17 Agustus 2026 *@
@total.ToString("N0", CultureInfo.GetCultureInfo("en-US"))   @* 15,000 *@
```

To follow the browser, pass `navigator.language` (`JsObject.Eval("navigator.language").AsString()`). When the person changes the language, set `CultureInfo.CurrentCulture` and render again. `CultureInfo`, `NumberFormatInfo` and `DateTimeFormatInfo` can be cloned and changed as in .NET.

Text meant for a machine has to ask for the invariant culture, as in any .NET app: `$"width:{w.ToString(CultureInfo.InvariantCulture)}px"`.

## Differences from Blazor

- `ValidationMessage` is not generic. Write `For="() => model.X"` and leave out `TValue`.
- `DataAnnotationsValidator` checks the model's own properties, not those of objects in them, as in Blazor before .NET 10.
- `SectionContent` is rendered at its outlet, so a `[CascadingParameter]` in it looks up from there.
- The current culture is the invariant one until the app sets another. `@bind` and the form inputs always use the browser's own format, and numbers in attributes are written with a `.`.
- There is no server: `FormName`, `Enhance` and render modes are accepted or ignored, and `AuthorizeView`, `CascadingAuthenticationState` and `NavigationLock` do not exist.

More about runtime coverage: [limitations](limitations.md).
