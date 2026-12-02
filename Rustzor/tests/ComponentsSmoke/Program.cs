using ComponentsSmoke;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Rustzor.Components;

var builder = RustzorHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");
builder.Services.AddScoped(sp => new HttpClient { BaseAddress = new Uri(sp.GetRequiredService<NavigationManager>().BaseUri) });
builder.Services.AddCascadingValue("Company", _ => "Gravicode");
await builder.Build().RunAsync();
