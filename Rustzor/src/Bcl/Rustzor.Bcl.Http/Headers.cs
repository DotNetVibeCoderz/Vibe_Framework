using System.Collections;
using System.Globalization;
using System.Text;

namespace System.Net.Http.Headers;

/// <summary>The lexical rules header values share.</summary>
internal static class Lexer
{
    internal static bool IsToken(string? s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        foreach (var c in s)
            if (c <= ' ' || c >= 127 || "()<>@,;:\\\"/[]?={}".Contains(c)) return false;
        return true;
    }

    /// <summary>Splits at <paramref name="separator"/>, but not inside a quoted string.</summary>
    internal static List<string> Split(string text, char separator)
    {
        var parts = new List<string>();
        var from = 0;
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted && c == '\\') i++;
            else if (c == '"') quoted = !quoted;
            else if (c == separator && !quoted)
            {
                parts.Add(text.Substring(from, i - from).Trim());
                from = i + 1;
            }
        }
        parts.Add(text.Substring(from).Trim());
        parts.RemoveAll(p => p.Length == 0);
        return parts;
    }

    internal static string Date(DateTimeOffset value) => value.UtcDateTime.ToString("r", CultureInfo.InvariantCulture);

    internal static DateTimeOffset? Date(string? text) =>
        text is not null && DateTime.TryParseExact(text, "r", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date)
            ? new DateTimeOffset(date, TimeSpan.Zero) : null;

    internal static FormatException Invalid(string? text) => new($"The format of value '{text ?? "<null>"}' is invalid.");
}

public abstract class HttpHeaders : IEnumerable<KeyValuePair<string, IEnumerable<string>>>
{
    private static readonly HashSet<string> OfContent = new(StringComparer.OrdinalIgnoreCase)
    {
        "Allow", "Content-Disposition", "Content-Encoding", "Content-Language", "Content-Length", "Content-Location",
        "Content-MD5", "Content-Range", "Content-Type", "Expires", "Last-Modified",
    };

    private readonly Dictionary<string, List<string>> _values = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether these are a body's headers: each header has one right place, as on .NET.</summary>
    private protected virtual bool Content => false;

    private static void CheckName(string name)
    {
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("The value cannot be an empty string.", nameof(name));
        if (!Lexer.IsToken(name)) throw new FormatException($"The header name '{name}' has an invalid format.");
    }

    private void CheckPlace(string name)
    {
        if (OfContent.Contains(name) != Content && (OfContent.Contains(name) || Known(name)))
            throw new InvalidOperationException($"Misused header name, '{name}'. Make sure request headers are used with HttpRequestMessage, response headers with HttpResponseMessage, and content headers with HttpContent objects.");
    }

    private static bool Known(string name) => name.ToLowerInvariant() is "accept" or "accept-charset" or "accept-encoding" or "accept-language"
        or "authorization" or "cache-control" or "connection" or "cookie" or "date" or "etag" or "host" or "if-match" or "if-modified-since"
        or "if-none-match" or "if-range" or "if-unmodified-since" or "location" or "origin" or "range" or "referer" or "retry-after"
        or "server" or "set-cookie" or "te" or "transfer-encoding" or "user-agent" or "vary" or "www-authenticate";

    public void Add(string name, string? value)
    {
        CheckName(name);
        CheckPlace(name);
        if (value is not null && (value.Contains('\r') || value.Contains('\n') || value.Contains('\0')))
            throw new FormatException("New-line or NUL characters are not allowed in header values.");
        Append(name, value ?? "");
    }

    public void Add(string name, IEnumerable<string?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        foreach (var value in values) Add(name, value);
    }

    public bool TryAddWithoutValidation(string name, string? value)
    {
        if (!Lexer.IsToken(name) || (OfContent.Contains(name) && !Content)) return false;
        Append(name, value ?? "");
        return true;
    }

