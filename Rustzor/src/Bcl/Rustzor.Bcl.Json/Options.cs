using System.Text.Encodings.Web;
using System.Text.Json.Serialization;

namespace System.Text.Json
{
    public enum JsonSerializerDefaults
    {
        General = 0, Web = 1, Strict = 2,
    }

    public abstract class JsonNamingPolicy
    {
        private sealed class Camel : JsonNamingPolicy
        {
            public override string ConvertName(string name)
            {
                if (name.Length == 0 || !char.IsUpper(name[0])) return name;
                var chars = name.ToCharArray();
                for (var i = 0; i < chars.Length; i++)
                {
                    if (i == 1 && !char.IsUpper(chars[i])) break;
                    if (i > 0 && i + 1 < chars.Length && !char.IsUpper(chars[i + 1])) break;
                    chars[i] = char.ToLowerInvariant(chars[i]);
                }
                return new string(chars);
            }
        }

        private sealed class Separated(char separator, bool upper) : JsonNamingPolicy
        {
            public override string ConvertName(string name)
            {
                var b = new StringBuilder();
                for (var i = 0; i < name.Length; i++)
                {
                    var c = name[i];
                    if (c is ' ' or '_' or '-')
                    {
                        if (b.Length > 0 && b[b.Length - 1] != separator) b.Append(separator);
                        continue;
                    }
                    // A new word starts at a capital after a small letter or a digit,
                    // and at the last capital of a run: XMLHttp -> xml_http.
                    var starts = char.IsUpper(c) && i > 0 && char.IsLetterOrDigit(name[i - 1])
                        && (!char.IsUpper(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1])));
                    if (starts) b.Append(separator);
                    b.Append(upper ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c));
                }
                return b.ToString();
            }
        }

        public static JsonNamingPolicy CamelCase { get; } = new Camel();
        public static JsonNamingPolicy SnakeCaseLower { get; } = new Separated('_', false);
        public static JsonNamingPolicy SnakeCaseUpper { get; } = new Separated('_', true);
        public static JsonNamingPolicy KebabCaseLower { get; } = new Separated('-', false);
        public static JsonNamingPolicy KebabCaseUpper { get; } = new Separated('-', true);

        public abstract string ConvertName(string name);
    }

    public sealed class JsonSerializerOptions
    {
        // What is known of each type under these options.
        internal readonly Dictionary<Type, TypeShape> Shapes = new();

        public JsonSerializerOptions()
        {
        }

        public JsonSerializerOptions(JsonSerializerDefaults defaults)
        {
            if (defaults != JsonSerializerDefaults.Web) return;
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            PropertyNameCaseInsensitive = true;
            NumberHandling = JsonNumberHandling.AllowReadingFromString;
        }

        public JsonSerializerOptions(JsonSerializerOptions options)
        {
            PropertyNamingPolicy = options.PropertyNamingPolicy;
            DictionaryKeyPolicy = options.DictionaryKeyPolicy;
            PropertyNameCaseInsensitive = options.PropertyNameCaseInsensitive;
            WriteIndented = options.WriteIndented;
            IndentSize = options.IndentSize;
            IndentCharacter = options.IndentCharacter;
            NewLine = options.NewLine;
            AllowTrailingCommas = options.AllowTrailingCommas;
            ReadCommentHandling = options.ReadCommentHandling;
            MaxDepth = options.MaxDepth;
            DefaultIgnoreCondition = options.DefaultIgnoreCondition;
            NumberHandling = options.NumberHandling;
            IncludeFields = options.IncludeFields;
            IgnoreReadOnlyProperties = options.IgnoreReadOnlyProperties;
            UnmappedMemberHandling = options.UnmappedMemberHandling;
            Encoder = options.Encoder;
            ReferenceHandler = options.ReferenceHandler;
            foreach (var converter in options.Converters) Converters.Add(converter);
        }

        public static JsonSerializerOptions Default { get; } = new();
        public static JsonSerializerOptions Web { get; } = new(JsonSerializerDefaults.Web);

        public JsonNamingPolicy? PropertyNamingPolicy { get; set; }
        public JsonNamingPolicy? DictionaryKeyPolicy { get; set; }
        public bool PropertyNameCaseInsensitive { get; set; }
        public bool WriteIndented { get; set; }
        public int IndentSize { get; set; } = 2;
        public char IndentCharacter { get; set; } = ' ';
        public string NewLine { get; set; } = Environment.NewLine;
        public bool AllowTrailingCommas { get; set; }
        public JsonCommentHandling ReadCommentHandling { get; set; }
        public int MaxDepth { get; set; }
        public int DefaultBufferSize { get; set; } = 16384;
        public JsonIgnoreCondition DefaultIgnoreCondition { get; set; }
        public JsonNumberHandling NumberHandling { get; set; }
        public bool IncludeFields { get; set; }
        public bool IgnoreReadOnlyProperties { get; set; }
        public bool IgnoreReadOnlyFields { get; set; }
        public JsonUnmappedMemberHandling UnmappedMemberHandling { get; set; }
        public JavaScriptEncoder? Encoder { get; set; }
        public ReferenceHandler? ReferenceHandler { get; set; }
        public IList<JsonConverter> Converters { get; } = new List<JsonConverter>();
        public bool IsReadOnly { get; private set; }

        public void MakeReadOnly() => IsReadOnly = true;
        public void MakeReadOnly(bool populateMissingResolver) => IsReadOnly = true;

        /// <summary>The converter that applies to a type, if one was given or the type asks for one.</summary>
        public JsonConverter GetConverter(Type typeToConvert) =>
            TypeShape.Of(typeToConvert, this).Converter ?? throw new NotSupportedException($"There is no custom converter for '{typeToConvert}'.");

        internal JsonWriterOptions WriterOptions => new()
        {
            Indented = WriteIndented, IndentSize = IndentSize, IndentCharacter = IndentCharacter, NewLine = NewLine, Encoder = Encoder,
        };

        internal Scanner Scan(string json) => new(json, ReadCommentHandling != JsonCommentHandling.Disallow, AllowTrailingCommas, MaxDepth);
    }
}

