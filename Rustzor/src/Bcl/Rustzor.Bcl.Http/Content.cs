using System.Collections;
using System.Net.Http.Headers;
using System.Text;

namespace System.Net
{
    /// <summary>Here for the signature of <see cref="Http.HttpContent.SerializeToStreamAsync(Stream, TransportContext?)"/>; always null.</summary>
    public abstract class TransportContext
    {
    }
}

namespace System.Net.Http
{
    public abstract class HttpContent : IDisposable
    {
        private HttpContentHeaders? _headers;
        private byte[]? _buffer;

        public HttpContentHeaders Headers => _headers ??= new HttpContentHeaders(this);

        protected abstract Task SerializeToStreamAsync(Stream stream, TransportContext? context);
        protected virtual Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken) => SerializeToStreamAsync(stream, context);
        protected internal abstract bool TryComputeLength(out long length);

        /// <summary>The body as text, when that is what it was made from: the browser is given it as it is.</summary>
        internal virtual string? Text => null;

        /// <summary>The body as it arrives, instead of collected first.</summary>
        private protected virtual Stream? Arriving => null;

        internal long? KnownLength() => _buffer is not null ? _buffer.Length : TryComputeLength(out var length) ? length : null;

        public Task LoadIntoBufferAsync() => LoadIntoBufferAsync(CancellationToken.None);
        public Task LoadIntoBufferAsync(long maxBufferSize) => LoadIntoBufferAsync(CancellationToken.None);
        public Task LoadIntoBufferAsync(CancellationToken cancellationToken) => ReadAsByteArrayAsync(cancellationToken);

        public Task<byte[]> ReadAsByteArrayAsync() => ReadAsByteArrayAsync(CancellationToken.None);

        public async Task<byte[]> ReadAsByteArrayAsync(CancellationToken cancellationToken)
        {
            if (_buffer is not null) return _buffer;
            using var all = new MemoryStream();
            await SerializeToStreamAsync(all, null, cancellationToken);
            return _buffer = all.ToArray();
        }

        public Task<string> ReadAsStringAsync() => ReadAsStringAsync(CancellationToken.None);

        public async Task<string> ReadAsStringAsync(CancellationToken cancellationToken)
        {
            if (Text is { } text) return text;
            var bytes = await ReadAsByteArrayAsync(cancellationToken);
            var skip = bytes is [0xEF, 0xBB, 0xBF, ..] ? 3 : 0;
            var charSet = Headers.ContentType?.CharSet?.Trim('"');
            Encoding encoding;
            try
            {
                encoding = string.IsNullOrEmpty(charSet) || skip > 0 ? Encoding.UTF8 : Encoding.GetEncoding(charSet);
            }
            catch (ArgumentException e)
            {
                throw new InvalidOperationException("The character set provided in ContentType is invalid. Cannot read content as string using an invalid character set.", e);
            }
            return encoding.GetString(bytes, skip, bytes.Length - skip);
        }

        public Task<Stream> ReadAsStreamAsync() => ReadAsStreamAsync(CancellationToken.None);

        public async Task<Stream> ReadAsStreamAsync(CancellationToken cancellationToken)
        {
            if (_buffer is null && Arriving is { } stream) return stream;
            return new MemoryStream(await ReadAsByteArrayAsync(cancellationToken), false);
        }

        public Task CopyToAsync(Stream stream) => CopyToAsync(stream, null, CancellationToken.None);
        public Task CopyToAsync(Stream stream, CancellationToken cancellationToken) => CopyToAsync(stream, null, cancellationToken);
        public Task CopyToAsync(Stream stream, TransportContext? context) => CopyToAsync(stream, context, CancellationToken.None);