    public bool TryAddWithoutValidation(string name, IEnumerable<string?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (!Lexer.IsToken(name) || (OfContent.Contains(name) && !Content)) return false;
        foreach (var value in values) Append(name, value ?? "");
        return true;
    }

    internal void Append(string name, string value)
    {
        if (!_values.TryGetValue(name, out var all)) _values[name] = all = [];
        all.Add(value);
    }

    internal void Put(string name, string? value)
    {
        _values.Remove(name);
        if (value is not null) _values[name] = [value];
    }

    /// <summary>Writes back header values that were changed as objects, before the text is read.</summary>
    internal virtual void Flush()
    {
    }

    internal string? First(string name) => _values.TryGetValue(name, out var all) && all.Count > 0 ? all[0] : null;
    internal List<string>? All(string name) => _values.TryGetValue(name, out var all) ? all : null;

    internal void AddMissing(HttpHeaders defaults)
    {
        foreach (var (name, values) in defaults._values)
            if (!_values.ContainsKey(name)) _values[name] = [.. values];
    }

    public bool Remove(string name) => _values.Remove(name);
    public void Clear() => _values.Clear();
    public bool Contains(string name) => _values.ContainsKey(name);

    public IEnumerable<string> GetValues(string name) =>
        TryGetValues(name, out var all) ? all! : throw new InvalidOperationException("The given header was not found.");

    public bool TryGetValues(string name, out IEnumerable<string>? values)
    {
        Flush();
        values = _values.TryGetValue(name, out var all) ? all : null;
        return values is not null;
    }

    public IEnumerator<KeyValuePair<string, IEnumerable<string>>> GetEnumerator()
    {
        Flush();
        foreach (var (name, values) in _values) yield return new KeyValuePair<string, IEnumerable<string>>(name, values);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>A header's values on one line, as they are sent.</summary>
    internal static string Line(string name, IEnumerable<string> values) =>
        string.Join(string.Equals(name, "User-Agent", StringComparison.OrdinalIgnoreCase) ? " " : ", ", values);

    public override string ToString()
    {
        Flush();
        var b = new StringBuilder();
        foreach (var (name, values) in _values) b.Append(name).Append(": ").Append(Line(name, values)).Append("\r\n");
        return b.ToString();
    }
}

/// <summary>The values of one header that may have several, read from and written to the headers themselves.</summary>
public sealed class HttpHeaderValueCollection<T> : ICollection<T> where T : class
{
    private readonly HttpHeaders _headers;
    private readonly string _name;
    private readonly char _separator;
    private readonly Func<string, T> _parse;

    internal HttpHeaderValueCollection(HttpHeaders headers, string name, Func<string, T> parse, char separator = ',')
    {
        _headers = headers;
        _name = name;
        _parse = parse;
        _separator = separator;
    }

    private List<T> Items()
    {
        var items = new List<T>();
        foreach (var line in _headers.All(_name) ?? [])
            foreach (var part in Lexer.Split(line, _separator)) items.Add(_parse(part));
        return items;
    }

    public int Count => Items().Count;
    public bool IsReadOnly => false;

    public void Add(T item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _headers.Append(_name, item.ToString()!);
    }

    public void ParseAdd(string? input) => Add(_parse(input ?? throw Lexer.Invalid(input)));