namespace System.Text.Json.Serialization
{
    public enum JsonIgnoreCondition
    {
        Never = 0, Always = 1, WhenWritingDefault = 2, WhenWritingNull = 3, WhenWriting = 4, WhenReading = 5,
    }

    [Flags]
    public enum JsonNumberHandling
    {
        Strict = 0, AllowReadingFromString = 1, WriteAsString = 2, AllowNamedFloatingPointLiterals = 4,
    }

    public enum JsonUnmappedMemberHandling
    {
        Skip = 0, Disallow = 1,
    }

    public enum JsonKnownNamingPolicy
    {
        Unspecified = 0, CamelCase = 1, SnakeCaseLower = 2, SnakeCaseUpper = 3, KebabCaseLower = 4, KebabCaseUpper = 5,
    }

    public abstract class ReferenceHandler
    {
        private sealed class Handler : ReferenceHandler;

        public static ReferenceHandler IgnoreCycles { get; } = new Handler();

        /// <summary>Reads and writes nothing special: <c>$id</c> and <c>$ref</c> are not supported here.</summary>
        public static ReferenceHandler Preserve => throw new NotSupportedException("ReferenceHandler.Preserve is not supported by Rustzor. Use IgnoreCycles.");
    }

    public abstract class JsonAttribute : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
    public sealed class JsonPropertyNameAttribute(string name) : JsonAttribute
    {
        public string Name { get; } = name;
    }

    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
    public sealed class JsonPropertyOrderAttribute(int order) : JsonAttribute
    {
        public int Order { get; } = order;
    }

    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
    public sealed class JsonIgnoreAttribute : JsonAttribute
    {
        public JsonIgnoreCondition Condition { get; set; } = JsonIgnoreCondition.Always;
    }

    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
    public sealed class JsonIncludeAttribute : JsonAttribute
    {
    }

    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
    public sealed class JsonRequiredAttribute : JsonAttribute
    {
    }

    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
    public sealed class JsonExtensionDataAttribute : JsonAttribute
    {
    }

