using System.Text;

namespace Microsoft.AspNetCore.Components
{
    internal static class QueryString
    {
        /// <summary>The parameters of an address, by name, in order.</summary>
        public static Dictionary<string, List<string>> Parse(string uri)
        {
            var found = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, value) in Pairs(uri))
            {
                if (!found.TryGetValue(name, out var values)) found[name] = values = new List<string>();
                values.Add(value);
            }
            return found;
        }

        public static List<(string Name, string Value)> Pairs(string uri)
        {
            var pairs = new List<(string, string)>();
            var hash = uri.IndexOf('#');
            if (hash >= 0) uri = uri.Substring(0, hash);
            var mark = uri.IndexOf('?');
            if (mark < 0) return pairs;
            foreach (var part in uri.Substring(mark + 1).Split('&'))
            {
                if (part.Length == 0) continue;
                var equals = part.IndexOf('=');
                pairs.Add(equals < 0 ? (Decode(part), "") : (Decode(part.Substring(0, equals)), Decode(part.Substring(equals + 1))));
            }
            return pairs;
        }

        private static string Decode(string text) => System.Uri.UnescapeDataString(text.Replace('+', ' '));

        /// <summary>What a <c>[SupplyParameterFromQuery]</c> property gets.</summary>
        public static object? Value(Dictionary<string, List<string>> query, string name, Type type)
        {
            query.TryGetValue(name, out var texts);
            object? value;
            if (type.IsArray)
            {
                if (ValueText.TryParseMany(texts ?? (IReadOnlyList<string>)[], type, out value)) return value;
            }
            else
            {
                if (texts is null || (texts[0].Length == 0 && type != typeof(string))) return ValueText.Default(type);
                if (ValueText.TryParse(texts[0], type, null, out value)) return value;
            }
            throw new InvalidOperationException($"Cannot parse the value '{string.Join(",", texts!)}' as type '{type}' for '{name}'.");
        }

        public static string Format(object value) => value switch
        {
            DateTime d => d.ToString("yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
            _ => ValueText.Format(value) ?? "",
        };
    }

    /// <summary>Addresses with other query parameters, as for paging and filters that should survive a reload.</summary>
    public static class NavigationManagerExtensions
    {
        /// <summary>The current address with one parameter set, or without it when <paramref name="value"/> is null.</summary>
        public static string GetUriWithQueryParameter(this NavigationManager navigationManager, string name, object? value) =>
            navigationManager.GetUriWithQueryParameters(new Dictionary<string, object?> { [name] = value });

        /// <summary>The current address with these parameters set; null removes one, a collection repeats it.</summary>
        public static string GetUriWithQueryParameters(this NavigationManager navigationManager, IReadOnlyDictionary<string, object?> parameters) =>
            navigationManager.GetUriWithQueryParameters(navigationManager.Uri, parameters);

        public static string GetUriWithQueryParameters(this NavigationManager navigationManager, string uri, IReadOnlyDictionary<string, object?> parameters)
        {
            var hash = uri.IndexOf('#');
            var fragment = hash < 0 ? "" : uri.Substring(hash);
            if (hash >= 0) uri = uri.Substring(0, hash);
            var mark = uri.IndexOf('?');
            var b = new StringBuilder(mark < 0 ? uri : uri.Substring(0, mark));
            var separator = '?';
            void Add(string name, string value)
            {
                b.Append(separator).Append(System.Uri.EscapeDataString(name)).Append('=').Append(System.Uri.EscapeDataString(value));
                separator = '&';
            }

            // One that is set keeps its place among the others.
            var pending = new Dictionary<string, (string Name, object? Value)>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, value) in parameters) pending[name] = (name, value);
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Set(string name, object? value)
            {
                if (value is null || !set.Add(name)) return;
                if (value is System.Collections.IEnumerable many and not string)
                {
                    foreach (var item in many)
                        if (item is not null) Add(name, QueryString.Format(item));
                }
                else
                {
                    Add(name, QueryString.Format(value));
                }
            }
            foreach (var (name, value) in QueryString.Pairs(uri))
            {
                if (pending.TryGetValue(name, out var replacement)) Set(replacement.Name, replacement.Value);
                else Add(name, value);
            }
            foreach (var (name, value) in pending.Values) Set(name, value);
            return b.Append(fragment).ToString();
        }
    }
}