    public bool TryParseAdd(string? input)
    {
        try
        {
            ParseAdd(input);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public void Clear() => _headers.Remove(_name);
    public bool Contains(T item) => Items().Exists(i => i.Equals(item));
    public void CopyTo(T[] array, int arrayIndex) => Items().CopyTo(array, arrayIndex);

    public bool Remove(T item)
    {
        var items = Items();
        var at = items.FindIndex(i => i.Equals(item));
        if (at < 0) return false;
        items.RemoveAt(at);
        _headers.Remove(_name);
        foreach (var rest in items) _headers.Append(_name, rest.ToString()!);
        return true;
    }

    public IEnumerator<T> GetEnumerator()
    {
        foreach (var item in Items()) yield return item;
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public override string ToString() => string.Join(_separator == ' ' ? " " : ", ", _headers.All(_name) ?? []);
}

public class NameValueHeaderValue
{
    public NameValueHeaderValue(string name) : this(name, null)
    {
    }

    public NameValueHeaderValue(string name, string? value)
    {
        if (!Lexer.IsToken(name)) throw Lexer.Invalid(name);
        Name = name;
        Value = value;
    }

    public string Name { get; }
    public string? Value { get; set; }

    public static NameValueHeaderValue Parse(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) throw Lexer.Invalid(input);
        var equals = input.IndexOf('=');
        return equals < 0 ? new NameValueHeaderValue(input.Trim()) : new NameValueHeaderValue(input.Substring(0, equals).Trim(), input.Substring(equals + 1).Trim());
    }

    public static bool TryParse(string? input, out NameValueHeaderValue? parsedValue) => (parsedValue = Try.Parse(Parse, input)) is not null;

    public override string ToString() => Value is null ? Name : Name + "=" + Value;

    public override bool Equals(object? obj) => obj is NameValueHeaderValue other && string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Value ?? "", other.Value ?? "", Value is ['"', ..] ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    public override int GetHashCode() => Name.ToLowerInvariant().GetHashCode();
}

internal static class Try
{
    internal static T? Parse<T>(Func<string?, T> parse, string? input) where T : class
    {
        try
        {
            return parse(input);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

public class MediaTypeHeaderValue
{
    private string _mediaType = "";

    public MediaTypeHeaderValue(string mediaType) : this(mediaType, null)
    {
    }

    public MediaTypeHeaderValue(string mediaType, string? charSet)
    {
        MediaType = mediaType;
        if (!string.IsNullOrEmpty(charSet)) CharSet = charSet;
    }

    public string? MediaType
    {
        get => _mediaType;
        set
        {
            if (string.IsNullOrEmpty(value)) throw new ArgumentException("The value cannot be an empty string.", "mediaType");
            var slash = value.IndexOf('/');
            if (slash <= 0 || !Lexer.IsToken(value.Substring(0, slash)) || !Lexer.IsToken(value.Substring(slash + 1))) throw Lexer.Invalid(value);
            _mediaType = value;
        }
    }

    public ICollection<NameValueHeaderValue> Parameters { get; } = new List<NameValueHeaderValue>();

    public string? CharSet
    {
        get => Parameter("charset");
        set => SetParameter("charset", value);
    }

    internal string? Parameter(string name)
    {
        foreach (var p in Parameters)
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p.Value;
        return null;
    }

    private protected void SetParameter(string name, string? value)
    {
        foreach (var p in Parameters)
        {
            if (!string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
            if (string.IsNullOrEmpty(value)) Parameters.Remove(p);
            else p.Value = value;
            return;
        }
        if (!string.IsNullOrEmpty(value)) Parameters.Add(new NameValueHeaderValue(name, value));
    }

    private protected static T Read<T>(string? input, Func<string, T> make) where T : MediaTypeHeaderValue
    {
        var parts = Lexer.Split(input ?? "", ';');
        if (parts.Count == 0) throw Lexer.Invalid(input);
        var value = make(parts[0]);
        for (var i = 1; i < parts.Count; i++) value.Parameters.Add(NameValueHeaderValue.Parse(parts[i]));
        return value;
    }

    public static MediaTypeHeaderValue Parse(string input) => Read(input, t => new MediaTypeHeaderValue(t));
    public static bool TryParse(string? input, out MediaTypeHeaderValue? parsedValue) => (parsedValue = Try.Parse(i => Parse(i!), input)) is not null;

    public override string ToString()
    {
        var b = new StringBuilder(_mediaType);
        foreach (var p in Parameters) b.Append("; ").Append(p);
        return b.ToString();
    }

    public override bool Equals(object? obj) => obj is MediaTypeHeaderValue other && string.Equals(ToString(), other.ToString(), StringComparison.OrdinalIgnoreCase);
    public override int GetHashCode() => ToString().ToLowerInvariant().GetHashCode();
}

public sealed class MediaTypeWithQualityHeaderValue : MediaTypeHeaderValue
{
    public MediaTypeWithQualityHeaderValue(string mediaType) : base(mediaType)
    {
    }

    public MediaTypeWithQualityHeaderValue(string mediaType, double quality) : base(mediaType) => Quality = quality;

    public double? Quality
    {
        get => double.TryParse(Parameter("q"), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var q) ? q : null;
        set => SetParameter("q", value?.ToString("0.0##", CultureInfo.InvariantCulture));
    }

    public static new MediaTypeWithQualityHeaderValue Parse(string input) => Read(input, t => new MediaTypeWithQualityHeaderValue(t));
    public static bool TryParse(string? input, out MediaTypeWithQualityHeaderValue? parsedValue) => (parsedValue = Try.Parse(i => Parse(i!), input)) is not null;
}

public sealed class StringWithQualityHeaderValue
{
    public StringWithQualityHeaderValue(string value)
    {
        if (!Lexer.IsToken(value)) throw Lexer.Invalid(value);
        Value = value;
    }

    public StringWithQualityHeaderValue(string value, double quality) : this(value) => Quality = quality;

    public string Value { get; }
    public double? Quality { get; }

    public static StringWithQualityHeaderValue Parse(string input)
    {
        var parts = Lexer.Split(input ?? "", ';');
        if (parts.Count == 0) throw Lexer.Invalid(input);
        if (parts.Count == 1) return new StringWithQualityHeaderValue(parts[0]);
        var q = NameValueHeaderValue.Parse(parts[1]);
        return q.Name == "q" && double.TryParse(q.Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var quality)
            ? new StringWithQualityHeaderValue(parts[0], quality) : throw Lexer.Invalid(input);
    }

    public override string ToString() => Quality is null ? Value : Value + "; q=" + Quality.Value.ToString("0.0##", CultureInfo.InvariantCulture);
    public override bool Equals(object? obj) => obj is StringWithQualityHeaderValue o && string.Equals(Value, o.Value, StringComparison.OrdinalIgnoreCase) && Quality == o.Quality;
    public override int GetHashCode() => Value.ToLowerInvariant().GetHashCode();
}

public class AuthenticationHeaderValue
{
    public AuthenticationHeaderValue(string scheme) : this(scheme, null)
    {
    }

    public AuthenticationHeaderValue(string scheme, string? parameter)
    {
        if (!Lexer.IsToken(scheme)) throw Lexer.Invalid(scheme);
        Scheme = scheme;
        Parameter = parameter;
    }

    public string Scheme { get; }
    public string? Parameter { get; }

    public static AuthenticationHeaderValue Parse(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) throw Lexer.Invalid(input);
        input = input.Trim();
        var space = input.IndexOf(' ');
        return space < 0 ? new AuthenticationHeaderValue(input) : new AuthenticationHeaderValue(input.Substring(0, space), input.Substring(space + 1).Trim());
    }

    public static bool TryParse(string? input, out AuthenticationHeaderValue? parsedValue) => (parsedValue = Try.Parse(Parse, input)) is not null;

    public override string ToString() => string.IsNullOrEmpty(Parameter) ? Scheme : Scheme + " " + Parameter;
    public override bool Equals(object? obj) => obj is AuthenticationHeaderValue o && string.Equals(Scheme, o.Scheme, StringComparison.OrdinalIgnoreCase) && (Parameter ?? "") == (o.Parameter ?? "");
    public override int GetHashCode() => ToString().GetHashCode();
}

public class EntityTagHeaderValue
{
    public EntityTagHeaderValue(string tag) : this(tag, false)
    {
    }

    public EntityTagHeaderValue(string tag, bool isWeak)
    {
        if (tag is not ['"', .., '"']) throw Lexer.Invalid(tag);
        Tag = tag;
        IsWeak = isWeak;
    }

    public string Tag { get; }
    public bool IsWeak { get; }
    public static EntityTagHeaderValue Any { get; } = new("\"*\"");

    public static EntityTagHeaderValue Parse(string? input)
    {
        var text = input?.Trim();
        if (text == "*") return Any;
        return text is not null && text.StartsWith("W/", StringComparison.Ordinal) ? new EntityTagHeaderValue(text.Substring(2), true) : new EntityTagHeaderValue(text!);
    }

    public static bool TryParse(string? input, out EntityTagHeaderValue? parsedValue) => (parsedValue = Try.Parse(Parse, input)) is not null;

    public override string ToString() => ReferenceEquals(this, Any) ? "*" : IsWeak ? "W/" + Tag : Tag;
    public override bool Equals(object? obj) => obj is EntityTagHeaderValue o && Tag == o.Tag && IsWeak == o.IsWeak;
    public override int GetHashCode() => Tag.GetHashCode();
}

public class ProductHeaderValue
{
    public ProductHeaderValue(string name) : this(name, null)
    {
    }

    public ProductHeaderValue(string name, string? version)
    {
        if (!Lexer.IsToken(name)) throw Lexer.Invalid(name);
        Name = name;
        Version = version;
    }

    public string Name { get; }
    public string? Version { get; }
    public override string ToString() => string.IsNullOrEmpty(Version) ? Name : Name + "/" + Version;
    public override bool Equals(object? obj) => obj is ProductHeaderValue o && string.Equals(ToString(), o.ToString(), StringComparison.OrdinalIgnoreCase);
    public override int GetHashCode() => ToString().ToLowerInvariant().GetHashCode();
}

public class ProductInfoHeaderValue
{
    public ProductInfoHeaderValue(string productName, string? productVersion) => Product = new ProductHeaderValue(productName, productVersion);
    public ProductInfoHeaderValue(ProductHeaderValue product) => Product = product;

    public ProductInfoHeaderValue(string comment)
    {
        if (comment is not ['(', .., ')']) throw Lexer.Invalid(comment);
        Comment = comment;
    }

    public ProductHeaderValue? Product { get; }
    public string? Comment { get; }

    public static ProductInfoHeaderValue Parse(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) throw Lexer.Invalid(input);
        if (input[0] == '(') return new ProductInfoHeaderValue(input);
        var slash = input.IndexOf('/');
        return slash < 0 ? new ProductInfoHeaderValue(input, null) : new ProductInfoHeaderValue(input.Substring(0, slash), input.Substring(slash + 1));
    }

    public override string ToString() => Product?.ToString() ?? Comment!;
    public override bool Equals(object? obj) => obj is ProductInfoHeaderValue o && ToString() == o.ToString();
    public override int GetHashCode() => ToString().GetHashCode();
}

public class CacheControlHeaderValue
{
    public bool NoCache { get; set; }
    public bool NoStore { get; set; }
    public bool NoTransform { get; set; }
    public bool OnlyIfCached { get; set; }
    public bool Public { get; set; }
    public bool Private { get; set; }
    public bool MustRevalidate { get; set; }
    public bool ProxyRevalidate { get; set; }
    public bool MaxStale { get; set; }
    public TimeSpan? MaxStaleLimit { get; set; }
    public TimeSpan? MaxAge { get; set; }
    public TimeSpan? SharedMaxAge { get; set; }
    public TimeSpan? MinFresh { get; set; }
    public ICollection<NameValueHeaderValue> Extensions { get; } = new List<NameValueHeaderValue>();

    public static CacheControlHeaderValue Parse(string? input)
    {
        var value = new CacheControlHeaderValue();
        foreach (var part in Lexer.Split(input ?? "", ','))
        {
            var pair = NameValueHeaderValue.Parse(part);
            TimeSpan? seconds = int.TryParse(pair.Value, out var n) ? TimeSpan.FromSeconds(n) : null;
            switch (pair.Name.ToLowerInvariant())
            {
                case "no-cache": value.NoCache = true; break;
                case "no-store": value.NoStore = true; break;
                case "no-transform": value.NoTransform = true; break;
                case "only-if-cached": value.OnlyIfCached = true; break;
                case "public": value.Public = true; break;
                case "private": value.Private = true; break;
                case "must-revalidate": value.MustRevalidate = true; break;
                case "proxy-revalidate": value.ProxyRevalidate = true; break;
                case "max-stale": value.MaxStale = true; value.MaxStaleLimit = seconds; break;
                case "max-age": value.MaxAge = seconds; break;
                case "s-maxage": value.SharedMaxAge = seconds; break;
                case "min-fresh": value.MinFresh = seconds; break;
                default: value.Extensions.Add(pair); break;
            }
        }
        return value;
    }

    public static bool TryParse(string? input, out CacheControlHeaderValue? parsedValue) => (parsedValue = Try.Parse(Parse, input)) is not null;

    public override string ToString()
    {
        var parts = new List<string>();
        if (NoStore) parts.Add("no-store");
        if (NoTransform) parts.Add("no-transform");
        if (OnlyIfCached) parts.Add("only-if-cached");
        if (Public) parts.Add("public");
        if (MustRevalidate) parts.Add("must-revalidate");
        if (ProxyRevalidate) parts.Add("proxy-revalidate");
        if (NoCache) parts.Add("no-cache");
        if (MaxAge is { } age) parts.Add("max-age=" + (long)age.TotalSeconds);
        if (SharedMaxAge is { } shared) parts.Add("s-maxage=" + (long)shared.TotalSeconds);
        if (MaxStale) parts.Add(MaxStaleLimit is { } limit ? "max-stale=" + (long)limit.TotalSeconds : "max-stale");
        if (MinFresh is { } fresh) parts.Add("min-fresh=" + (long)fresh.TotalSeconds);
        if (Private) parts.Add("private");
        foreach (var e in Extensions) parts.Add(e.ToString());
        return string.Join(", ", parts);
    }
}

public class RetryConditionHeaderValue
{
    public RetryConditionHeaderValue(DateTimeOffset date) => Date = date;
    public RetryConditionHeaderValue(TimeSpan delta) => Delta = delta;
    public DateTimeOffset? Date { get; }
    public TimeSpan? Delta { get; }
    public override string ToString() => Delta is { } d ? ((long)d.TotalSeconds).ToString(CultureInfo.InvariantCulture) : Lexer.Date(Date!.Value);
}

public class ContentDispositionHeaderValue
{
    public ContentDispositionHeaderValue(string dispositionType)
    {
        if (!Lexer.IsToken(dispositionType)) throw Lexer.Invalid(dispositionType);
        DispositionType = dispositionType;
    }

    public string DispositionType { get; set; }
    public ICollection<NameValueHeaderValue> Parameters { get; } = new List<NameValueHeaderValue>();

    public string? Name
    {
        get => Get("name");
        set => Set("name", value);
    }

    public string? FileName
    {
        get => Get("filename");
        set => Set("filename", value);
    }

    public string? FileNameStar
    {
        get => Get("filename*") is { } v && v.StartsWith("utf-8''", StringComparison.OrdinalIgnoreCase) ? Uri.UnescapeDataString(v.Substring(7)) : null;
        set => Set("filename*", value is null ? null : "utf-8''" + Uri.EscapeDataString(value));
    }

    private string? Get(string name)
    {
        foreach (var p in Parameters)
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return Plain(p.Value);
        return null;
    }

    private static string? Plain(string? value)
    {
        if (value is not ['"', .., '"']) return value;
        var inner = value.Substring(1, value.Length - 2);
        return inner.StartsWith("=?utf-8?B?", StringComparison.OrdinalIgnoreCase) && inner.EndsWith("?=", StringComparison.Ordinal)
            ? Encoding.UTF8.GetString(Convert.FromBase64String(inner.Substring(10, inner.Length - 12)))
            : inner.Replace("\\\"", "\"").Replace("\\\\", "\\");
    }

    private void Set(string name, string? value)
    {
        foreach (var p in Parameters)
        {
            if (!string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
            if (value is null) Parameters.Remove(p);
            else p.Value = Quoted(value);
            return;
        }
        if (value is not null) Parameters.Add(new NameValueHeaderValue(name, Quoted(value)));
    }

    private static string Quoted(string value)
    {
        if (Lexer.IsToken(value) || value is ['"', .., '"'] || value.StartsWith("utf-8''", StringComparison.Ordinal)) return value;
        foreach (var c in value)
            if (c > '~') return "\"=?utf-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(value)) + "?=\"";
        return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    public static ContentDispositionHeaderValue Parse(string? input)
    {
        var parts = Lexer.Split(input ?? "", ';');
        if (parts.Count == 0) throw Lexer.Invalid(input);
        var value = new ContentDispositionHeaderValue(parts[0]);
        for (var i = 1; i < parts.Count; i++) value.Parameters.Add(NameValueHeaderValue.Parse(parts[i]));
        return value;
    }

    public static bool TryParse(string? input, out ContentDispositionHeaderValue? parsedValue) => (parsedValue = Try.Parse(Parse, input)) is not null;

    public override string ToString()
    {
        var b = new StringBuilder(DispositionType);
        foreach (var p in Parameters) b.Append("; ").Append(p);
        return b.ToString();
    }
}

public sealed class HttpRequestHeaders : HttpHeaders
{
    internal HttpRequestHeaders()
    {
    }

    public HttpHeaderValueCollection<MediaTypeWithQualityHeaderValue> Accept => new(this, "Accept", MediaTypeWithQualityHeaderValue.Parse);
    public HttpHeaderValueCollection<StringWithQualityHeaderValue> AcceptLanguage => new(this, "Accept-Language", StringWithQualityHeaderValue.Parse);
    public HttpHeaderValueCollection<StringWithQualityHeaderValue> AcceptEncoding => new(this, "Accept-Encoding", StringWithQualityHeaderValue.Parse);
    public HttpHeaderValueCollection<ProductInfoHeaderValue> UserAgent => new(this, "User-Agent", ProductInfoHeaderValue.Parse, ' ');
    public HttpHeaderValueCollection<EntityTagHeaderValue> IfNoneMatch => new(this, "If-None-Match", EntityTagHeaderValue.Parse);
    public HttpHeaderValueCollection<EntityTagHeaderValue> IfMatch => new(this, "If-Match", EntityTagHeaderValue.Parse);

    public AuthenticationHeaderValue? Authorization
    {
        get => First("Authorization") is { } v ? AuthenticationHeaderValue.Parse(v) : null;
        set => Put("Authorization", value?.ToString());
    }

    public CacheControlHeaderValue? CacheControl
    {
        get => First("Cache-Control") is { } v ? CacheControlHeaderValue.Parse(v) : null;
        set => Put("Cache-Control", value?.ToString());
    }

    public DateTimeOffset? IfModifiedSince
    {
        get => Lexer.Date(First("If-Modified-Since"));
        set => Put("If-Modified-Since", value is { } v ? Lexer.Date(v) : null);
    }

    public DateTimeOffset? Date
    {
        get => Lexer.Date(First("Date"));
        set => Put("Date", value is { } v ? Lexer.Date(v) : null);
    }

    public string? Host
    {
        get => First("Host");
        set => Put("Host", value);
    }

    public Uri? Referrer
    {
        get => First("Referer") is { } v ? new Uri(v, UriKind.RelativeOrAbsolute) : null;
        set => Put("Referer", value?.ToString());
    }
}

public sealed class HttpResponseHeaders : HttpHeaders
{
    internal HttpResponseHeaders()
    {
    }

    public HttpHeaderValueCollection<AuthenticationHeaderValue> WwwAuthenticate => new(this, "WWW-Authenticate", AuthenticationHeaderValue.Parse);
    public HttpHeaderValueCollection<ProductInfoHeaderValue> Server => new(this, "Server", ProductInfoHeaderValue.Parse, ' ');

    public EntityTagHeaderValue? ETag
    {
        get => First("ETag") is { } v ? EntityTagHeaderValue.Parse(v) : null;
        set => Put("ETag", value?.ToString());
    }

    public Uri? Location
    {
        get => First("Location") is { } v ? new Uri(v, UriKind.RelativeOrAbsolute) : null;
        set => Put("Location", value?.ToString());
    }

    public CacheControlHeaderValue? CacheControl
    {
        get => First("Cache-Control") is { } v ? CacheControlHeaderValue.Parse(v) : null;
        set => Put("Cache-Control", value?.ToString());
    }

    public RetryConditionHeaderValue? RetryAfter
    {
        get => First("Retry-After") is not { } v ? null
            : int.TryParse(v, out var seconds) ? new RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds))
            : Lexer.Date(v) is { } date ? new RetryConditionHeaderValue(date) : null;
        set => Put("Retry-After", value?.ToString());
    }

    public DateTimeOffset? Date
    {
        get => Lexer.Date(First("Date"));
        set => Put("Date", value is { } v ? Lexer.Date(v) : null);
    }

    public TimeSpan? Age
    {
        get => int.TryParse(First("Age"), out var seconds) ? TimeSpan.FromSeconds(seconds) : null;
        set => Put("Age", value is { } v ? ((long)v.TotalSeconds).ToString(CultureInfo.InvariantCulture) : null);
    }
}

public sealed class HttpContentHeaders : HttpHeaders
{
    private readonly HttpContent? _content;

    internal HttpContentHeaders(HttpContent? content) => _content = content;

    private protected override bool Content => true;

    public MediaTypeHeaderValue? ContentType
    {
        get => _type ??= MediaTypeHeaderValue.TryParse(First("Content-Type"), out var parsed) ? parsed : null;
        set
        {
            _type = null;
            Put("Content-Type", value?.ToString());
        }
    }

    // The same object each time, or `ContentType.CharSet = "x"` would be lost;
    // Flush writes back what was changed in it.
    private MediaTypeHeaderValue? _type;

    internal override void Flush()
    {
        if (_type is not null && Contains("Content-Type")) Put("Content-Type", _type.ToString());
    }

    public long? ContentLength
    {
        get => long.TryParse(First("Content-Length"), out var n) ? n : _content?.KnownLength();
        set => Put("Content-Length", value?.ToString(CultureInfo.InvariantCulture));
    }

    public ContentDispositionHeaderValue? ContentDisposition
    {
        get => First("Content-Disposition") is { } v ? ContentDispositionHeaderValue.Parse(v) : null;
        set => Put("Content-Disposition", value?.ToString());
    }

    public ICollection<string> ContentEncoding => new HttpHeaderValueCollection<string>(this, "Content-Encoding", s => s);
    public ICollection<string> ContentLanguage => new HttpHeaderValueCollection<string>(this, "Content-Language", s => s);
    public ICollection<string> Allow => new HttpHeaderValueCollection<string>(this, "Allow", s => s);

    public Uri? ContentLocation
    {
        get => First("Content-Location") is { } v ? new Uri(v, UriKind.RelativeOrAbsolute) : null;
        set => Put("Content-Location", value?.ToString());
    }

    public DateTimeOffset? LastModified
    {
        get => Lexer.Date(First("Last-Modified"));
        set => Put("Last-Modified", value is { } v ? Lexer.Date(v) : null);
    }

    public DateTimeOffset? Expires
    {
        get => Lexer.Date(First("Expires"));
        set => Put("Expires", value is { } v ? Lexer.Date(v) : null);
    }
}
