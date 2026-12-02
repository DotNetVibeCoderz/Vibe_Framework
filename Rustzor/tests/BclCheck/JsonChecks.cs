using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

public static class JsonChecks
{
    public enum Status { Draft, InReview, Done = 7 }

    [Flags]
    public enum Rights { None, Read = 1, Write = 2 }

    public class Person
    {
        public string? Name { get; set; }
        public int Age { get; set; }
        public decimal Balance { get; set; }
        public double? Score { get; set; }
        public DateTime Born { get; set; }
        public Status Status { get; set; }
        public List<string> Tags { get; set; } = [];
        public Address? Home { get; set; }
        public Dictionary<string, int[]> Marks { get; set; } = new();
        public string Initial => Name?[..1] ?? "";
        internal string Hidden { get; set; } = "x";
        public int Count;
    }

    public class Address
    {
        public string Street { get; init; } = "";
        public Guid Id { get; set; }
    }

    public record Point(int X, int Y = 5);
    public record Line(Point From, Point To, string? Label = null) { public bool Dashed { get; init; } }
    public struct Money { public decimal Amount { get; set; } public string Currency { get; set; } }

    public class Marked
    {
        [JsonPropertyName("the_id")] public int Id { get; set; }
        [JsonIgnore] public string Secret { get; set; } = "s";
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Maybe { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Zero { get; set; }
        [JsonPropertyOrder(-1)] public string First { get; set; } = "f";
        [JsonInclude] public int Field = 3;
        [JsonConverter(typeof(JsonStringEnumConverter))] public Status Status { get; set; }
        [JsonNumberHandling(JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowReadingFromString)] public long Big { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement>? Rest { get; set; }
    }

    public class Needs { public required string Name { get; set; } [JsonRequired] public int Age { get; set; } }

    [JsonDerivedType(typeof(Circle), "circle")]
    [JsonDerivedType(typeof(Square), "square")]
    public abstract class Shape { public string? Color { get; set; } }
    public class Circle : Shape { public double R { get; set; } }
    public class Square : Shape { public double Side { get; set; } }

    public class Page<T> { public List<T> Items { get; set; } = []; public int Total { get; set; } public T? Best { get; set; } }

    public class Node { public string Name { get; set; } = ""; public Node? Next { get; set; } public List<Node> Children { get; set; } = []; }

    public class Temperature : JsonConverter<double>
    {
        public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => double.Parse(reader.GetString()!.TrimEnd('C'), System.Globalization.CultureInfo.InvariantCulture);
        public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "C");
    }

    public class PointConverter : JsonConverter<Point>
    {
        public override Point Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("a point is an array");
            reader.Read();
            var x = reader.GetInt32();
            reader.Read();
            var y = reader.GetInt32();
            reader.Read();
            return new Point(x, y);
        }

        public override void Write(Utf8JsonWriter writer, Point value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(value.X);
            writer.WriteNumberValue(value.Y);
            writer.WriteEndArray();
        }
    }

    public class Reading { [JsonConverter(typeof(Temperature))] public double Temp { get; set; } public Point? At { get; set; } }

    static void Show(string what, Func<object?> run)
    {
        string text;
        try
        {
            text = run()?.ToString() ?? "null";
        }
        catch (Exception e)
        {
            text = "threw " + e.GetType().Name + ": " + e.Message;
        }
        Console.WriteLine(what + ": " + text.Replace("\r", ""));
    }

    static string Json<T>(T value, JsonSerializerOptions? options = null) => JsonSerializer.Serialize(value, options);

    static T Back<T>(string json, JsonSerializerOptions? options = null) => JsonSerializer.Deserialize<T>(json, options)!;

    static Person Sample() => new()
    {
        Name = "Siti \"Ayu\" <b>", Age = 31, Balance = 12.50m, Born = new DateTime(1995, 2, 3, 4, 5, 6, DateTimeKind.Utc), Status = Status.Done,
        Tags = ["a", "é"], Home = new Address { Street = "Jl. Merdeka 1", Id = new Guid("11111111-2222-3333-4444-555555555555") },
        Marks = { ["math"] = [9, 10], ["art"] = [] }, Count = 2,
    };

