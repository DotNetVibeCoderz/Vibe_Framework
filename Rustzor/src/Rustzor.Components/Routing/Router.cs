using System.Globalization;
using System.Reflection;
using Microsoft.AspNetCore.Components.Rendering;
using Rustzor.Interop;

namespace Microsoft.AspNetCore.Components
{
    /// <summary>The page a URL resolved to, and the values its template captured.</summary>
    public sealed class RouteData
    {
        public RouteData(Type pageType, IReadOnlyDictionary<string, object?> routeValues)
        {
            PageType = pageType;
            RouteValues = routeValues;
        }

        public Type PageType { get; }
        public IReadOnlyDictionary<string, object?> RouteValues { get; }
        public string? Template { get; init; }
    }

    /// <summary>Renders a page inside its layout.</summary>
    public class RouteView : ComponentBase
    {
        [Parameter] public RouteData RouteData { get; set; } = null!;
        [Parameter] public Type? DefaultLayout { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            var layout = LayoutOf(RouteData.PageType) ?? DefaultLayout;
            RenderFragment page = RenderPage;
            if (layout is null)
            {
                page(builder);
                return;
            }
            // Layouts nest: a layout may itself have a [Layout].
            var chain = new List<Type>();
            for (var l = layout; l is not null && !chain.Contains(l); l = LayoutOf(l)) chain.Add(l);
            RenderFragment body = page;
            for (var i = 0; i < chain.Count; i++)
            {
                var layoutType = chain[i];
                var inner = body;
                body = b =>
                {
                    b.OpenComponent(0, layoutType);
                    b.AddComponentParameter(1, "Body", inner);
                    b.CloseComponent();
                };
            }
            body(builder);
        }

        private void RenderPage(RenderTreeBuilder b)
        {
            b.OpenComponent(0, RouteData.PageType);
            foreach (var kv in RouteData.RouteValues)
            {
                var value = kv.Value;
                if (value is null && ComponentDescriptor.For(RouteData.PageType).FindParameter(kv.Key) is { } p) value = ValueText.Default(p.PropertyType);
                b.AddComponentParameter(1, kv.Key, value);
            }
            b.CloseComponent();
        }

        internal static Type? LayoutOf(Type type)
        {
            foreach (var a in type.GetCustomAttributes(typeof(LayoutAttribute), true))
                if (a is LayoutAttribute la) return la.LayoutType;
            return null;
        }
    }

    /// <summary>Renders an arbitrary fragment inside a layout.</summary>
    public class LayoutView : ComponentBase
    {
        [Parameter] public Type? Layout { get; set; }
        [Parameter] public RenderFragment? ChildContent { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (Layout is null)
            {
                builder.AddContent(0, ChildContent);
                return;
            }
            builder.OpenComponent(1, Layout);
            builder.AddComponentParameter(2, "Body", ChildContent);
            builder.CloseComponent();
        }
    }

    /// <summary>Sets the document's title while it is rendered.</summary>
    public class PageTitle : ComponentBase
    {
        [Parameter] public RenderFragment? ChildContent { get; set; }

        protected override void OnParametersSet()
        {
            if (ChildContent is null || !Js.IsBrowser) return;
            var b = new RenderTreeBuilder();
            ChildContent(b);
            var sb = new System.Text.StringBuilder();
            Collect(b.Roots, sb);
            Js.Send("doc.title", w => w.BeginObject().Prop("title", sb.ToString()).EndObject());
        }

        private static void Collect(List<VNode> nodes, System.Text.StringBuilder sb)
        {
            foreach (var n in nodes)
            {
                if (n is VText t) sb.Append(t.Text);
                else if (n is VRegion r) Collect(r.Children, sb);
                else if (n is VElement e) Collect(e.Children, sb);
            }
        }
    }
}

namespace Microsoft.AspNetCore.Components.Routing
{
    /// <summary>
    /// Finds the <c>[Route]</c> pages in an assembly and renders the one the
    /// address matches, or <see cref="NotFound"/>.
    /// </summary>
    public class Router : ComponentBase, IDisposable
    {
        private RouteTable? _table;
        private bool _subscribed;
        private bool _waiting;
        private CancellationTokenSource? _leaving;

        [Inject] private NavigationManager Navigation { get; set; } = null!;

        [Parameter] public Assembly AppAssembly { get; set; } = null!;
        [Parameter] public IEnumerable<Assembly>? AdditionalAssemblies { get; set; }
        [Parameter] public RenderFragment<RouteData>? Found { get; set; }
        [Parameter] public RenderFragment? NotFound { get; set; }

        /// <summary>Shown while <see cref="OnNavigateAsync"/> is at work.</summary>
        [Parameter] public RenderFragment? Navigating { get; set; }

