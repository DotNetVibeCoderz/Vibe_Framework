namespace Microsoft.AspNetCore.Components.WebAssembly.Http;

public enum BrowserRequestCache { Default, NoStore, Reload, NoCache, ForceCache, OnlyIfCached }

public enum BrowserRequestCredentials { Omit, SameOrigin, Include }

public enum BrowserRequestMode { SameOrigin, NoCors, Cors, Navigate }

/// <summary>The options of <c>fetch</c> on an <see cref="HttpRequestMessage"/>, with Blazor WebAssembly's names.</summary>
public static class WebAssemblyHttpRequestMessageExtensions
{
    private static readonly HttpRequestOptionsKey<IDictionary<string, object>> FetchOptions = new("WebAssemblyFetchOptions");

    public static HttpRequestMessage SetBrowserRequestCredentials(this HttpRequestMessage requestMessage, BrowserRequestCredentials requestCredentials) =>
        requestMessage.SetBrowserRequestOption("credentials", requestCredentials switch
        {
            BrowserRequestCredentials.Omit => "omit",
            BrowserRequestCredentials.SameOrigin => "same-origin",
            _ => "include",
        });

    public static HttpRequestMessage SetBrowserRequestCache(this HttpRequestMessage requestMessage, BrowserRequestCache requestCache) =>
        requestMessage.SetBrowserRequestOption("cache", requestCache switch
        {
            BrowserRequestCache.NoStore => "no-store",
            BrowserRequestCache.Reload => "reload",
            BrowserRequestCache.NoCache => "no-cache",
            BrowserRequestCache.ForceCache => "force-cache",
            BrowserRequestCache.OnlyIfCached => "only-if-cached",
            _ => "default",
        });

    public static HttpRequestMessage SetBrowserRequestMode(this HttpRequestMessage requestMessage, BrowserRequestMode requestMode) =>
        requestMessage.SetBrowserRequestOption("mode", requestMode switch
        {
            BrowserRequestMode.SameOrigin => "same-origin",
            BrowserRequestMode.NoCors => "no-cors",
            BrowserRequestMode.Navigate => "navigate",
            _ => "cors",
        });

    /// <summary>The hash the response has to have, such as <c>sha256-...</c>.</summary>
    public static HttpRequestMessage SetBrowserRequestIntegrity(this HttpRequestMessage requestMessage, string integrity) =>
        requestMessage.SetBrowserRequestOption("integrity", integrity);

    /// <summary>Any other member of <c>fetch</c>'s options, such as <c>priority</c>.</summary>
    public static HttpRequestMessage SetBrowserRequestOption(this HttpRequestMessage requestMessage, string name, object value)
    {
        ArgumentNullException.ThrowIfNull(requestMessage);
        if (!requestMessage.Options.TryGetValue(FetchOptions, out var options))
        {
            options = new Dictionary<string, object>(StringComparer.Ordinal);
            requestMessage.Options.Set(FetchOptions, options);
        }
        options[name] = value;
        return requestMessage;
    }

    /// <summary>Nothing to turn on here: a response is always read as it arrives.</summary>
    public static HttpRequestMessage SetBrowserResponseStreamingEnabled(this HttpRequestMessage requestMessage, bool streamingEnabled) => requestMessage;
}
