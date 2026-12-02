using System.Globalization;
using Microsoft.AspNetCore.Components.Rendering;
using Rustzor.Interop;

namespace Microsoft.AspNetCore.Components.Web.Virtualization;

/// <summary>The items <see cref="Virtualize{TItem}"/> wants.</summary>
public readonly struct ItemsProviderRequest(int startIndex, int count, CancellationToken cancellationToken)
{
    public int StartIndex { get; } = startIndex;
    public int Count { get; } = count;
    public CancellationToken CancellationToken { get; } = cancellationToken;
}

public readonly struct ItemsProviderResult<TItem>(IEnumerable<TItem> items, int totalItemCount)
{
    public IEnumerable<TItem> Items { get; } = items;
    public int TotalItemCount { get; } = totalItemCount;
}

public delegate ValueTask<ItemsProviderResult<TItem>> ItemsProviderDelegate<TItem>(ItemsProviderRequest request);

public readonly struct PlaceholderContext(int index, float size = 0f)
{
    public int Index { get; } = index;
    public float Size { get; } = size;
}

/// <summary>
/// Renders the part of a long list that is in sight, with empty space for the
/// rest, so a hundred thousand rows cost what thirty do. Every item has to be
/// as high as the others.
/// </summary>
public sealed class Virtualize<TItem> : ComponentBase, IDisposable
{
    private ElementReference _before;
    private ElementReference _after;
    private int _callback;
    private int _itemsBefore;
    private int _capacity;
    private int _itemCount;
    private int _loadedStart;
    private int _renderedItems;
    private int _renderedPlaceholders;
    private float _itemSize;
    private IReadOnlyList<TItem>? _loaded;
    private CancellationTokenSource? _loading;
    private Exception? _failure;

    [Parameter] public RenderFragment<TItem>? ChildContent { get; set; }
    [Parameter] public RenderFragment<TItem>? ItemContent { get; set; }
    [Parameter] public RenderFragment<PlaceholderContext>? Placeholder { get; set; }
    [Parameter] public RenderFragment? EmptyContent { get; set; }

    /// <summary>An item's height in pixels, until one has been measured.</summary>
    [Parameter] public float ItemSize { get; set; } = 50f;

    [Parameter] public ItemsProviderDelegate<TItem>? ItemsProvider { get; set; }
    [Parameter] public ICollection<TItem>? Items { get; set; }

    /// <summary>Items rendered beyond each edge, so a small scroll needs no render.</summary>
    [Parameter] public int OverscanCount { get; set; } = 15;

    /// <summary>The element that keeps the space: <c>tr</c> in a table body.</summary>
    [Parameter] public string SpacerElement { get; set; } = "div";

    [Parameter] public int MaxItemCount { get; set; } = int.MaxValue;

    /// <summary>Asks for the items in sight again. Follow it with <c>StateHasChanged</c> when the caller is not handling an event.</summary>
    public Task RefreshDataAsync() => Load(false);

    protected override void OnParametersSet()
    {
        if (ItemSize <= 0) throw new InvalidOperationException("Virtualize<TItem> requires a positive value for parameter 'ItemSize'.");
        if (_itemSize <= 0) _itemSize = ItemSize;
        if (ItemsProvider is not null && Items is not null)
            throw new InvalidOperationException("Virtualize<TItem> can only accept one item source from its parameters. Do not supply both 'Items' and 'ItemsProvider'.");
        if (ItemsProvider is null && Items is null)
            throw new InvalidOperationException("Virtualize<TItem> requires either the 'Items' or 'ItemsProvider' parameters to be specified and non-null.");
        // The list may be the same object with other items.
        if (Items is not null) _ = Load(false);
    }

    protected override void OnAfterRender(bool firstRender)
    {
        if (!firstRender || !Js.IsBrowser) return;
        _callback = Callbacks.Register(OnSpacer);
        Js.Send("virtual.watch", Js.Args("before", _before.Id, "after", _after.Id, "id", _callback));
    }

