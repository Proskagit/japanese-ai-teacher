using System.Text.Json.Nodes;
using JapaneseCompanion.Core.Ai;
using JapaneseCompanion.Core.Japanese;
using JapaneseCompanion.Infrastructure.Ai;
using JapaneseCompanion.Infrastructure.Japanese;

public class ProviderTests
{
    static readonly AiRequest Ask = new("t", "i", "q", """{"type":"object"}""");
    static string Token(int minutes) => new JsonObject { ["client_id"] = "c", ["access_token"] = "old", ["refresh_token"] = "r1", ["expires_at"] = DateTimeOffset.UtcNow.AddMinutes(minutes).ToString("O") }.ToJsonString();
    const string Models = """{"models":[{"slug":"gpt-x","visibility":"list"},{"slug":"gpt-luna","visibility":"list"}]}""";
    static ChatGptProvider Gpt(MemorySecrets s, Func<HttpRequestMessage, HttpResponseMessage> f) => new(new HttpClient(new StubHttp(f)), s);
    static Task<AiException> Fails(IAiProvider p) => Assert.ThrowsAsync<AiException>(() => p.CompleteAsync(Ask, default));

    [Theory] [InlineData(401, AiError.SignInRequired)] [InlineData(403, AiError.NotAllowed)] [InlineData(429, AiError.Limit)] [InlineData(500, AiError.Unavailable)] [InlineData(503, AiError.Unavailable)]
    public async Task ChatGpt_http_errors(int status, AiError kind)
    {
        var e = await Fails(Gpt(new() { ["chatgpt"] = Token(5) }, r => r.RequestUri!.AbsolutePath.EndsWith("models") ? StubHttp.Json(Models) : StubHttp.Json("""{"detail":"secret-body"}""", status)));
        Assert.Equal(kind, e.Kind); Assert.DoesNotContain("secret-body", e.ToString());
    }

    [Fact]
    public async Task ChatGpt_reads_stream()
    {
        JsonNode? sent = null;
        var r = await Gpt(new() { ["chatgpt"] = Token(5) }, q =>
        {
            if (q.Method == HttpMethod.Get) return StubHttp.Json(Models);
            sent = JsonNode.Parse(q.Content!.ReadAsStringAsync().Result);
            return StubHttp.Json("event: x\ndata: {\"type\":\"response.output_text.delta\",\"delta\":\"{\\\"a\\\"\"}\n\ndata: {\"type\":\"response.output_text.delta\",\"delta\":\":1}\"}\n\ndata: {\"type\":\"response.completed\",\"response\":{\"usage\":{\"input_tokens\":7,\"output_tokens\":3}}}\n\n");
        }).CompleteAsync(Ask, default);
        Assert.Equal(("{\"a\":1}", "gpt-luna", 7, 3), (r.Json, r.Model, r.InputTokens, r.OutputTokens)); Assert.False((bool)sent!["store"]!);
    }

    [Fact]
    public async Task ChatGpt_works_without_quick_mode()
    {
        var asked = new List<bool>(); var gpt = Gpt(new() { ["chatgpt"] = Token(5) }, q =>
        {
            if (q.Method == HttpMethod.Get) return StubHttp.Json(Models);
            bool quick = JsonNode.Parse(q.Content!.ReadAsStringAsync().Result)!["reasoning"] is not null; asked.Add(quick);
            return quick ? StubHttp.Json("{}", 400) : StubHttp.Json("data: {\"type\":\"response.completed\"}\n\n");
        });
        await gpt.WarmUpAsync(default); await gpt.CompleteAsync(Ask, default); await gpt.CompleteAsync(Ask, default); Assert.Equal([true, false, false], asked);
    }

    [Fact]
    public async Task ChatGpt_cut_stream_is_an_error() =>
        Assert.Equal(AiError.Unavailable, (await Fails(Gpt(new() { ["chatgpt"] = Token(5) }, r => StubHttp.Json(r.Method == HttpMethod.Get ? Models : "data: {\"type\":\"response.output_text.delta\",\"delta\":\"{\"}\n")))).Kind);

