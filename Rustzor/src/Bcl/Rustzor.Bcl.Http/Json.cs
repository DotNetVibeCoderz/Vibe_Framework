using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace System.Net.Http.Json;

/// <summary>A value sent as JSON; the web defaults (camelCase) unless told otherwise.</summary>
public sealed class JsonContent : HttpContent
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private readonly JsonSerializerOptions _options;
    private string? _text;

    private JsonContent(object? value, Type type, MediaTypeHeaderValue? mediaType, JsonSerializerOptions? options)
    {
        Value = value;
        ObjectType = type;
        _options = options ?? Web;
        Headers.ContentType = mediaType ?? new MediaTypeHeaderValue("application/json", "utf-8");
    }

    public Type ObjectType { get; }
    public object? Value { get; }

    public static JsonContent Create<T>(T inputValue, MediaTypeHeaderValue? mediaType = null, JsonSerializerOptions? options = null) => new(inputValue, typeof(T), mediaType, options);

    public static JsonContent Create(object? inputValue, Type inputType, MediaTypeHeaderValue? mediaType = null, JsonSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(inputType);
        return new JsonContent(inputValue, inputType, mediaType, options);
    }

    internal override string Text => _text ??= JsonSerializer.Serialize(Value, ObjectType, _options);

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
    {
        var bytes = Encoding.UTF8.GetBytes(Text);
        return stream.WriteAsync(bytes, 0, bytes.Length);
    }

    protected internal override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }
}

public static class HttpContentJsonExtensions
{
    internal static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public static Task<T?> ReadFromJsonAsync<T>(this HttpContent content, CancellationToken cancellationToken = default) => ReadFromJsonAsync<T>(content, null, cancellationToken);

    public static async Task<T?> ReadFromJsonAsync<T>(this HttpContent content, JsonSerializerOptions? options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        return JsonSerializer.Deserialize<T>(await content.ReadAsStringAsync(cancellationToken), options ?? Web);
    }

    public static Task<object?> ReadFromJsonAsync(this HttpContent content, Type type, CancellationToken cancellationToken = default) => ReadFromJsonAsync(content, type, null, cancellationToken);

    public static async Task<object?> ReadFromJsonAsync(this HttpContent content, Type type, JsonSerializerOptions? options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        return JsonSerializer.Deserialize(await content.ReadAsStringAsync(cancellationToken), type, options ?? Web);
    }

    public static IAsyncEnumerable<T?> ReadFromJsonAsAsyncEnumerable<T>(this HttpContent content, CancellationToken cancellationToken = default) => ReadFromJsonAsAsyncEnumerable<T>(content, null, cancellationToken);

    /// <summary>The whole array is read before the first item comes out.</summary>
    public static async IAsyncEnumerable<T?> ReadFromJsonAsAsyncEnumerable<T>(this HttpContent content, JsonSerializerOptions? options, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var item in await ReadFromJsonAsync<List<T>>(content, options, cancellationToken) ?? []) yield return item;
    }
}

public static class HttpClientJsonExtensions
{
    private static async Task<T?> Receive<T>(Task<HttpResponseMessage> sending, JsonSerializerOptions? options, CancellationToken cancellationToken)
    {
        using var response = await sending;
        return await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<T>(options, cancellationToken);
    }

    private static async Task<object?> Receive(Task<HttpResponseMessage> sending, Type type, JsonSerializerOptions? options, CancellationToken cancellationToken)
    {
        using var response = await sending;
        return await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync(type, options, cancellationToken);
    }

    public static Task<T?> GetFromJsonAsync<T>(this HttpClient client, string? requestUri, CancellationToken cancellationToken = default) => Receive<T>(client.GetAsync(requestUri, cancellationToken), null, cancellationToken);
    public static Task<T?> GetFromJsonAsync<T>(this HttpClient client, Uri? requestUri, CancellationToken cancellationToken = default) => Receive<T>(client.GetAsync(requestUri, cancellationToken), null, cancellationToken);
    public static Task<T?> GetFromJsonAsync<T>(this HttpClient client, string? requestUri, JsonSerializerOptions? options, CancellationToken cancellationToken = default) => Receive<T>(client.GetAsync(requestUri, cancellationToken), options, cancellationToken);
    public static Task<T?> GetFromJsonAsync<T>(this HttpClient client, Uri? requestUri, JsonSerializerOptions? options, CancellationToken cancellationToken = default) => Receive<T>(client.GetAsync(requestUri, cancellationToken), options, cancellationToken);
    public static Task<object?> GetFromJsonAsync(this HttpClient client, string? requestUri, Type type, CancellationToken cancellationToken = default) => Receive(client.GetAsync(requestUri, cancellationToken), type, null, cancellationToken);
    public static Task<object?> GetFromJsonAsync(this HttpClient client, string? requestUri, Type type, JsonSerializerOptions? options, CancellationToken cancellationToken = default) => Receive(client.GetAsync(requestUri, cancellationToken), type, options, cancellationToken);