    [AttributeUsage(AttributeTargets.Constructor)]
    public sealed class JsonConstructorAttribute : JsonAttribute
    {
    }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Property | AttributeTargets.Field)]
    public sealed class JsonNumberHandlingAttribute(JsonNumberHandling handling) : JsonAttribute
    {
        public JsonNumberHandling Handling { get; } = handling;
    }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface)]
    public sealed class JsonUnmappedMemberHandlingAttribute(JsonUnmappedMemberHandling unmappedMemberHandling) : JsonAttribute
    {
        public JsonUnmappedMemberHandling UnmappedMemberHandling { get; } = unmappedMemberHandling;
    }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Enum | AttributeTargets.Interface | AttributeTargets.Property | AttributeTargets.Field)]
    public class JsonConverterAttribute : JsonAttribute
    {
        protected JsonConverterAttribute()
        {
        }

        public JsonConverterAttribute(Type converterType) => ConverterType = converterType;

        public Type? ConverterType { get; }

        public virtual JsonConverter? CreateConverter(Type typeToConvert) => null;
    }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface)]
    public sealed class JsonPolymorphicAttribute : JsonAttribute
    {
        public string? TypeDiscriminatorPropertyName { get; set; }
        public bool IgnoreUnrecognizedTypeDiscriminators { get; set; }
    }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface, AllowMultiple = true)]
    public class JsonDerivedTypeAttribute : JsonAttribute
    {
        public JsonDerivedTypeAttribute(Type derivedType) => DerivedType = derivedType;

        public JsonDerivedTypeAttribute(Type derivedType, string typeDiscriminator)
        {
            DerivedType = derivedType;
            TypeDiscriminator = typeDiscriminator;
        }

        public JsonDerivedTypeAttribute(Type derivedType, int typeDiscriminator)
        {
            DerivedType = derivedType;
            TypeDiscriminator = typeDiscriminator;
        }

        public Type DerivedType { get; }
        public object? TypeDiscriminator { get; }
    }

    public abstract class JsonConverter
    {
        internal JsonConverter()
        {
        }

        public abstract Type? Type { get; }
        public abstract bool CanConvert(Type typeToConvert);

        internal abstract object? ReadAny(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options);
        internal abstract void WriteAny(Utf8JsonWriter writer, object? value, JsonSerializerOptions options);
        internal virtual bool TakesNull => false;
    }

    public abstract class JsonConverter<T> : JsonConverter
    {
        protected internal JsonConverter()
        {
        }

        public sealed override Type Type => typeof(T);
        public virtual bool HandleNull => false;
        internal override bool TakesNull => HandleNull;

        public override bool CanConvert(Type typeToConvert) => typeToConvert == typeof(T);

        public abstract T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options);
        public abstract void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options);

        public virtual T ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException($"The type '{typeof(T)}' is not a supported dictionary key.");

        public virtual void WriteAsPropertyName(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            throw new NotSupportedException($"The type '{typeof(T)}' is not a supported dictionary key.");

        internal sealed override object? ReadAny(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => Read(ref reader, type, options);
        internal sealed override void WriteAny(Utf8JsonWriter writer, object? value, JsonSerializerOptions options) => Write(writer, (T)value!, options);
    }

    public abstract class JsonConverterFactory : JsonConverter
    {
        public sealed override Type? Type => null;

        public abstract JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options);

        internal sealed override object? ReadAny(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => throw new NotSupportedException();
        internal sealed override void WriteAny(Utf8JsonWriter writer, object? value, JsonSerializerOptions options) => throw new NotSupportedException();
    }

    internal sealed class EnumNameConverter(Type type, JsonNamingPolicy? policy, bool numbers) : JsonConverter
    {
        public override Type? Type => type;
        public override bool CanConvert(Type typeToConvert) => typeToConvert == type;

        private string Shown(string names) =>
            policy is null ? names : string.Join(", ", names.Split(", ").Select(policy.ConvertName));

        internal override object? ReadAny(ref Utf8JsonReader reader, Type target, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && numbers) return Enum.ToObject(type, reader.GetInt64());
            if (reader.TokenType == JsonTokenType.String)
            {
                var text = reader.GetString()!;
                var parts = text.Split(',');
                if (policy is not null)
                {
                    var names = Enum.GetNames(type);
                    for (var i = 0; i < parts.Length; i++)
                    {
                        var part = parts[i].Trim();
                        parts[i] = names.FirstOrDefault(n => string.Equals(policy.ConvertName(n), part, StringComparison.OrdinalIgnoreCase)) ?? part;
                    }
                    text = string.Join(",", parts);
                }
                var digits = text.Length > 0 && (char.IsDigit(text[0]) || text[0] == '-');
                if ((numbers || !digits) && Enum.TryParse(type, text, true, out var value)) return value;
            }
            throw new JsonException($"The JSON value could not be converted to {type}.");
        }

        internal override void WriteAny(Utf8JsonWriter writer, object? value, JsonSerializerOptions options)
        {
            var name = value!.ToString()!;
            var digits = name.Length > 0 && (char.IsDigit(name[0]) || name[0] == '-');
            if (digits && !numbers) throw new JsonException($"The value '{name}' is not a member of {type}.");
            if (digits) writer.WriteNumberValue(Convert.ToInt64(value));
            else writer.WriteStringValue(Shown(name));
        }
    }

    public class JsonStringEnumConverter(JsonNamingPolicy? namingPolicy = null, bool allowIntegerValues = true) : JsonConverterFactory
    {
        public JsonStringEnumConverter() : this(null, true)
        {
        }

        public sealed override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;
        public sealed override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) => new EnumNameConverter(typeToConvert, namingPolicy, allowIntegerValues);
    }

    public class JsonStringEnumConverter<TEnum>(JsonNamingPolicy? namingPolicy = null, bool allowIntegerValues = true) : JsonConverterFactory where TEnum : struct, Enum
    {
        public JsonStringEnumConverter() : this(null, true)
        {
        }

        public sealed override bool CanConvert(Type typeToConvert) => typeToConvert == typeof(TEnum);
        public sealed override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) => new EnumNameConverter(typeToConvert, namingPolicy, allowIntegerValues);
    }
}