    [Fact]
    public async Task ChatGpt_refreshes_and_rotates_token()
    {
        var s = new MemorySecrets { ["chatgpt"] = Token(-5) }; string? used = null;
        await Fails(Gpt(s, r =>
        {
            if (r.RequestUri!.AbsolutePath.EndsWith("token")) return StubHttp.Json("""{"access_token":"new","refresh_token":"r2","expires_in":3600}""");
            used = r.Headers.Authorization!.Parameter; return StubHttp.Json("{}", 500);
        }));
        Assert.Equal("new", used); Assert.Equal("r2", (string?)JsonNode.Parse(s["chatgpt"])!["refresh_token"]);
    }

    [Theory] [InlineData("""{"error":"invalid_grant"}""", 400, false)] [InlineData("""{"error":{"code":"refresh_token_reused"}}""", 401, false)] [InlineData("{}", 503, true)]
    public async Task ChatGpt_drops_token_only_when_it_is_dead(string body, int status, bool keeps)
    {
        var s = new MemorySecrets { ["chatgpt"] = Token(-5) }; await Fails(Gpt(s, _ => StubHttp.Json(body, status))); Assert.Equal(keeps, s.ContainsKey("chatgpt"));
    }

    [Fact] public async Task ChatGpt_without_sign_in() => Assert.Equal(AiError.SignInRequired, (await Fails(Gpt([], _ => throw new InvalidOperationException()))).Kind);
    [Fact] public async Task ChatGpt_offline() => Assert.Equal(AiError.Unavailable, (await Fails(Gpt(new() { ["chatgpt"] = Token(5) }, _ => throw new HttpRequestException()))).Kind);

    static OllamaProvider Ollama(Func<HttpRequestMessage, HttpResponseMessage> f) => new(new HttpClient(new StubHttp(f)) { BaseAddress = new("http://x/") }, "m");
    [Fact] public async Task Ollama_offline() => Assert.Equal(AiError.Unavailable, (await Fails(Ollama(_ => throw new HttpRequestException()))).Kind);
    [Fact] public async Task Ollama_timeout() => Assert.Equal(AiError.Unavailable, (await Fails(Ollama(_ => throw new TaskCanceledException()))).Kind);
    [Fact] public async Task Ollama_error() => Assert.Equal(AiError.Unavailable, (await Fails(Ollama(_ => StubHttp.Json("", 500)))).Kind);
    [Fact] public async Task Ollama_broken_body() => Assert.Equal(AiError.BadResponse, (await Fails(Ollama(_ => StubHttp.Json("{")))).Kind);

    static readonly KanaReader Kana = new();
    [Theory]
    [InlineData("私はロシアから来ました", "わたしはロシアからきました")] [InlineData("コーヒーを一つください", "コーヒーをひとつください")] [InlineData("7時に起きます", "しちじにおきます")] [InlineData("1500円です", "せんごひゃくえんです")] [InlineData("京都へ行きます", "きょうとへいきます")]
    public void Asr_text_to_kana(string text, string kana) => Assert.Equal(kana, Kana.Read(text));

    public static TheoryData<string> Sets => ["kana.tsv", "kana-holdout.tsv"];
    [Theory, MemberData(nameof(Sets))]
    public void Phase0_readings_did_not_get_worse(string file)
    {
        var lines = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "data", file)).Where(l => l.Length > 0).Select(l => l.Split('\t')).ToList();
        var bad = lines.Where(f => KanaText.Key(Kana.Read(f[0])) != KanaText.Key(f[1])).Select(f => $"{f[0]}→{Kana.Read(f[0])}").ToList();
        Assert.True(bad.Count <= 1, string.Join("; ", bad));
    }
}