        /// <summary>Runs before a page is shown; its token is cancelled when the user goes elsewhere first.</summary>
        [Parameter] public EventCallback<NavigationContext> OnNavigateAsync { get; set; }
        [Parameter] public Type? NotFoundPage { get; set; }

        protected override void OnParametersSet()
        {
            if (_table is null)
            {
                var assemblies = new List<Assembly> { AppAssembly };
                if (AdditionalAssemblies is not null) assemblies.AddRange(AdditionalAssemblies);
                _table = RouteTable.Build(assemblies);
            }
            if (!_subscribed)
            {
                _subscribed = true;
                Navigation.LocationChanged += OnLocationChanged;
            }
        }

        private void OnLocationChanged(object? sender, LocationChangedEventArgs e) => _ = Go(true);

        protected override async Task OnInitializedAsync()
        {
            if (OnNavigateAsync.HasDelegate) await Go(false);
        }

        private string Path
        {
            get
            {
                var path = Navigation.ToBaseRelativePath(Navigation.Uri);
                var cut = path.IndexOfAny(new[] { '?', '#' });
                return cut >= 0 ? path.Substring(0, cut) : path;
            }
        }

        private async Task Go(bool changed)
        {
            _leaving?.Cancel();
            if (OnNavigateAsync.HasDelegate)
            {
                var leaving = _leaving = new CancellationTokenSource();
                try
                {
                    var work = OnNavigateAsync.InvokeAsync(new NavigationContext(Path, leaving.Token));
                    _waiting = !work.IsCompleted;
                    if (_waiting && Navigating is not null) StateHasChanged();
                    await work;
                }
                catch (OperationCanceledException) when (leaving.IsCancellationRequested)
                {
                }
                catch (Exception e)
                {
                    await DispatchExceptionAsync(e);
                }
                // Gone on to another page meanwhile.
                if (leaving.IsCancellationRequested) return;
                _waiting = false;
            }
            StateHasChanged();
            if (changed && Js.IsBrowser) Js.Send("nav.scrollTop");
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (_waiting && Navigating is not null)
            {
                builder.AddContent(3, Navigating);
                return;
            }
            // The first OnNavigateAsync is still at work, with nothing to show for it.
            if (_table is null || _waiting) return;
            var data = _table.Match(Path);
            if (data is not null && Found is not null)
            {
                builder.AddContent(0, Found(data));
                return;
            }
            if (NotFoundPage is not null)
            {
                builder.OpenComponent(1, NotFoundPage);
                builder.CloseComponent();
                return;
            }
            builder.AddContent(2, NotFound);
        }

        public void Dispose()
        {
            if (_subscribed) Navigation.LocationChanged -= OnLocationChanged;
        }
    }

    public sealed class NavigationContext
    {
        internal NavigationContext(string path, CancellationToken cancellationToken)
        {
            Path = path;
            CancellationToken = cancellationToken;
        }

        public string Path { get; }
        public CancellationToken CancellationToken { get; }
    }

    internal sealed class RouteTable
    {
        private readonly List<RouteEntry> _routes = new();

        public static RouteTable Build(IEnumerable<Assembly> assemblies)
        {
            var table = new RouteTable();
            foreach (var assembly in assemblies)
            {
                foreach (var type in assembly.GetTypes())
                {
                    foreach (var a in type.GetCustomAttributes(typeof(RouteAttribute), false))
                    {
                        if (a is RouteAttribute ra) table._routes.Add(RouteEntry.Parse(ra.Template, type));
                    }
                }
            }
            // Several templates on one page: a parameter the address does not give
            // is put back to its default, or the last address's would stay.
            foreach (var route in table._routes)
                foreach (var other in table._routes)
                    if (other.PageType == route.PageType)
                        foreach (var name in other.Parameters)
                            if (!route.Parameters.Contains(name) && !route.Unused.Contains(name)) route.Unused.Add(name);
            // Most specific first: more literal segments, then fewer optional ones.
            table._routes.Sort((x, y) => y.Score.CompareTo(x.Score));
            return table;
        }

        public RouteData? Match(string path)
        {
            var segments = Split(path);
            foreach (var route in _routes)
            {
                var values = route.TryMatch(segments);
                if (values is not null) return new RouteData(route.PageType, values) { Template = route.Template };
            }
            return null;
        }

        internal static string[] Split(string path)
        {
            var parts = new List<string>();
            foreach (var p in path.Split('/'))
                if (p.Length > 0) parts.Add(System.Uri.UnescapeDataString(p));
            return parts.ToArray();
        }
    }

    internal sealed class RouteEntry
    {
        private sealed class Segment
        {
            public string Literal = "";
            public string? Parameter;
            public string[] Constraints = [];
            public bool Optional;
            public bool CatchAll;
        }

