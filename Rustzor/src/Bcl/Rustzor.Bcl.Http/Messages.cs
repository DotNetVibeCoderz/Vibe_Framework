using System.Collections;
using System.Net.Http.Headers;
using System.Text;

namespace System.Net
{
    public enum HttpStatusCode
    {
        Continue = 100, SwitchingProtocols = 101, Processing = 102, EarlyHints = 103,
        OK = 200, Created = 201, Accepted = 202, NonAuthoritativeInformation = 203, NoContent = 204, ResetContent = 205,
        PartialContent = 206, MultiStatus = 207, AlreadyReported = 208, IMUsed = 226,
        MultipleChoices = 300, Ambiguous = 300, MovedPermanently = 301, Moved = 301, Found = 302, Redirect = 302, SeeOther = 303,
        RedirectMethod = 303, NotModified = 304, UseProxy = 305, Unused = 306, TemporaryRedirect = 307, RedirectKeepVerb = 307, PermanentRedirect = 308,
        BadRequest = 400, Unauthorized = 401, PaymentRequired = 402, Forbidden = 403, NotFound = 404, MethodNotAllowed = 405,
        NotAcceptable = 406, ProxyAuthenticationRequired = 407, RequestTimeout = 408, Conflict = 409, Gone = 410, LengthRequired = 411,
        PreconditionFailed = 412, RequestEntityTooLarge = 413, RequestUriTooLong = 414, UnsupportedMediaType = 415,
        RequestedRangeNotSatisfiable = 416, ExpectationFailed = 417, MisdirectedRequest = 421, UnprocessableEntity = 422, UnprocessableContent = 422,
        Locked = 423, FailedDependency = 424, UpgradeRequired = 426, PreconditionRequired = 428, TooManyRequests = 429,
        RequestHeaderFieldsTooLarge = 431, UnavailableForLegalReasons = 451,
        InternalServerError = 500, NotImplemented = 501, BadGateway = 502, ServiceUnavailable = 503, GatewayTimeout = 504,
        HttpVersionNotSupported = 505, VariantAlsoNegotiates = 506, InsufficientStorage = 507, LoopDetected = 508, NotExtended = 510,
        NetworkAuthenticationRequired = 511,
    }

    public static class HttpVersion
    {
        public static readonly Version Unknown = new(0, 0);
        public static readonly Version Version10 = new(1, 0);
        public static readonly Version Version11 = new(1, 1);
        public static readonly Version Version20 = new(2, 0);
        public static readonly Version Version30 = new(3, 0);
    }
}

namespace System.Net.Http
{
    public enum HttpCompletionOption
    {
        ResponseContentRead,
        ResponseHeadersRead,
    }

    public enum HttpVersionPolicy
    {
        RequestVersionOrLower,
        RequestVersionOrHigher,
        RequestVersionExact,
    }

    public enum HttpRequestError
    {
        Unknown, NameResolutionError, ConnectionError, SecureConnectionError, HttpProtocolError, ExtendedConnectNotSupported, VersionNegotiationError,
        UserAuthenticationError, ProxyTunnelError, InvalidResponse, ResponseEnded, ConfigurationLimitExceeded,
    }

    public class HttpRequestException : Exception
    {
        public HttpRequestException()
        {
        }

        public HttpRequestException(string? message) : base(message)
        {
        }

        public HttpRequestException(string? message, Exception? inner) : base(message, inner)
        {
        }

        public HttpRequestException(string? message, Exception? inner, HttpStatusCode? statusCode) : base(message, inner) => StatusCode = statusCode;

        public HttpRequestException(HttpRequestError httpRequestError, string? message = null, Exception? inner = null, HttpStatusCode? statusCode = null) : base(message, inner)
        {
            HttpRequestError = httpRequestError;
            StatusCode = statusCode;
        }

        public HttpStatusCode? StatusCode { get; }
        public HttpRequestError HttpRequestError { get; }
    }

    public class HttpMethod : IEquatable<HttpMethod>
    {
        public HttpMethod(string method)
        {
            if (string.IsNullOrWhiteSpace(method)) throw new ArgumentException("The value cannot be an empty string or composed entirely of whitespace.", nameof(method));
            if (!Lexer.IsToken(method)) throw new FormatException("The format of the HTTP method is invalid.");
            Method = method;
        }

        public string Method { get; }

