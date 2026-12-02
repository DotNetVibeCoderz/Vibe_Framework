using Microsoft.AspNetCore.Components.Rendering;

namespace Microsoft.AspNetCore.Components.Sections
{
    /// <summary>Who shows a section and who has something for it.</summary>
    internal static class SectionRegistry
    {
        private static readonly Dictionary<object, SectionOutlet> Outlets = new();
        private static readonly Dictionary<object, List<SectionContent>> Contents = new();

        public static void Add(object id, SectionOutlet outlet)
        {
            if (Outlets.ContainsKey(id)) throw new InvalidOperationException("There is already a subscriber to the content with the given section ID '" + id + "'.");
            Outlets[id] = outlet;
        }

        public static void Remove(object id, SectionOutlet outlet)
        {
            if (Outlets.TryGetValue(id, out var o) && ReferenceEquals(o, outlet)) Outlets.Remove(id);
        }

        public static void Add(object id, SectionContent content, bool isDefault)
        {
            if (!Contents.TryGetValue(id, out var list)) Contents[id] = list = new List<SectionContent>();
            if (isDefault) list.Insert(0, content);
            else list.Add(content);
        }

        public static void Remove(object id, SectionContent content)
        {
            if (!Contents.TryGetValue(id, out var list) || !list.Remove(content)) return;
            Changed(id);
        }

        /// <summary>What is shown: the latest that has come and not gone.</summary>
        public static SectionContent? Current(object id) => Contents.TryGetValue(id, out var list) && list.Count > 0 ? list[^1] : null;

        public static void Changed(object id)
        {
            if (Outlets.TryGetValue(id, out var outlet)) outlet.ContentChanged();
        }
    }

    /// <summary>Where the <see cref="SectionContent"/> with the same name is shown, such as a layout's toolbar.</summary>
    /// <remarks>The content is rendered here: a <c>[CascadingParameter]</c> in it looks up from the outlet.</remarks>
    public sealed class SectionOutlet : ComponentBase, IDisposable
    {
        private object? _id;

        [Parameter] public string? SectionName { get; set; }
        [Parameter] public object? SectionId { get; set; }

        protected override void OnParametersSet()
        {
            var id = Identify(SectionName, SectionId, nameof(SectionOutlet));
            if (Equals(id, _id)) return;
            if (_id is not null) SectionRegistry.Remove(_id, this);
            SectionRegistry.Add(id, this);
            _id = id;
        }

        internal static object Identify(string? name, object? id, string component)
        {
            if (name is not null && id is not null) throw new InvalidOperationException($"{component} requires that 'SectionName' and 'SectionId' cannot both have non-null values.");
            return name ?? id ?? throw new InvalidOperationException($"{component} requires a non-null value either for 'SectionName' or 'SectionId'.");
        }

        internal void ContentChanged() => StateHasChanged();

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            var content = SectionRegistry.Current(_id!);
            if (content?.ChildContent is null) return;
            builder.OpenComponent<SectionBody>(0);
            builder.AddComponentParameter(1, "ChildContent", content.ChildContent);
            // Another page's content is other components, however alike it looks.
            builder.SetKey(content);
            builder.CloseComponent();
        }

        void IDisposable.Dispose()
        {
            if (_id is not null) SectionRegistry.Remove(_id, this);
        }
    }

    internal sealed class SectionBody : ComponentBase
    {
        [Parameter] public RenderFragment? ChildContent { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, ChildContent);
    }

    /// <summary>Content for the <see cref="SectionOutlet"/> with the same name. With several, the latest is shown.</summary>
    public sealed class SectionContent : ComponentBase, IDisposable
    {
        private object? _id;

        [Parameter] public string? SectionName { get; set; }
        [Parameter] public object? SectionId { get; set; }
        [Parameter] public RenderFragment? ChildContent { get; set; }

        /// <summary>What there is when nothing else has been given.</summary>
        internal bool IsDefault { get; init; }

        protected override void OnParametersSet()
        {
            var id = SectionOutlet.Identify(SectionName, SectionId, nameof(SectionContent));
            if (!Equals(id, _id))
            {
                if (_id is not null) SectionRegistry.Remove(_id, this);
                SectionRegistry.Add(id, this, IsDefault);
                _id = id;
            }
            SectionRegistry.Changed(id);
        }

        void IDisposable.Dispose()
        {
            if (_id is not null) SectionRegistry.Remove(_id, this);
        }
    }
}

namespace Microsoft.AspNetCore.Components.Web
{
    using Microsoft.AspNetCore.Components.Sections;

    /// <summary>
    /// Shows what <see cref="HeadContent"/> gives, in the page's head:
    /// <c>builder.RootComponents.Add&lt;HeadOutlet&gt;("head::after")</c>.
    /// </summary>
    /// <remarks><see cref="PageTitle"/> sets the document's title by itself and does not need this.</remarks>
    public sealed class HeadOutlet : ComponentBase
    {
        internal static readonly object Section = new();

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<SectionOutlet>(0);
            builder.AddComponentParameter(1, "SectionId", Section);
            builder.CloseComponent();
        }
    }

    /// <summary>Elements for the page's head while this is rendered, such as a description. Needs a <see cref="HeadOutlet"/>.</summary>
    public sealed class HeadContent : ComponentBase
    {
        [Parameter] public RenderFragment? ChildContent { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<SectionContent>(0);
            builder.AddComponentParameter(1, "SectionId", HeadOutlet.Section);
            builder.AddComponentParameter(2, "ChildContent", ChildContent);
            builder.CloseComponent();
        }
    }
}