        private readonly List<Segment> _segments = new();

        public readonly List<string> Parameters = new();
        public readonly List<string> Unused = new();

        public string Template { get; private set; } = "";
        public Type PageType { get; private set; } = null!;
        public int Score { get; private set; }

        public static RouteEntry Parse(string template, Type pageType)
        {
            var entry = new RouteEntry { Template = template, PageType = pageType };
            foreach (var raw in template.Split('/'))
            {
                if (raw.Length == 0) continue;
                var s = new Segment();
                if (raw.StartsWith("{") && raw.EndsWith("}"))
                {
                    var inner = raw.Substring(1, raw.Length - 2);
                    if (inner.StartsWith("*"))
                    {
                        s.CatchAll = true;
                        inner = inner.TrimStart('*');
                    }
                    if (inner.EndsWith("?"))
                    {
                        s.Optional = true;
                        inner = inner.Substring(0, inner.Length - 1);
                    }
                    var colon = inner.IndexOf(':');
                    if (colon >= 0)
                    {
                        s.Constraints = RouteConstraint.Split(inner.Substring(colon + 1));
                        foreach (var constraint in s.Constraints) RouteConstraint.Check(constraint, template);
                        inner = inner.Substring(0, colon);
                    }
                    s.Parameter = inner;
                    entry.Parameters.Add(inner);
                    entry.Score += s.CatchAll ? 0 : s.Optional ? 1 : 2 + (s.Constraints.Length == 0 ? 0 : 1);
                }
                else
                {
                    s.Literal = raw;
                    entry.Score += 10;
                }
                entry._segments.Add(s);
            }
            entry.Score = entry.Score * 100 + entry._segments.Count;
            return entry;
        }

        public Dictionary<string, object?>? TryMatch(string[] path)
        {
            var values = new Dictionary<string, object?>();
            foreach (var name in Unused) values[name] = null;
            var i = 0;
            foreach (var s in _segments)
            {
                if (s.CatchAll)
                {
                    var rest = string.Join("/", path, i, path.Length - i);
                    values[s.Parameter!] = rest.Length == 0 ? null : RouteConstraint.Convert(rest, s.Constraints);
                    return rest.Length > 0 && values[s.Parameter!] is null ? null : values;
                }
                if (i >= path.Length)
                {
                    if (s.Parameter is null || !s.Optional) return null;
                    values[s.Parameter] = null;
                    continue;
                }
                if (s.Parameter is null)
                {
                    if (!string.Equals(s.Literal, path[i], StringComparison.OrdinalIgnoreCase)) return null;
                }
                else
                {
                    var converted = RouteConstraint.Convert(path[i], s.Constraints);
                    if (converted is null) return null;
                    values[s.Parameter] = converted;
                }
                i++;
            }
            return i == path.Length ? values : null;
        }
    }