        public static HttpMethod Get { get; } = new("GET");
        public static HttpMethod Put { get; } = new("PUT");
        public static HttpMethod Post { get; } = new("POST");
        public static HttpMethod Delete { get; } = new("DELETE");
        public static HttpMethod Head { get; } = new("HEAD");
        public static HttpMethod Options { get; } = new("OPTIONS");
        public static HttpMethod Trace { get; } = new("TRACE");
        public static HttpMethod Patch { get; } = new("PATCH");
        public static HttpMethod Connect { get; } = new("CONNECT");
        public static HttpMethod Query { get; } = new("QUERY");

        public static HttpMethod Parse(ReadOnlySpan<char> method)
        {
            var text = method.ToString();
            foreach (var known in new[] { Get, Put, Post, Delete, Head, Options, Trace, Patch, Connect, Query })
                if (string.Equals(known.Method, text, StringComparison.OrdinalIgnoreCase)) return known;
            return new HttpMethod(text);
        }

        public bool Equals(HttpMethod? other) => other is not null && string.Equals(Method, other.Method, StringComparison.OrdinalIgnoreCase);
        public override bool Equals(object? obj) => Equals(obj as HttpMethod);
        public override int GetHashCode() => Method.ToUpperInvariant().GetHashCode();
        public override string ToString() => Method;
        public static bool operator ==(HttpMethod? left, HttpMethod? right) => left is null ? right is null : left.Equals(right);
        public static bool operator !=(HttpMethod? left, HttpMethod? right) => !(left == right);
    }

    public readonly struct HttpRequestOptionsKey<TValue>(string key)
    {
        public string Key { get; } = key;
    }

    public sealed class HttpRequestOptions : IDictionary<string, object?>
    {
        private readonly Dictionary<string, object?> _options = [];

        public void Set<TValue>(HttpRequestOptionsKey<TValue> key, TValue value) => _options[key.Key] = value;

        public bool TryGetValue<TValue>(HttpRequestOptionsKey<TValue> key, out TValue? value)
        {
            if (_options.TryGetValue(key.Key, out var found) && found is TValue typed)
            {
                value = typed;
                return true;
            }
            value = default;
            return false;
        }

        internal bool TryGet(string key, out object? value) => _options.TryGetValue(key, out value);

        object? IDictionary<string, object?>.this[string key]
        {
            get => _options[key];
            set => _options[key] = value;
        }

        ICollection<string> IDictionary<string, object?>.Keys => _options.Keys;
        ICollection<object?> IDictionary<string, object?>.Values => _options.Values;
        int ICollection<KeyValuePair<string, object?>>.Count => _options.Count;
        bool ICollection<KeyValuePair<string, object?>>.IsReadOnly => false;
        void IDictionary<string, object?>.Add(string key, object? value) => _options.Add(key, value);
        void ICollection<KeyValuePair<string, object?>>.Add(KeyValuePair<string, object?> item) => _options.Add(item.Key, item.Value);
        void ICollection<KeyValuePair<string, object?>>.Clear() => _options.Clear();
        bool ICollection<KeyValuePair<string, object?>>.Contains(KeyValuePair<string, object?> item) => _options.TryGetValue(item.Key, out var v) && Equals(v, item.Value);
        bool IDictionary<string, object?>.ContainsKey(string key) => _options.ContainsKey(key);
        bool IDictionary<string, object?>.Remove(string key) => _options.Remove(key);
        bool ICollection<KeyValuePair<string, object?>>.Remove(KeyValuePair<string, object?> item) => _options.Remove(item.Key);
        bool IDictionary<string, object?>.TryGetValue(string key, out object? value) => _options.TryGetValue(key, out value);

        void ICollection<KeyValuePair<string, object?>>.CopyTo(KeyValuePair<string, object?>[] array, int arrayIndex)
        {
            foreach (var pair in _options) array[arrayIndex++] = pair;
        }

        IEnumerator<KeyValuePair<string, object?>> IEnumerable<KeyValuePair<string, object?>>.GetEnumerator()
        {
            foreach (var pair in _options) yield return pair;
        }

        IEnumerator IEnumerable.GetEnumerator() => _options.GetEnumerator();
    }

    public class HttpRequestMessage : IDisposable
    {
        private bool _sent;

        public HttpRequestMessage() : this(HttpMethod.Get, (Uri?)null)
        {
        }

