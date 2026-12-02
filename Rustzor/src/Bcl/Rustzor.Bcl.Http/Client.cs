using System.Net.Http.Headers;
using Rustzor.Interop;

namespace System.Net
{
    [Flags]
    public enum DecompressionMethods
    {
        None = 0,
        GZip = 1,
        Deflate = 2,
        Brotli = 4,
        All = ~None,
    }
}

namespace System.Net.Http
{
    public abstract class HttpMessageHandler : IDisposable
    {
        protected internal abstract Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken);

        protected internal virtual HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new NotSupportedException($"The synchronous method is not supported by '{GetType()}'. Use 'SendAsync' instead.");

        protected virtual void Dispose(bool disposing)
        {
        }

        public void Dispose() => Dispose(true);
    }

    public abstract class DelegatingHandler : HttpMessageHandler
    {
        protected DelegatingHandler()
        {
        }

        protected DelegatingHandler(HttpMessageHandler innerHandler) => InnerHandler = innerHandler;

        public HttpMessageHandler? InnerHandler { get; set; }

        private HttpMessageHandler Inner => InnerHandler ?? throw new InvalidOperationException("The inner handler has not been assigned.");

        protected internal override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Inner.SendAsync(request, cancellationToken);
        protected internal override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) => Inner.Send(request, cancellationToken);

        protected override void Dispose(bool disposing) => InnerHandler?.Dispose();
    }

    /// <summary>
    /// Sends requests with the browser's <c>fetch</c>. Redirects, cookies,
    /// decompression and certificates are the browser's, so the properties for
    /// them are kept but have no effect.
    /// </summary>
    public class HttpClientHandler : HttpMessageHandler
    {
        /// <summary>The option the browser settings of a request are under, as on .NET WebAssembly.</summary>
        private const string FetchOptions = "WebAssemblyFetchOptions";

        private static int _next;

        public bool AllowAutoRedirect { get; set; } = true;
        public int MaxAutomaticRedirections { get; set; } = 50;
        public bool UseCookies { get; set; } = true;
        public bool UseDefaultCredentials { get; set; }
        public bool UseProxy { get; set; }
        public bool PreAuthenticate { get; set; }
        public int MaxConnectionsPerServer { get; set; } = int.MaxValue;
        public DecompressionMethods AutomaticDecompression { get; set; }
        public virtual bool SupportsAutomaticDecompression => false;
        public virtual bool SupportsProxy => false;
        public virtual bool SupportsRedirectConfiguration => true;

        protected internal override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            cancellationToken.ThrowIfCancellationRequested();
            var id = ++_next;
            var w = new JsonWriter();
            w.BeginObject();
            w.Prop("id", id);
            w.Prop("url", request.RequestUri!.AbsoluteUri);
            w.Prop("method", request.Method.Method);
            w.Prop("redirect", AllowAutoRedirect ? "follow" : "manual");
            w.Name("headers").BeginArray();
            WriteHeaders(w, request.Headers);
            if (request.Content is { } content)
            {
                content.Headers.Flush();
                WriteHeaders(w, content.Headers);
                w.EndArray();
                if (content.Text is { } text) w.Prop("text", text);
                else w.Prop("base64", Convert.ToBase64String(await content.ReadAsByteArrayAsync(cancellationToken)));
            }
            else
            {
                w.EndArray();
            }
            if (request.Options.TryGet(FetchOptions, out var options) && options is IDictionary<string, object> settings)
            {
                w.Name("options").BeginObject();
                foreach (var (name, value) in settings) w.Name(name).Any(value);
                w.EndObject();
            }
            w.EndObject();

            var reply = await Browser.Call("http.send", id, w.ToString(), cancellationToken);
            var response = new HttpResponseMessage((HttpStatusCode)reply["status"].AsInt())
            {
                ReasonPhrase = reply["statusText"].AsString(),
                RequestMessage = request,
                Content = new StreamContent(new BodyStream(id)),
            };
            foreach (var header in reply["headers"].Items)
            {
                var (name, value) = (header[0].AsString(), header[1].AsString());
                if (!response.Headers.TryAddWithoutValidation(name, value)) response.Content.Headers.TryAddWithoutValidation(name, value);
            }
            if (reply["url"].AsString() is { Length: > 0 } url) request.RequestUri = new Uri(url);
            return response;
        }

        private static void WriteHeaders(JsonWriter w, HttpHeaders headers)
        {
            foreach (var (name, values) in headers)
            {
                // The browser works this one out, and refuses to be told.
                if (string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase)) continue;
                w.BeginArray().String(name).String(HttpHeaders.Line(name, values)).EndArray();
            }
        }
    }

    internal static class Browser
    {
        internal static async Task<JsonValue> Call(string op, int id, string arg, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var registration = cancellationToken.Register(() => Js.Send("http.abort", Js.Args("id", id)));
            try
            {
                return await Js.CallAsync(op, new JsArgs(arg));
            }
            catch (JsException e)
            {
                if (cancellationToken.IsCancellationRequested) throw new TaskCanceledException("The operation was canceled.", e, cancellationToken);
                throw new HttpRequestException(e.Message, e);
            }
        }
    }

    /// <summary>A response body, read from the browser as it arrives. It can only be read asynchronously.</summary>
    internal sealed class BodyStream(int id) : Stream
    {
        private byte[] _chunk = [];
        private int _at;
        private bool _ended;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException("A response body cannot be read synchronously in the browser. Use ReadAsync.");

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            while (_at >= _chunk.Length && !_ended)
            {
                var reply = await Browser.Call("http.read", id, "{\"id\":" + id + "}", cancellationToken);
                if (reply.Has("base64")) _chunk = Convert.FromBase64String(reply["base64"].AsString());
                else if (reply.Has("text")) _chunk = System.Text.Encoding.UTF8.GetBytes(reply["text"].AsString());
                else _ended = true;
                _at = _ended ? _chunk.Length : 0;
            }
            var n = Math.Min(count, _chunk.Length - _at);
            if (n <= 0) return 0;
            Array.Copy(_chunk, _at, buffer, offset, n);
            _at += n;
            return n;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var bytes = new byte[buffer.Length];
            var n = await ReadAsync(bytes, 0, bytes.Length, cancellationToken);
            bytes.AsSpan(0, n).CopyTo(buffer.Span);
            return n;
        }

        protected override void Dispose(bool disposing)
        {
            if (_ended) return;
            _ended = true;
            _at = _chunk.Length;
            Js.Send("http.abort", Js.Args("id", id));
        }
    }

    public class HttpMessageInvoker : IDisposable
    {
        private readonly HttpMessageHandler _handler;
        private readonly bool _disposeHandler;

        public HttpMessageInvoker(HttpMessageHandler handler) : this(handler, true)
        {
        }

        public HttpMessageInvoker(HttpMessageHandler handler, bool disposeHandler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            _handler = handler;
            _disposeHandler = disposeHandler;
        }

        public virtual Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => _handler.SendAsync(request, cancellationToken);
        public virtual HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) => _handler.Send(request, cancellationToken);

        protected virtual void Dispose(bool disposing)
        {
            if (_disposeHandler) _handler.Dispose();
        }

        public void Dispose() => Dispose(true);
    }

    public class HttpClient : HttpMessageInvoker
    {
        private CancellationTokenSource _pending = new();
        private TimeSpan _timeout = TimeSpan.FromSeconds(100);
        private Uri? _baseAddress;

        public HttpClient() : this(new HttpClientHandler())
        {
        }

        public HttpClient(HttpMessageHandler handler) : this(handler, true)
        {
        }

        public HttpClient(HttpMessageHandler handler, bool disposeHandler) : base(handler, disposeHandler)
        {
        }

        public HttpRequestHeaders DefaultRequestHeaders { get; } = new();
        public Version DefaultRequestVersion { get; set; } = HttpVersion.Version11;
        public HttpVersionPolicy DefaultVersionPolicy { get; set; }

        /// <summary>Kept, but a body is never cut off: the browser holds it.</summary>
        public long MaxResponseContentBufferSize { get; set; } = int.MaxValue;

        public Uri? BaseAddress
        {
            get => _baseAddress;
            set
            {
                if (value is not null && !value.IsAbsoluteUri) throw new ArgumentException("The base address must be an absolute URI.", nameof(value));
                _baseAddress = value;
            }
        }

        public TimeSpan Timeout
        {
            get => _timeout;
            set
            {
                if (value != System.Threading.Timeout.InfiniteTimeSpan && value <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(value));
                _timeout = value;
            }
        }

        internal static Uri? ToUri(string? uri) => string.IsNullOrEmpty(uri) ? null : new Uri(uri, UriKind.RelativeOrAbsolute);

        public Task<HttpResponseMessage> GetAsync(string? requestUri) => GetAsync(ToUri(requestUri));
        public Task<HttpResponseMessage> GetAsync(Uri? requestUri) => GetAsync(requestUri, HttpCompletionOption.ResponseContentRead, CancellationToken.None);
        public Task<HttpResponseMessage> GetAsync(string? requestUri, HttpCompletionOption completionOption) => GetAsync(ToUri(requestUri), completionOption, CancellationToken.None);
        public Task<HttpResponseMessage> GetAsync(Uri? requestUri, HttpCompletionOption completionOption) => GetAsync(requestUri, completionOption, CancellationToken.None);
        public Task<HttpResponseMessage> GetAsync(string? requestUri, CancellationToken cancellationToken) => GetAsync(ToUri(requestUri), HttpCompletionOption.ResponseContentRead, cancellationToken);
        public Task<HttpResponseMessage> GetAsync(Uri? requestUri, CancellationToken cancellationToken) => GetAsync(requestUri, HttpCompletionOption.ResponseContentRead, cancellationToken);
        public Task<HttpResponseMessage> GetAsync(string? requestUri, HttpCompletionOption completionOption, CancellationToken cancellationToken) => GetAsync(ToUri(requestUri), completionOption, cancellationToken);
        public Task<HttpResponseMessage> GetAsync(Uri? requestUri, HttpCompletionOption completionOption, CancellationToken cancellationToken) => SendAsync(New(HttpMethod.Get, requestUri, null), completionOption, cancellationToken);

        public Task<HttpResponseMessage> PostAsync(string? requestUri, HttpContent? content) => PostAsync(ToUri(requestUri), content, CancellationToken.None);
        public Task<HttpResponseMessage> PostAsync(Uri? requestUri, HttpContent? content) => PostAsync(requestUri, content, CancellationToken.None);
        public Task<HttpResponseMessage> PostAsync(string? requestUri, HttpContent? content, CancellationToken cancellationToken) => PostAsync(ToUri(requestUri), content, cancellationToken);
        public Task<HttpResponseMessage> PostAsync(Uri? requestUri, HttpContent? content, CancellationToken cancellationToken) => SendAsync(New(HttpMethod.Post, requestUri, content), cancellationToken);

        public Task<HttpResponseMessage> PutAsync(string? requestUri, HttpContent? content) => PutAsync(ToUri(requestUri), content, CancellationToken.None);
        public Task<HttpResponseMessage> PutAsync(Uri? requestUri, HttpContent? content) => PutAsync(requestUri, content, CancellationToken.None);
        public Task<HttpResponseMessage> PutAsync(string? requestUri, HttpContent? content, CancellationToken cancellationToken) => PutAsync(ToUri(requestUri), content, cancellationToken);
        public Task<HttpResponseMessage> PutAsync(Uri? requestUri, HttpContent? content, CancellationToken cancellationToken) => SendAsync(New(HttpMethod.Put, requestUri, content), cancellationToken);

        public Task<HttpResponseMessage> PatchAsync(string? requestUri, HttpContent? content) => PatchAsync(ToUri(requestUri), content, CancellationToken.None);
        public Task<HttpResponseMessage> PatchAsync(Uri? requestUri, HttpContent? content) => PatchAsync(requestUri, content, CancellationToken.None);
        public Task<HttpResponseMessage> PatchAsync(string? requestUri, HttpContent? content, CancellationToken cancellationToken) => PatchAsync(ToUri(requestUri), content, cancellationToken);
        public Task<HttpResponseMessage> PatchAsync(Uri? requestUri, HttpContent? content, CancellationToken cancellationToken) => SendAsync(New(HttpMethod.Patch, requestUri, content), cancellationToken);

        public Task<HttpResponseMessage> DeleteAsync(string? requestUri) => DeleteAsync(ToUri(requestUri), CancellationToken.None);
        public Task<HttpResponseMessage> DeleteAsync(Uri? requestUri) => DeleteAsync(requestUri, CancellationToken.None);
        public Task<HttpResponseMessage> DeleteAsync(string? requestUri, CancellationToken cancellationToken) => DeleteAsync(ToUri(requestUri), cancellationToken);
        public Task<HttpResponseMessage> DeleteAsync(Uri? requestUri, CancellationToken cancellationToken) => SendAsync(New(HttpMethod.Delete, requestUri, null), cancellationToken);

        public Task<string> GetStringAsync(string? requestUri) => GetStringAsync(ToUri(requestUri), CancellationToken.None);
        public Task<string> GetStringAsync(Uri? requestUri) => GetStringAsync(requestUri, CancellationToken.None);
        public Task<string> GetStringAsync(string? requestUri, CancellationToken cancellationToken) => GetStringAsync(ToUri(requestUri), cancellationToken);

        public async Task<string> GetStringAsync(Uri? requestUri, CancellationToken cancellationToken)
        {
            using var response = await GetAsync(requestUri, cancellationToken);
            return await response.EnsureSuccessStatusCode().Content.ReadAsStringAsync(cancellationToken);
        }

        public Task<byte[]> GetByteArrayAsync(string? requestUri) => GetByteArrayAsync(ToUri(requestUri), CancellationToken.None);
        public Task<byte[]> GetByteArrayAsync(Uri? requestUri) => GetByteArrayAsync(requestUri, CancellationToken.None);
        public Task<byte[]> GetByteArrayAsync(string? requestUri, CancellationToken cancellationToken) => GetByteArrayAsync(ToUri(requestUri), cancellationToken);

        public async Task<byte[]> GetByteArrayAsync(Uri? requestUri, CancellationToken cancellationToken)
        {
            using var response = await GetAsync(requestUri, cancellationToken);
            return await response.EnsureSuccessStatusCode().Content.ReadAsByteArrayAsync(cancellationToken);
        }

        public Task<Stream> GetStreamAsync(string? requestUri) => GetStreamAsync(ToUri(requestUri), CancellationToken.None);
        public Task<Stream> GetStreamAsync(Uri? requestUri) => GetStreamAsync(requestUri, CancellationToken.None);
        public Task<Stream> GetStreamAsync(string? requestUri, CancellationToken cancellationToken) => GetStreamAsync(ToUri(requestUri), cancellationToken);

        public async Task<Stream> GetStreamAsync(Uri? requestUri, CancellationToken cancellationToken)
        {
            var response = await GetAsync(requestUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            return await response.EnsureSuccessStatusCode().Content.ReadAsStreamAsync(cancellationToken);
        }

        public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request) => SendAsync(request, HttpCompletionOption.ResponseContentRead, CancellationToken.None);
        public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, HttpCompletionOption completionOption) => SendAsync(request, completionOption, CancellationToken.None);
        public override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);

        public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, HttpCompletionOption completionOption, CancellationToken cancellationToken)
        {
            // What is wrong with the request is thrown here, not by the task.
            ArgumentNullException.ThrowIfNull(request);
            request.MarkSent();
            var uri = request.RequestUri;
            if (uri is null || !uri.IsAbsoluteUri)
            {
                if (_baseAddress is null) throw new InvalidOperationException("An invalid request URI was provided. Either the request URI must be an absolute URI or BaseAddress must be set.");
                request.RequestUri = uri is null ? _baseAddress : new Uri(_baseAddress, uri);
            }
            request.Headers.AddMissing(DefaultRequestHeaders);
            return Send(request, completionOption, cancellationToken);
        }

        private async Task<HttpResponseMessage> Send(HttpRequestMessage request, HttpCompletionOption completionOption, CancellationToken cancellationToken)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _pending.Token);
            if (_timeout != System.Threading.Timeout.InfiniteTimeSpan) limit.CancelAfter(_timeout);
            var pending = _pending;
            try
            {
                var response = await base.SendAsync(request, limit.Token);
                if (response is null) throw new InvalidOperationException("Handler did not return a response message.");
                response.RequestMessage ??= request;
                if (completionOption == HttpCompletionOption.ResponseContentRead && request.Method != HttpMethod.Head)
                    await response.Content.LoadIntoBufferAsync(limit.Token);
                return response;
            }
            catch (OperationCanceledException e)
            {
                if (cancellationToken.IsCancellationRequested && e.CancellationToken != cancellationToken) throw new TaskCanceledException(e.Message, e, cancellationToken);
                if (cancellationToken.IsCancellationRequested) throw;
                if (limit.IsCancellationRequested && !pending.IsCancellationRequested)
                    throw new TaskCanceledException($"The request was canceled due to the configured HttpClient.Timeout of {_timeout.TotalSeconds} seconds elapsing.", new TimeoutException(e.Message, e), e.CancellationToken);
                throw;
            }
        }

        public void CancelPendingRequests()
        {
            var pending = _pending;
            _pending = new CancellationTokenSource();
            pending.Cancel();
        }

        private HttpRequestMessage New(HttpMethod method, Uri? uri, HttpContent? content) =>
            new(method, uri) { Content = content, Version = DefaultRequestVersion, VersionPolicy = DefaultVersionPolicy };
    }
}