    /// <summary>What comes after the colon in <c>{id:int:min(1)}</c>.</summary>
    internal static class RouteConstraint
    {
        public static string[] Split(string text)
        {
            var parts = new List<string>();
            var depth = 0;
            var from = 0;
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] == '(') depth++;
                else if (text[i] == ')') depth--;
                else if (text[i] == ':' && depth == 0)
                {
                    parts.Add(text.Substring(from, i - from));
                    from = i + 1;
                }
            }
            parts.Add(text.Substring(from));
            return parts.ToArray();
        }

        private static (string Name, string[] Arguments) Read(string constraint)
        {
            var open = constraint.IndexOf('(');
            return open < 0 ? (constraint, []) : (constraint.Substring(0, open), constraint.Substring(open + 1).TrimEnd(')').Split(','));
        }

        /// <summary>A constraint that is not known is an error at the start, not an address that never matches.</summary>
        public static void Check(string constraint, string template)
        {
            if (Read(constraint).Name is "int" or "long" or "double" or "float" or "decimal" or "bool" or "datetime" or "guid" or "alpha" or "required"
                or "file" or "nonfile" or "min" or "max" or "range" or "length" or "minlength" or "maxlength") return;
            throw new InvalidOperationException($"Unsupported constraint '{constraint}' in route '{template}'.");
        }

        /// <summary>The value for the page's parameter, or null when it does not meet a constraint.</summary>
        public static object? Convert(string text, string[] constraints)
        {
            object value = text;
            foreach (var constraint in constraints)
            {
                var (name, arguments) = Read(constraint);
                var type = name switch
                {
                    "int" => typeof(int),
                    "long" => typeof(long),
                    "double" => typeof(double),
                    "float" => typeof(float),
                    "decimal" => typeof(decimal),
                    "bool" => typeof(bool),
                    "datetime" => typeof(DateTime),
                    "guid" => typeof(Guid),
                    _ => null,
                };
                if (type is not null)
                {
                    if (!ValueText.TryParse(text, type, null, out var converted)) return null;
                    value = converted!;
                    continue;
                }
                long Number(int n) => long.Parse(arguments[n].Trim(), CultureInfo.InvariantCulture);
                var isNumber = long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number);
                var met = name switch
                {
                    "alpha" => text.All(char.IsAsciiLetter),
                    "file" => IsFile(text),
                    "nonfile" => !IsFile(text),
                    "min" => isNumber && number >= Number(0),
                    "max" => isNumber && number <= Number(0),
                    "range" => isNumber && number >= Number(0) && number <= Number(1),
                    "minlength" => text.Length >= Number(0),
                    "maxlength" => text.Length <= Number(0),
                    "length" => arguments.Length == 1 ? text.Length == Number(0) : text.Length >= Number(0) && text.Length <= Number(1),
                    _ => text.Length > 0,
                };
                if (!met) return null;
            }
            return value;
        }

        private static bool IsFile(string text)
        {
            var name = text.Substring(text.LastIndexOf('/') + 1);
            var dot = name.LastIndexOf('.');
            return dot >= 0 && dot < name.Length - 1;
        }
    }

    /// <summary>Moves the focus to an element, usually <c>h1</c>, when another page is shown, so a screen reader starts there.</summary>
    public class FocusOnNavigate : ComponentBase
    {
        private Type? _page;
        private bool _focus;

        [Parameter] public RouteData RouteData { get; set; } = null!;
        [Parameter] public string Selector { get; set; } = null!;

        protected override void OnParametersSet()
        {
            if (string.IsNullOrWhiteSpace(Selector)) throw new InvalidOperationException("FocusOnNavigate requires a nonempty value for the parameter 'Selector'.");
            // Not for the page the app opens with: the browser has put the focus there.
            _focus = _page is not null && _page != RouteData.PageType;
            _page = RouteData.PageType;
        }

        protected override void OnAfterRender(bool firstRender)
        {
            if (!_focus || !Js.IsBrowser) return;
            _focus = false;
            Js.Send("el.focusFirst", Js.Args("selector", Selector));
        }
    }

    /// <summary>An anchor that gets an "active" class when its href is the current page.</summary>
    public class NavLink : ComponentBase, IDisposable
    {
        private bool _subscribed;
        private bool _isActive;

        [Inject] private NavigationManager Navigation { get; set; } = null!;

        [Parameter] public string ActiveClass { get; set; } = "active";
        [Parameter] public NavLinkMatch Match { get; set; }
        [Parameter] public RenderFragment? ChildContent { get; set; }
        [Parameter(CaptureUnmatchedValues = true)] public IReadOnlyDictionary<string, object>? AdditionalAttributes { get; set; }

        protected override void OnParametersSet()
        {
            if (!_subscribed)
            {
                _subscribed = true;
                Navigation.LocationChanged += OnLocationChanged;
            }
            _isActive = ComputeActive();
        }

        private void OnLocationChanged(object? sender, LocationChangedEventArgs e)
        {
            var active = ComputeActive();
            if (active == _isActive) return;
            _isActive = active;
            StateHasChanged();
        }

        private bool ComputeActive()
        {
            string? href = null;
            if (AdditionalAttributes is not null && AdditionalAttributes.TryGetValue("href", out var h)) href = h?.ToString();
            if (href is null) return false;
            var target = Navigation.ToBaseRelativePath(Navigation.ToAbsoluteUri(href)).TrimEnd('/');
            var current = Navigation.ToBaseRelativePath(Navigation.Uri);
            var cut = current.IndexOfAny(new[] { '?', '#' });
            if (cut >= 0) current = current.Substring(0, cut);
            current = current.TrimEnd('/');
            if (Match == NavLinkMatch.All || target.Length == 0) return string.Equals(current, target, StringComparison.OrdinalIgnoreCase);
            return current.Equals(target, StringComparison.OrdinalIgnoreCase)
                || current.StartsWith(target + "/", StringComparison.OrdinalIgnoreCase);
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "a");
            string? cls = null;
            if (AdditionalAttributes is not null)
            {
                foreach (var kv in AdditionalAttributes)
                {
                    if (kv.Key == "class") cls = kv.Value?.ToString();
                    else builder.AddAttribute(1, kv.Key, kv.Value);
                }
            }
            var combined = _isActive ? (cls is null ? ActiveClass : cls + " " + ActiveClass) : cls;
            if (combined is not null) builder.AddAttribute(2, "class", combined);
            builder.AddContent(3, ChildContent);
            builder.CloseElement();
        }

        public void Dispose()
        {
            if (_subscribed) Navigation.LocationChanged -= OnLocationChanged;
        }
    }
}