    private void OnSpacer(JsonValue m)
    {
        var (spacer, items, view) = ((float)m[1].AsDouble(), (float)m[2].AsDouble(), (float)m[3].AsDouble());
        if (_renderedItems > 0) _itemSize = (items - _renderedPlaceholders * _itemSize) / _renderedItems;
        if (_itemSize <= 0) _itemSize = ItemSize;
        var capacity = Math.Min(MaxItemCount, (int)MathF.Ceiling(view / _itemSize) + 2 * OverscanCount);
        var hidden = Math.Max(0, (int)MathF.Floor(spacer / _itemSize) - OverscanCount);
        int before;
        if (m[0].AsInt() == 0)
        {
            // Its space is in sight, so it has to move by one at least.
            before = hidden;
            if (before == _itemsBefore && before > 0) before--;
        }
        else
        {
            before = Math.Max(0, _itemCount - hidden - capacity);
            if (before == _itemsBefore && before < _itemCount - capacity) before++;
        }
        if (before + capacity > _itemCount) before = Math.Max(0, _itemCount - capacity);
        if (before == _itemsBefore && capacity == _capacity) return;
        _itemsBefore = before;
        _capacity = capacity;
        _ = Load(true);
    }

    private async Task Load(bool render)
    {
        _loading?.Cancel();
        if (Items is { } items)
        {
            _itemCount = items.Count;
            if (_itemsBefore + _capacity > _itemCount) _itemsBefore = Math.Max(0, _itemCount - _capacity);
            _loaded = items as IReadOnlyList<TItem> ?? items.Skip(_itemsBefore).Take(_capacity).ToList();
            _loadedStart = ReferenceEquals(_loaded, items) ? 0 : _itemsBefore;
            if (render) StateHasChanged();
            return;
        }
        var cancel = _loading = new CancellationTokenSource();
        try
        {
            var start = _itemsBefore;
            var pending = ItemsProvider!(new ItemsProviderRequest(start, _capacity, cancel.Token));
            // Placeholders in the meantime.
            if (!pending.IsCompleted && render) StateHasChanged();
            var result = await pending;
            if (cancel.IsCancellationRequested) return;
            _itemCount = result.TotalItemCount;
            _loaded = result.Items as IReadOnlyList<TItem> ?? result.Items.ToList();
            _loadedStart = start;
            if (render) StateHasChanged();
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
        }
        catch (Exception e) when (render)
        {
            // Thrown by the render, as the app's own exceptions are.
            _failure = e;
            StateHasChanged();
        }
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        if (_failure is { } failure)
        {
            _failure = null;
            throw failure;
        }
        var template = ItemContent ?? ChildContent;
        Spacer(builder, 0, _itemsBefore, e => _before = e);

        var last = Math.Min(_itemsBefore + _capacity, _itemCount);
        _renderedItems = 0;
        _renderedPlaceholders = 0;
        if (_loaded is not null && _itemCount == 0 && EmptyContent is not null) builder.AddContent(4, EmptyContent);
        builder.OpenRegion(5);
        for (var i = _itemsBefore; i < last; i++)
        {
            var at = i - _loadedStart;
            if (_loaded is not null && at >= 0 && at < _loaded.Count)
            {
                if (template is not null) builder.AddContent(0, template, _loaded[at]);
                _renderedItems++;
                continue;
            }
            _renderedPlaceholders++;
            if (Placeholder is not null)
            {
                builder.AddContent(1, Placeholder, new PlaceholderContext(i, _itemSize));
                continue;
            }
            builder.OpenElement(2, SpacerElement);
            builder.AddAttribute(3, "style", Height(1));
            builder.CloseElement();
        }
        builder.CloseRegion();

        Spacer(builder, 6, _itemCount - last, e => _after = e);
    }

    private void Spacer(RenderTreeBuilder builder, int sequence, int items, Action<ElementReference> capture)
    {
        builder.OpenElement(sequence, SpacerElement);
        builder.AddAttribute(sequence + 1, "style", Height(Math.Max(0, items)));
        builder.AddAttribute(sequence + 2, "aria-hidden", "true");
        builder.AddElementReferenceCapture(sequence + 3, capture);
        builder.CloseElement();
    }

    private string Height(int items) => "height: " + ((double)(items * _itemSize)).ToString("0.###", CultureInfo.InvariantCulture) + "px; flex-shrink: 0;";

    void IDisposable.Dispose()
    {
        _loading?.Cancel();
        if (_callback == 0) return;
        Js.Send("virtual.stop", Js.Args("id", _callback));
        Callbacks.Unregister(_callback);
    }
}
