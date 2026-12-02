using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

/// <summary>HttpClient over a handler of its own: what is sent, and what is made of the answer.</summary>
public static class HttpChecks
{
    private sealed class Echo : HttpMessageHandler
    {
        public Func<HttpRequestMessage, string, HttpResponseMessage> Answer = (_, seen) => new(HttpStatusCode.OK) { Content = new StringContent(seen) };
        public int Wait;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Wait > 0) await Task.Delay(Wait, cancellationToken);
            var b = new StringBuilder();
            b.Append(request.Method).Append(' ').Append(request.RequestUri);
            foreach (var h in request.Headers.OrderBy(h => h.Key, StringComparer.Ordinal)) b.Append(" | ").Append(h.Key).Append(": ").Append(string.Join(", ", h.Value));
            if (request.Content is { } content)
            {
                b.Append(" | type ").Append(content.Headers.ContentType);
                b.Append(" | body ").Append((await content.ReadAsStringAsync(cancellationToken)).Replace("\r\n", "~"));
            }
            return Answer(request, b.ToString());
        }
    }

    private sealed class Stamp(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Add("X-Stamp", "1");
            var response = await base.SendAsync(request, cancellationToken);
            response.Headers.Add("X-Back", "2");
            return response;
        }
    }

    public record Todo(int Id, string Title, bool Done);

    private static void Show(string what, Func<object?> f)
    {
        string text;
        try
        {
            text = f()?.ToString() ?? "null";
        }
        catch (Exception e)
        {
            text = "threw " + e.GetType().Name + ": " + e.Message + (e.InnerException is { } i ? " <- " + i.GetType().Name : "");
        }
        // HttpHeaders.ToString ends lines with Environment.NewLine, which differs by OS.
        Console.WriteLine(what + ": " + text.Replace("\r\n", "~").Replace("\n", "~"));
    }

    private static void Wait(string what, Func<Task<object?>> f) => Show(what, () => f().GetAwaiter().GetResult());

    public static void Run()
    {
        var echo = new Echo();
        var http = new HttpClient(echo) { BaseAddress = new Uri("https://api.example.com/v1/") };
        Wait("get", async () => await http.GetStringAsync("todos?a=1"));
        Wait("get root", async () => await http.GetStringAsync("/todos"));
        Wait("get absolute", async () => await http.GetStringAsync("https://other.example/x"));
        Wait("get nothing", async () => await http.GetStringAsync(""));
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "abc");
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/plain", 0.5));
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Rustzor/1.0");
        http.DefaultRequestHeaders.Add("X-One", "1");
        Wait("defaults", async () => await http.GetStringAsync("todos"));
        Wait("own header wins", async () =>
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "todos");
            request.Headers.Add("X-One", "2");
            return await (await http.SendAsync(request)).Content.ReadAsStringAsync();
        });
        Show("default headers", () => http.DefaultRequestHeaders);
        http.DefaultRequestHeaders.Clear();

        Wait("post json", async () => await (await http.PostAsJsonAsync("todos", new Todo(1, "Beli <teh>", false))).Content.ReadAsStringAsync());
        Wait("put json", async () => await (await http.PutAsJsonAsync("todos/1", new { Name = "x" }, new JsonSerializerOptions())).Content.ReadAsStringAsync());
        Wait("patch string", async () => await (await http.PatchAsync("todos/1", new StringContent("café", Encoding.UTF8, "text/csv"))).Content.ReadAsByteArrayAsync() is { } b ? b.Length : 0);
        Wait("form", async () => await (await http.PostAsync("login", new FormUrlEncodedContent(new Dictionary<string, string> { ["user"] = "a b", ["pass"] = "é&=+" }))).Content.ReadAsStringAsync());
        Wait("multipart", async () =>
        {
            var form = new MultipartFormDataContent("XX") { { new StringContent("v1"), "field" }, { new ByteArrayContent("hi"u8.ToArray()), "file", "a b.txt" } };
            return form.Headers.ContentLength + " " + await (await http.PostAsync("upload", form)).Content.ReadAsStringAsync();
        });
        Wait("delete", async () => (await http.DeleteAsync("todos/1")).StatusCode);

        echo.Answer = (_, _) => new(HttpStatusCode.OK) { Content = new StringContent("[{\"id\":1,\"title\":\"a\",\"done\":true},{\"id\":2,\"title\":\"b\"}]", Encoding.UTF8, "application/json") };
        Wait("read list", async () => string.Join(";", (await http.GetFromJsonAsync<List<Todo>>("todos"))!));
        Wait("read array", async () => (await http.GetFromJsonAsync<Todo[]>("todos"))!.Length);
        Wait("read async items", async () =>
        {
            var n = 0;
            await foreach (var t in http.GetFromJsonAsAsyncEnumerable<Todo>("todos")) n += t!.Id;
            return n;
        });
        Wait("read stream", async () => await new StreamReader(await http.GetStreamAsync("todos")).ReadToEndAsync());
        Wait("read bytes", async () => (await http.GetByteArrayAsync("todos")).Length);
        Wait("read twice", async () =>
        {
            var response = await http.GetAsync("todos", HttpCompletionOption.ResponseHeadersRead);
            var first = await response.Content.ReadAsStringAsync();
            return first == await response.Content.ReadAsStringAsync();
        });

        echo.Answer = (_, _) => new(HttpStatusCode.NotFound) { Content = new StringContent("no") };
        Wait("not found", async () => await http.GetStringAsync("x"));
        Wait("not found json", async () => await http.GetFromJsonAsync<Todo>("x"));
        Wait("status", async () =>
        {
            try
            {
                (await http.GetAsync("x")).EnsureSuccessStatusCode();
                return "?";
            }
            catch (HttpRequestException e)
            {
                return e.StatusCode;
            }
        });
        Show("reasons", () => string.Join(",", new[] { 200, 201, 204, 206, 301, 304, 400, 401, 403, 404, 405, 409, 415, 422, 429, 500, 502, 503, 504, 599 }.Select(c => new HttpResponseMessage((HttpStatusCode)c).ReasonPhrase ?? "-")));
        Show("response text", () => new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent("x") });

        echo.Answer = (_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("x") };
            response.Headers.ETag = new EntityTagHeaderValue("\"v1\"");
            response.Headers.Location = new Uri("/there", UriKind.Relative);
            response.Headers.TryAddWithoutValidation("Retry-After", "120");
            response.Headers.CacheControl = new CacheControlHeaderValue { MaxAge = TimeSpan.FromMinutes(5), NoCache = true };
            response.Headers.Date = new DateTimeOffset(2026, 12, 2, 3, 4, 5, TimeSpan.Zero);
            response.Content.Headers.LastModified = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
            return response;
        };
        Wait("response headers", async () =>
        {
            var r = await http.GetAsync("x");
            return $"{r.Headers.ETag} {r.Headers.Location} {r.Headers.RetryAfter!.Delta} {r.Headers.CacheControl} {r.Headers.CacheControl!.MaxAge} {r.Headers.Date:u} {r.Headers.GetValues("Date").First()} {r.Content.Headers.LastModified:u} {r.Content.Headers.ContentLength} {r.Content.Headers.ContentType!.MediaType} {r.Content.Headers.ContentType.CharSet} {r.Headers.TryGetValues("Nope", out _)} {r.Headers.Contains("etag")}";
        });

        var stamped = new HttpClient(new Stamp(echo)) { BaseAddress = http.BaseAddress };
        Wait("delegating", async () => (await stamped.GetAsync("x")).Headers.GetValues("X-Back").Single());

        Show("no base", () => new HttpClient(echo).GetAsync("todos"));
        Show("relative base", () => new HttpClient(echo) { BaseAddress = new Uri("a", UriKind.Relative) }.BaseAddress);
        Show("misused content header", () => { http.DefaultRequestHeaders.Add("Content-Type", "text/plain"); return "added"; });
        Show("misused request header", () => { new StringContent("").Headers.Add("Accept", "text/plain"); return "added"; });
        Show("bad header name", () => { http.DefaultRequestHeaders.Add("a b", "1"); return "added"; });
        Show("bad header value", () => { http.DefaultRequestHeaders.Add("X-A", "1\r\nX-B: 2"); return "added"; });
        Show("bad media type", () => new MediaTypeHeaderValue("text"));
        Show("media type", () => { var m = MediaTypeHeaderValue.Parse("text/html; charset=utf-8; q=1"); m.CharSet = "ascii"; return m + " " + m.Parameters.Count; });
        Show("changed charset", () => { var c = new StringContent("x"); c.Headers.ContentType!.CharSet = "ascii"; return c.Headers.ContentType + " " + c.Headers.GetValues("Content-Type").Single(); });
        Show("disposition", () => { var d = ContentDispositionHeaderValue.Parse("attachment; filename=\"a b.txt\""); return d.DispositionType + " " + d.FileName; });
        Show("methods", () => $"{HttpMethod.Get == new HttpMethod("get")} {HttpMethod.Patch} {HttpMethod.Parse("post") == HttpMethod.Post}");
        Wait("sent twice", async () =>
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "x");
            await http.SendAsync(request);
            return await http.SendAsync(request);
        });
        Show("options", () =>
        {
            var request = new HttpRequestMessage();
            request.Options.Set(new HttpRequestOptionsKey<int>("k"), 5);
            return request.Options.TryGetValue(new HttpRequestOptionsKey<int>("k"), out var v) + " " + v + " " + request.Options.TryGetValue(new HttpRequestOptionsKey<string>("other"), out _);
        });

    }

    private static async Task Later(string what, Func<Task<object?>> f)
    {
        object? answer;
        try
        {
            answer = await f();
        }
        catch (Exception e)
        {
            answer = "threw " + e.GetType().Name + ": " + e.Message + (e.InnerException is { } i ? " <- " + i.GetType().Name : "");
        }
        Console.WriteLine(what + ": " + answer);
    }

    /// <summary>What takes time, so that a runtime without a second thread has to return to its host for it.</summary>
    public static async Task RunLater()
    {
        var echo = new Echo { Wait = 1000 };
        var http = new HttpClient(echo) { BaseAddress = new Uri("https://api.example.com/v1/") };
        await Later("timeout", async () => await new HttpClient(echo) { Timeout = TimeSpan.FromMilliseconds(30), BaseAddress = http.BaseAddress }.GetStringAsync("x"));
        await Later("cancelled", async () =>
        {
            using var stop = new CancellationTokenSource(30);
            return await http.GetStringAsync("x", stop.Token);
        });
        await Later("cancelled before", async () => await http.GetStringAsync("x", new CancellationToken(true)));
        await Later("pending cancelled", async () =>
        {
            var task = http.GetStringAsync("x");
            http.CancelPendingRequests();
            return await task;
        });
        echo.Wait = 5;
        await Later("in time", async () => await http.GetStringAsync("x"));
        await Later("cancel after", async () =>
        {
            using var stop = new CancellationTokenSource();
            stop.CancelAfter(10);
            try
            {
                await Task.Delay(1000, stop.Token);
            }
            catch (OperationCanceledException e)
            {
                return (e.CancellationToken == stop.Token);
            }
            return "ran out";
        });
    }
}