    public static void Run()
    {
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var indented = new JsonSerializerOptions { WriteIndented = true, NewLine = "\n" };

        Show("object", () => Json(Sample()));
        Show("web", () => Json(Sample(), web));
        Show("indented", () => Json(Sample(), indented));
        Show("round trip", () => Json(Back<Person>(Json(Sample()))) == Json(Sample()));
        Show("round trip web", () => Json(Back<Person>(Json(Sample(), web), web), web) == Json(Sample(), web));
        Show("case", () => Back<Person>("{\"NAME\":\"x\",\"age\":\"12\"}", web).Age);
        Show("case strict", () => Back<Person>("{\"NAME\":\"x\"}").Name);
        Show("numbers", () => Json(new object[] { 1, 2L, (short)3, (byte)4, 1.5, 0.1f, 1e21, 1e-7, 100.0, 1.10m, ulong.MaxValue, -0.0 }));
        Show("others", () => Json(new object?[] { null, true, 'c', "s", new DateOnly(2026, 12, 2), new TimeOnly(8, 30), TimeSpan.FromMinutes(90), new Uri("https://example.com/a?b=c"), new Version(1, 2), new byte[] { 1, 2, 255 } }));
        Show("dates", () => Json(new[] { new DateTime(2026, 1, 2), new DateTime(2026, 1, 2, 3, 4, 5, 60, DateTimeKind.Utc) }) + Json(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero)));
        Show("simple back", () => $"{Back<int>("5")} {Back<double>("1.5e3")} {Back<bool>("true")} {Back<string>("\"a\\u0041\\n\"").Length} {Back<DateTime>("\"2026-01-02T03:04:05Z\"").Kind} {Back<Guid>("\"11111111-2222-3333-4444-555555555555\"")} {Back<DateOnly>("\"2026-12-02\"").Day} {Back<TimeSpan>("\"01:30:00\"").TotalMinutes} {Back<byte[]>("\"AQL/\"").Length} {Back<decimal>("1.10")} {Back<int?>("null") is null} {Back<char>("\"x\"")} {Back<Uri>("\"https://example.com/a\"").Host}");
        Show("escapes", () => Json("<é\u0001\t/\\'€&+😀") + Json("<é\t\"'😀", new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).Replace("\u00e9", "(e)"));
        Show("unescapes", () => Back<string>("\"\\ud83d\\ude00\\/\\b\\f\\r\\\"\\\\\"").Length);
        Show("lists", () => $"{Back<List<int>>("[1,2,3]").Sum()} {Back<int[]>("[1,2]").Length} {Back<HashSet<string>>("[\"a\",\"a\"]").Count} {Back<IReadOnlyList<Point>>("[{\"X\":1}]")[0]} {Back<IEnumerable<double>>("[1,2.5]").Sum()} {Back<Queue<int>>("[4,5]").Dequeue()} {string.Join(",", Back<List<int?>>("[1,null]").Select(x => x ?? -1))}");
        Show("nested lists", () => Back<List<List<Point>>>("[[{\"X\":1},{\"X\":2,\"Y\":3}],[]]")[0][1]);
        Show("dictionaries", () => Json(new Dictionary<int, string> { [1] = "a", [2] = "b" }) + Json(new Dictionary<Status, Point?> { [Status.Done] = new(1), [Status.Draft] = null }) + Back<Dictionary<int, List<string>>>("{\"7\":[\"x\"]}")[7][0] + Back<IDictionary<string, object>>("{\"a\":[1,{}]}")["a"]);
        Show("pair", () => Json(new KeyValuePair<string, int>("k", 2)) + Back<KeyValuePair<string, int>>("{\"Key\":\"z\",\"Value\":9}").Value);
        Show("record", () => Json(new Line(new(1, 2), new(3), "l") { Dashed = true }) + Back<Line>("{\"From\":{\"X\":1},\"Dashed\":true,\"To\":null}"));
        Show("struct", () => Json(new Money { Amount = 5, Currency = "IDR" }) + Back<Money>("{\"Amount\":7.5,\"Currency\":\"USD\"}").Amount + Back<Money?>("{\"Amount\":1}")!.Value.Amount);
        Show("anonymous", () => Json(new { a = 1, b = new { c = new[] { 1, 2 } }, d = (string?)null, e = new List<Point> { new(1) } }));
        Show("marked", () => Json(new Marked { Id = 4, Big = 9 }) + Json(Back<Marked>("{\"the_id\":8,\"Status\":\"inreview\",\"Big\":\"77\",\"extra\":{\"a\":[1]},\"Secret\":\"no\"}")));
        Show("enum names", () =>
        {
            var o = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };
            return Json(new[] { Status.InReview, Status.Done, (Status)99 }, o) + Json(Rights.Read | Rights.Write, o) + Back<Status>("\"inReview\"", o) + Back<Status>("7", o) + Back<Dictionary<string, Status>>("{\"a\":\"done\"}", o)["a"];
        });
        Show("policies", () => string.Join(" ", new[] { JsonNamingPolicy.CamelCase, JsonNamingPolicy.SnakeCaseLower, JsonNamingPolicy.SnakeCaseUpper, JsonNamingPolicy.KebabCaseLower }.SelectMany(p => new[] { "UserName", "XMLHttpRequest", "ID", "iPhone", "Page2Url", "A" }.Select(p.ConvertName))));
        Show("snake", () => Json(new Page<Point> { Items = [new(1)], Total = 1, Best = new(9) }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower }));
        Show("generic", () => { var p = Back<Page<List<Point>>>("{\"Items\":[[{\"X\":4}]],\"Total\":3,\"Best\":[{\"X\":6}]}"); return p.Items[0][0] + " " + p.Best![0].X; });
        Show("ignore null", () => Json(new Person { Name = null }, new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull }));
        Show("ignore default", () => Json(new Person { Name = null }, new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault, IncludeFields = true }));
        Show("fields", () => Back<Person>("{\"Count\":8}", new JsonSerializerOptions { IncludeFields = true }).Count);
        Show("required", () => Back<Needs>("{\"Other\":1}"));
        Show("required ok", () => Back<Needs>("{\"Name\":\"n\",\"Age\":1}").Name);
        Show("polymorphic", () => Json(new List<Shape> { new Circle { R = 2, Color = "red" }, new Square { Side = 3 } }) + string.Join(",", Back<List<Shape>>("[{\"$type\":\"square\",\"Side\":4},{\"$type\":\"circle\",\"R\":1}]").Select(s => s.GetType().Name)));
        Show("polymorphic unknown", () => Back<Shape>("{\"$type\":\"hexagon\"}"));
        Show("polymorphic as object", () => Json<object>(new Circle { R = 2 }));
        Show("converter", () =>
        {
            var o = new JsonSerializerOptions { Converters = { new PointConverter() } };
            var r = Back<Reading>("{\"Temp\":\"21.5C\",\"At\":[3,4]}", o);
            return r.Temp + " " + r.At + Json(r, o) + Json(new Reading(), o);
        });
        Show("converter error", () => Back<List<Point>>("[[1,2],5]", new JsonSerializerOptions { Converters = { new PointConverter() } }));
        Show("comments", () => Back<int[]>("[1, /* two */ 2, // three\n 3,]", new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }).Length);
        Show("cycle", () => { var n = new Node { Name = "n" }; n.Next = n; return Json(n, new JsonSerializerOptions { ReferenceHandler = ReferenceHandler.IgnoreCycles }); });
        Show("cycle thrown", () => { var n = new Node { Name = "n" }; n.Next = n; try { return Json(n); } catch (JsonException e) { return e.Message.StartsWith("A possible object cycle was detected"); } });
        Show("nan", () => Json(double.NaN));
        Show("nan named", () => Json(new[] { double.NaN, double.NegativeInfinity }, new JsonSerializerOptions { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals }));

        foreach (var bad in new[] { "{\"Age\":\"x\"}", "{\"Name\":\"a\",\n \"Age\":1.5}", "{\"Tags\":[\"a\",5]}", "{\"Home\":{\"Id\":\"zz\"}}", "{\"Marks\":{\"a b\":[true]}}", "{\"Age\":null}", "[]", "{\"Born\":\"yesterday\"}" })
            Show("wrong " + bad.Replace("\n", ""), () => Back<Person>(bad).Age);
        foreach (var bad in new[] { "", "{", "[1,]", "{\"a\" 1}", "tru", "01", "[1] 2", "{'a':1}", "\"abc" })
            Show("broken " + bad, () => { try { return JsonSerializer.Deserialize<JsonElement>(bad); } catch (JsonException e) { return "JsonException " + e.LineNumber; } });
        Show("disallow", () => Back<Address>("{\"Nope\":1}", new JsonSerializerOptions { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow }));

        using (var doc = JsonDocument.Parse("{\"a\":[1,2.5,\"x\",true,null],\"b\":{\"c\":\"2026-01-02T00:00:00\"},\"a2\": 12 }"))
        {
            var root = doc.RootElement;
            Show("document", () => $"{root.ValueKind} {root.GetProperty("a").GetArrayLength()} {root.GetProperty("a")[1].GetDouble()} {root.GetProperty("b").GetProperty("c").GetDateTime().Year} {root.TryGetProperty("zz", out _)} {root.GetProperty("a2").GetInt32()}");
            Show("enumerate", () => string.Join(";", root.EnumerateObject().Select(p => p.Name + "=" + p.Value.ValueKind)) + string.Join(";", root.GetProperty("a").EnumerateArray().Select(e => e.ToString())));
            Show("raw", () => root.GetProperty("a").GetRawText() + root.GetProperty("b"));
            Show("element", () => Json(root) + root.GetProperty("a").Deserialize<object[]>()!.Length);
            Show("kind error", () => root.GetProperty("a").GetString());
            Show("missing", () => root.GetProperty("nope"));
            Show("int from fraction", () => root.GetProperty("a")[1].GetInt32());
        }

        var node = JsonNode.Parse("{\"name\":\"n\",\"list\":[1,2],\"deep\":{\"x\":1.5}}")!;
        Show("node", () => $"{(string?)node["name"]} {(int)node["list"]![1]!} {node["deep"]!["x"]!.GetValue<double>()} {node["none"] is null} {node["list"]![1]!.GetPath()}");
        Show("node edit", () =>
        {
            node["list"]!.AsArray().Add(3);
            node["added"] = new JsonObject { ["k"] = true, ["n"] = null, ["s"] = "v" };
            node.AsObject().Remove("deep");
            return node.ToJsonString();
        });
        Show("node text", () => new JsonArray(1, "a", null, new JsonObject()).ToString());
        Show("node types", () => $"{node["list"]!.GetValueKind()} {JsonValue.Create(5).GetValueKind()} {node["name"]!.AsValue().TryGetValue<int>(out _)} {JsonNode.DeepEquals(node, node.DeepClone())}");
        Show("document error", () => { try { return JsonDocument.Parse("{\"a\" 1}"); } catch (JsonException e) { return e.Message; } });
        Show("node parent", () => new JsonArray(node["list"]));
        Show("node of object", () => JsonSerializer.SerializeToNode(new { a = new[] { 1 } })!["a"]![0]!.GetValue<int>());
        Show("object of node", () => node.Deserialize<Dictionary<string, JsonNode>>()!["list"].ToJsonString());

        Show("writer", () =>
        {
            using var stream = new MemoryStream();
            using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, NewLine = "\n" }))
            {
                w.WriteStartObject();
                w.WriteString("s", "v");
                w.WriteStartArray("a");
                w.WriteNumberValue(1);
                w.WriteNullValue();
                w.WriteEndArray();
                w.WriteStartArray("empty");
                w.WriteEndArray();
                w.WriteBoolean("b", false);
                w.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        });
        Show("reader", () =>
        {
            var r = new Utf8JsonReader("{\"a\":[1,\"x\"],\"b\":null}"u8);
            var b = new StringBuilder();
            while (r.Read()) b.Append(r.TokenType).Append(r.CurrentDepth).Append(' ');
            return b.ToString();
        });
        Show("stream", () =>
        {
            using var stream = new MemoryStream();
            JsonSerializer.SerializeAsync(stream, Sample(), web).Wait();
            stream.Position = 0;
            return JsonSerializer.DeserializeAsync<Person>(stream, web).AsTask().Result!.Name;
        });
        Show("bytes", () => JsonSerializer.Deserialize<int[]>(JsonSerializer.SerializeToUtf8Bytes(new[] { 1, 2 }))!.Length);
        Show("by type", () => JsonSerializer.Serialize(new Point(1, 2), typeof(object)) + JsonSerializer.Deserialize("{\"X\":3}", typeof(Point)));
    }
}