        public HttpRequestMessage(HttpMethod method, string? requestUri) : this(method, HttpClient.ToUri(requestUri))
        {
        }

        public HttpRequestMessage(HttpMethod method, Uri? requestUri)
        {
            ArgumentNullException.ThrowIfNull(method);
            Method = method;
            RequestUri = requestUri;
        }

        public HttpMethod Method { get; set; }
        public Uri? RequestUri { get; set; }
        public HttpContent? Content { get; set; }
        public Version Version { get; set; } = HttpVersion.Version11;
        public HttpVersionPolicy VersionPolicy { get; set; }
        public HttpRequestHeaders Headers { get; } = new();
        public HttpRequestOptions Options { get; } = new();

        internal void MarkSent()
        {
            if (_sent) throw new InvalidOperationException("The request message was already sent. Cannot send the same request message multiple times.");
            _sent = true;
        }

        public override string ToString() => $"Method: {Method}, RequestUri: '{RequestUri?.ToString() ?? "<null>"}', Version: {Version}, Content: {Content?.GetType().ToString() ?? "<null>"}, Headers:\r\n{Dump.Headers(Headers, Content?.Headers)}";

        protected virtual void Dispose(bool disposing) => Content?.Dispose();
        public void Dispose() => Dispose(true);
    }

    internal static class Dump
    {
        internal static string Headers(params HttpHeaders?[] all)
        {
            var b = new StringBuilder("{\r\n");
            foreach (var headers in all)
                foreach (var (name, values) in headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
                    foreach (var value in values) b.Append("  ").Append(name).Append(": ").Append(value).Append("\r\n");
            return b.Append('}').ToString();
        }
    }

    public class HttpResponseMessage : IDisposable
    {
        private HttpContent? _content;
        private string? _reason;

        public HttpResponseMessage() : this(HttpStatusCode.OK)
        {
        }

        public HttpResponseMessage(HttpStatusCode statusCode)
        {
            if ((int)statusCode is < 0 or > 999) throw new ArgumentOutOfRangeException(nameof(statusCode));
            StatusCode = statusCode;
        }

        public HttpStatusCode StatusCode { get; set; }
        public bool IsSuccessStatusCode => (int)StatusCode is >= 200 and <= 299;
        public Version Version { get; set; } = HttpVersion.Version11;
        public HttpRequestMessage? RequestMessage { get; set; }
        public HttpResponseHeaders Headers { get; } = new();
        public HttpResponseHeaders TrailingHeaders { get; } = new();

        public HttpContent Content
        {
            get => _content ??= new EmptyContent();
            set => _content = value;
        }

        public string? ReasonPhrase
        {
            get => _reason ?? Describe(StatusCode);
            set => _reason = value;
        }

        public HttpResponseMessage EnsureSuccessStatusCode()
        {
            if (IsSuccessStatusCode) return this;
            var reason = string.IsNullOrWhiteSpace(ReasonPhrase) ? "" : $" ({ReasonPhrase})";
            throw new HttpRequestException($"Response status code does not indicate success: {(int)StatusCode}{reason}.", null, StatusCode);
        }

        private static string? Describe(HttpStatusCode code)
        {
            switch ((int)code)
            {
                case 200: return "OK";
                case 203: return "Non-Authoritative Information";
                case 207: return "Multi-Status";
                case 226: return "IM Used";
                case 300: return "Multiple Choices";
                case 301: return "Moved Permanently";
                case 302: return "Found";
                case 303: return "See Other";
                case 307: return "Temporary Redirect";
                case 414: return "Request-Uri Too Long";
                case 422: return "Unprocessable Entity";
                case 505: return "Http Version Not Supported";
            }
            var name = code.ToString();
            if (char.IsDigit(name[0])) return null;
            var b = new StringBuilder();
            foreach (var c in name)
            {
                if (b.Length > 0 && char.IsUpper(c)) b.Append(' ');
                b.Append(c);
            }
            return b.ToString();
        }

        public override string ToString() => $"StatusCode: {(int)StatusCode}, ReasonPhrase: '{ReasonPhrase ?? "<null>"}', Version: {Version}, Content: {_content?.GetType().ToString() ?? "<null>"}, Headers:\r\n{Dump.Headers(Headers, _content?.Headers)}";

        protected virtual void Dispose(bool disposing) => _content?.Dispose();
        public void Dispose() => Dispose(true);
    }
}
