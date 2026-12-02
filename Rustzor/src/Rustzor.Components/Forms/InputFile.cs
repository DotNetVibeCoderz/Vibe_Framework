using Microsoft.AspNetCore.Components.Rendering;
using Rustzor.Interop;

namespace Microsoft.AspNetCore.Components.Forms;

/// <summary>A file the user chose.</summary>
public interface IBrowserFile
{
    string Name { get; }
    DateTimeOffset LastModified { get; }
    long Size { get; }
    string ContentType { get; }

    /// <summary>The content, read from the browser in pieces, and only asynchronously.</summary>
    /// <param name="maxAllowedSize">A larger file throws: it would all end up in memory. 500 KB unless given.</param>
    Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default);
}

public static class BrowserFileExtensions
{
    /// <summary>The image made to fit in <paramref name="maxWidth"/> by <paramref name="maxHeight"/>, by the browser, as <c>image/jpeg</c> or such.</summary>
    public static async ValueTask<IBrowserFile> RequestImageFileAsync(this IBrowserFile browserFile, string format, int maxWidth, int maxHeight)
    {
        if (browserFile is not BrowserFile file) throw new ArgumentException("Cannot perform this operation on custom IBrowserFile implementations.", nameof(browserFile));
        return new BrowserFile(await Js.CallAsync("file.image", Js.Args("id", file.Id, "format", format, "width", maxWidth, "height", maxHeight)));
    }
}

public sealed class InputFileChangeEventArgs(IReadOnlyList<IBrowserFile> files) : EventArgs
{
    public int FileCount => files.Count;

    public IBrowserFile File => files.Count switch
    {
        1 => files[0],
        0 => throw new InvalidOperationException("No file was supplied."),
        _ => throw new InvalidOperationException("More than one file was supplied. Call GetMultipleFiles instead."),
    };

    public IReadOnlyList<IBrowserFile> GetMultipleFiles(int maximumFileCount = 10)
    {
        if (files.Count > maximumFileCount)
            throw new InvalidOperationException($"The maximum number of files accepted is {maximumFileCount}, but {files.Count} were supplied.");
        return files;
    }
}

internal sealed class BrowserFile(JsonValue file) : IBrowserFile
{
    public int Id { get; } = file["id"].AsInt();
    public string Name { get; } = file["name"].AsString();
    public DateTimeOffset LastModified { get; } = DateTimeOffset.FromUnixTimeMilliseconds(file["modified"].AsLong());
    public long Size { get; } = file["size"].AsLong();
    public string ContentType { get; } = file["type"].AsString();

    public Stream OpenReadStream(long maxAllowedSize, CancellationToken cancellationToken)
    {
        if (Size > maxAllowedSize) throw new IOException($"Supplied file with size {Size} bytes exceeds the maximum of {maxAllowedSize} bytes.");
        return new BrowserFileStream(this, cancellationToken);
    }
}

internal sealed class BrowserFileStream(BrowserFile file, CancellationToken cancelled) : Stream
{
    private const int PieceSize = 256 * 1024;

    private byte[] _piece = [];
    private long _pieceAt;
    private long _position;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => file.Size;

    public override long Position
    {
        get => _position;
        set => throw new NotSupportedException();
    }

    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        cancelled.ThrowIfCancellationRequested();
        cancellationToken.ThrowIfCancellationRequested();
        if (_position >= file.Size || count == 0) return 0;
        if (_position >= _pieceAt + _piece.Length)
        {
            var read = await Js.CallAsync("file.read", Js.Args("id", file.Id, "at", _position, "count", PieceSize));
            _piece = Convert.FromBase64String(read.AsString());
            _pieceAt = _position;
            if (_piece.Length == 0) return 0;
        }
        var from = (int)(_position - _pieceAt);
        var n = Math.Min(count, _piece.Length - from);
        Array.Copy(_piece, from, buffer, offset, n);
        _position += n;
        return n;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var bytes = new byte[buffer.Length];
        var n = await ReadAsync(bytes, 0, bytes.Length, cancellationToken);
        bytes.AsSpan(0, n).CopyTo(buffer.Span);
        return n;
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException("A browser file cannot be read synchronously. Use ReadAsync.");

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>A file input whose files C# can read. <c>multiple</c> and <c>accept</c> are attributes as usual.</summary>
public class InputFile : ComponentBase, IDisposable
{
    private ElementReference _input;
    private int _callback;
    private List<IBrowserFile> _files = new();

    [Parameter] public EventCallback<InputFileChangeEventArgs> OnChange { get; set; }
    [Parameter(CaptureUnmatchedValues = true)] public IReadOnlyDictionary<string, object>? AdditionalAttributes { get; set; }

    public ElementReference? Element => _input.IsEmpty ? null : _input;

    protected override void OnAfterRender(bool firstRender)
    {
        if (!firstRender || !Js.IsBrowser) return;
        _callback = Callbacks.Register(Chosen);
        Js.Send("file.watch", Js.Args("el", _input.Id, "id", _callback));
    }

    private void Chosen(JsonValue files)
    {
        // The last choice's are let go: an app that wants to keep one has read it.
        Release();
        _files = files.Items.Select(f => (IBrowserFile)new BrowserFile(f)).ToList();
        _ = Run();
    }

    private async Task Run()
    {
        try
        {
            await OnChange.InvokeAsync(new InputFileChangeEventArgs(_files));
        }
        catch (Exception e)
        {
            await DispatchExceptionAsync(e);
        }
    }

    private void Release()
    {
        if (_files.Count == 0) return;
        Js.Send("file.release", w =>
        {
            w.BeginObject().Name("ids").BeginArray();
            foreach (var f in _files) w.Number(((BrowserFile)f).Id);
            w.EndArray().EndObject();
        });
        _files = new List<IBrowserFile>();
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "input");
        builder.AddMultipleAttributes(1, AdditionalAttributes!);
        builder.AddAttribute(2, "type", "file");
        builder.AddElementReferenceCapture(3, e => _input = e);
        builder.CloseElement();
    }

    void IDisposable.Dispose()
    {
        if (_callback == 0) return;
        Release();
        Callbacks.Unregister(_callback);
    }
}
