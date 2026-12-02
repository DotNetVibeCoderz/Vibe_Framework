using HotReloadSmoke;
using Rustzor.Components;

var builder = RustzorHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.Services.AddSingleton<Basket>();
await builder.Build().RunAsync();

namespace HotReloadSmoke
{
    /// <summary>App state in a service: kept too.</summary>
    public sealed class Basket
    {
        public List<string> Items { get; } = new();
        public int Opened;
    }

    public sealed class Line
    {
        public string Name { get; set; } = "";
        public int Count { get; set; }
    }
}