    public static Task<T?> DeleteFromJsonAsync<T>(this HttpClient client, string? requestUri, CancellationToken cancellationToken = default) => Receive<T>(client.DeleteAsync(requestUri, cancellationToken), null, cancellationToken);
    public static Task<T?> DeleteFromJsonAsync<T>(this HttpClient client, Uri? requestUri, CancellationToken cancellationToken = default) => Receive<T>(client.DeleteAsync(requestUri, cancellationToken), null, cancellationToken);
    public static Task<T?> DeleteFromJsonAsync<T>(this HttpClient client, string? requestUri, JsonSerializerOptions? options, CancellationToken cancellationToken = default) => Receive<T>(client.DeleteAsync(requestUri, cancellationToken), options, cancellationToken);

    public static IAsyncEnumerable<T?> GetFromJsonAsAsyncEnumerable<T>(this HttpClient client, string? requestUri, CancellationToken cancellationToken = default) => GetFromJsonAsAsyncEnumerable<T>(client, requestUri, null, cancellationToken);

    public static async IAsyncEnumerable<T?> GetFromJsonAsAsyncEnumerable<T>(this HttpClient client, string? requestUri, JsonSerializerOptions? options, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var item in await client.GetFromJsonAsync<List<T>>(requestUri, options, cancellationToken) ?? []) yield return item;
    }

    public static Task<HttpResponseMessage> PostAsJsonAsync<T>(this HttpClient client, string? requestUri, T value, JsonSerializerOptions? options = null, CancellationToken cancellationToken = default) => client.PostAsync(requestUri, JsonContent.Create(value, null, options), cancellationToken);
    public static Task<HttpResponseMessage> PostAsJsonAsync<T>(this HttpClient client, Uri? requestUri, T value, JsonSerializerOptions? options = null, CancellationToken cancellationToken = default) => client.PostAsync(requestUri, JsonContent.Create(value, null, options), cancellationToken);
    public static Task<HttpResponseMessage> PostAsJsonAsync<T>(this HttpClient client, string? requestUri, T value, CancellationToken cancellationToken) => client.PostAsync(requestUri, JsonContent.Create(value), cancellationToken);
    public static Task<HttpResponseMessage> PostAsJsonAsync<T>(this HttpClient client, Uri? requestUri, T value, CancellationToken cancellationToken) => client.PostAsync(requestUri, JsonContent.Create(value), cancellationToken);

    public static Task<HttpResponseMessage> PutAsJsonAsync<T>(this HttpClient client, string? requestUri, T value, JsonSerializerOptions? options = null, CancellationToken cancellationToken = default) => client.PutAsync(requestUri, JsonContent.Create(value, null, options), cancellationToken);
    public static Task<HttpResponseMessage> PutAsJsonAsync<T>(this HttpClient client, Uri? requestUri, T value, JsonSerializerOptions? options = null, CancellationToken cancellationToken = default) => client.PutAsync(requestUri, JsonContent.Create(value, null, options), cancellationToken);
    public static Task<HttpResponseMessage> PutAsJsonAsync<T>(this HttpClient client, string? requestUri, T value, CancellationToken cancellationToken) => client.PutAsync(requestUri, JsonContent.Create(value), cancellationToken);
    public static Task<HttpResponseMessage> PutAsJsonAsync<T>(this HttpClient client, Uri? requestUri, T value, CancellationToken cancellationToken) => client.PutAsync(requestUri, JsonContent.Create(value), cancellationToken);

    public static Task<HttpResponseMessage> PatchAsJsonAsync<T>(this HttpClient client, string? requestUri, T value, JsonSerializerOptions? options = null, CancellationToken cancellationToken = default) => client.PatchAsync(requestUri, JsonContent.Create(value, null, options), cancellationToken);
    public static Task<HttpResponseMessage> PatchAsJsonAsync<T>(this HttpClient client, Uri? requestUri, T value, JsonSerializerOptions? options = null, CancellationToken cancellationToken = default) => client.PatchAsync(requestUri, JsonContent.Create(value, null, options), cancellationToken);
    public static Task<HttpResponseMessage> PatchAsJsonAsync<T>(this HttpClient client, string? requestUri, T value, CancellationToken cancellationToken) => client.PatchAsync(requestUri, JsonContent.Create(value), cancellationToken);
    public static Task<HttpResponseMessage> PatchAsJsonAsync<T>(this HttpClient client, Uri? requestUri, T value, CancellationToken cancellationToken) => client.PatchAsync(requestUri, JsonContent.Create(value), cancellationToken);
}