        public Task CopyToAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(stream);
            return _buffer is not null ? stream.WriteAsync(_buffer, 0, _buffer.Length, cancellationToken) : SerializeToStreamAsync(stream, context, cancellationToken);
        }

        protected virtual void Dispose(bool disposing)
        {
        }

        public void Dispose() => Dispose(true);
    }

    public class ByteArrayContent : HttpContent
    {
        private readonly byte[] _content;
        private readonly int _offset;
        private readonly int _count;

        public ByteArrayContent(byte[] content) : this(content, 0, content?.Length ?? 0)
        {
        }

        public ByteArrayContent(byte[] content, int offset, int count)
        {
            ArgumentNullException.ThrowIfNull(content);
            if (offset < 0 || offset > content.Length) throw new ArgumentOutOfRangeException(nameof(offset));
            if (count < 0 || count > content.Length - offset) throw new ArgumentOutOfRangeException(nameof(count));
            _content = content;
            _offset = offset;
            _count = count;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(_content, _offset, _count);

        protected internal override bool TryComputeLength(out long length)
        {
            length = _count;
            return true;
        }
    }

    public class ReadOnlyMemoryContent(ReadOnlyMemory<byte> content) : ByteArrayContent(content.ToArray());

    public class StringContent : ByteArrayContent
    {
        private readonly string? _text;

        public StringContent(string content) : this(content, null, (string?)null)
        {
        }

        public StringContent(string content, MediaTypeHeaderValue? mediaType) : this(content, null, mediaType)
        {
        }

        public StringContent(string content, Encoding? encoding) : this(content, encoding, (string?)null)
        {
        }

        public StringContent(string content, Encoding? encoding, string? mediaType)
            : this(content, encoding, new MediaTypeHeaderValue(mediaType ?? "text/plain", (encoding ?? Encoding.UTF8).WebName))
        {
        }

        public StringContent(string content, Encoding? encoding, MediaTypeHeaderValue? mediaType) : base((encoding ?? Encoding.UTF8).GetBytes(content))
        {
            if (encoding is null || encoding.CodePage == Encoding.UTF8.CodePage) _text = content;
            Headers.ContentType = mediaType ?? new MediaTypeHeaderValue("text/plain", (encoding ?? Encoding.UTF8).WebName);
        }

        internal override string? Text => _text;
    }

    public class FormUrlEncodedContent : ByteArrayContent
    {
        private readonly string _text;

        public FormUrlEncodedContent(IEnumerable<KeyValuePair<string?, string?>> nameValueCollection) : this(Encode(nameValueCollection))
        {
        }

        private FormUrlEncodedContent(string text) : base(Encoding.UTF8.GetBytes(text))
        {
            _text = text;
            Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded");
        }

        internal override string Text => _text;

        private static string Encode(IEnumerable<KeyValuePair<string?, string?>> pairs)
        {
            ArgumentNullException.ThrowIfNull(pairs);
            var b = new StringBuilder();
            foreach (var (name, value) in pairs)
            {
                if (b.Length > 0) b.Append('&');
                b.Append(Escape(name)).Append('=').Append(Escape(value));
            }
            return b.ToString();
        }

        private static string Escape(string? text) => string.IsNullOrEmpty(text) ? "" : Uri.EscapeDataString(text).Replace("%20", "+");
    }

    public class StreamContent : HttpContent
    {
        private readonly Stream _content;

        public StreamContent(Stream content)
        {
            ArgumentNullException.ThrowIfNull(content);
            _content = content;
        }

        public StreamContent(Stream content, int bufferSize) : this(content)
        {
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => _content.CopyToAsync(stream);

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken) =>
            _content.CopyToAsync(stream, cancellationToken);

        private protected override Stream Arriving => _content;

        protected internal override bool TryComputeLength(out long length)
        {
            length = _content.CanSeek ? _content.Length - _content.Position : 0;
            return _content.CanSeek;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _content.Dispose();
        }
    }

    /// <summary>What a response without a body has.</summary>
    internal sealed class EmptyContent : ByteArrayContent
    {
        internal EmptyContent() : base([])
        {
        }
    }

    public class MultipartContent : HttpContent, IEnumerable<HttpContent>
    {
        private readonly List<HttpContent> _parts = [];
        private readonly string _boundary;

        public MultipartContent() : this("mixed")
        {
        }

        public MultipartContent(string subtype) : this(subtype, Guid.NewGuid().ToString())
        {
        }

        public MultipartContent(string subtype, string boundary)
        {
            if (string.IsNullOrWhiteSpace(boundary)) throw new ArgumentException("The value cannot be an empty string or composed entirely of whitespace.", nameof(boundary));
            _boundary = boundary;
            var type = new MediaTypeHeaderValue("multipart/" + subtype);
            type.Parameters.Add(new NameValueHeaderValue("boundary", "\"" + boundary + "\""));
            Headers.ContentType = type;
        }

        public virtual void Add(HttpContent content)
        {
            ArgumentNullException.ThrowIfNull(content);
            _parts.Add(content);
        }

        private string Head(HttpContent part, bool first)
        {
            part.Headers.Flush();
            var b = new StringBuilder();
            b.Append(first ? "--" : "\r\n--").Append(_boundary).Append("\r\n").Append(part.Headers).Append("\r\n");
            return b.ToString();
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            for (var i = 0; i < _parts.Count; i++)
            {
                var head = Encoding.UTF8.GetBytes(Head(_parts[i], i == 0));
                await stream.WriteAsync(head, 0, head.Length, cancellationToken);
                await _parts[i].CopyToAsync(stream, cancellationToken);
            }
            var tail = Encoding.UTF8.GetBytes((_parts.Count == 0 ? "--" + _boundary + "\r\n" : "") + "\r\n--" + _boundary + "--\r\n");
            await stream.WriteAsync(tail, 0, tail.Length, cancellationToken);
        }

        protected internal override bool TryComputeLength(out long length)
        {
            length = _boundary.Length + 8 + (_parts.Count == 0 ? _boundary.Length + 4 : 0);
            for (var i = 0; i < _parts.Count; i++)
            {
                if (_parts[i].KnownLength() is not { } known) return false;
                length += Encoding.UTF8.GetByteCount(Head(_parts[i], i == 0)) + known;
            }
            return true;
        }

        public IEnumerator<HttpContent> GetEnumerator()
        {
            foreach (var part in _parts) yield return part;
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        protected override void Dispose(bool disposing)
        {
            foreach (var part in _parts) part.Dispose();
            _parts.Clear();
        }
    }

    public class MultipartFormDataContent : MultipartContent
    {
        public MultipartFormDataContent() : base("form-data")
        {
        }

        public MultipartFormDataContent(string boundary) : base("form-data", boundary)
        {
        }

        public override void Add(HttpContent content)
        {
            ArgumentNullException.ThrowIfNull(content);
            content.Headers.ContentDisposition ??= new ContentDispositionHeaderValue("form-data");
            base.Add(content);
        }

        public void Add(HttpContent content, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("The value cannot be an empty string or composed entirely of whitespace.", nameof(name));
            content.Headers.ContentDisposition ??= new ContentDispositionHeaderValue("form-data") { Name = name };
            base.Add(content);
        }

        public void Add(HttpContent content, string name, string fileName)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("The value cannot be an empty string or composed entirely of whitespace.", nameof(name));
            if (string.IsNullOrWhiteSpace(fileName)) throw new ArgumentException("The value cannot be an empty string or composed entirely of whitespace.", nameof(fileName));
            content.Headers.ContentDisposition ??= new ContentDispositionHeaderValue("form-data") { Name = name, FileName = fileName, FileNameStar = fileName };
            base.Add(content);
        }
    }
}
