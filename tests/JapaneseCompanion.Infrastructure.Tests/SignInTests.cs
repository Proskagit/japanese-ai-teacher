using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Web;
using JapaneseCompanion.Core.Ai;
using JapaneseCompanion.Infrastructure.Ai;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

/// <summary>Весь вход с подставным OpenAI и подставным браузером.</summary>
public class SignInTests
{
    static readonly RsaSecurityKey Key = new(RSA.Create(2048)) { KeyId = "k1" };
    readonly MemorySecrets secrets = [];
    string nonce = "";

    HttpResponseMessage Server(HttpRequestMessage r)
    {
        var path = r.RequestUri!.AbsolutePath;
        if (path.EndsWith("openid-configuration")) return StubHttp.Json("""{"issuer":"https://auth.openai.com","jwks_uri":"https://auth.openai.com/jwks"}""");
        if (path.EndsWith("jwks"))
        {
            var p = Key.Rsa.ExportParameters(false);
            return StubHttp.Json(new JsonObject { ["keys"] = new JsonArray(new JsonObject { ["kty"] = "RSA", ["use"] = "sig", ["alg"] = "RS256", ["kid"] = "k1", ["n"] = Base64UrlEncoder.Encode(p.Modulus), ["e"] = Base64UrlEncoder.Encode(p.Exponent) }) }.ToJsonString());
        }
        var id = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor { Issuer = "https://auth.openai.com", Audience = "oaiapp_1", Expires = DateTime.UtcNow.AddHours(1), SigningCredentials = new(Key, "RS256"), Claims = new Dictionary<string, object> { ["sub"] = "user-1", ["nonce"] = nonce } });
        return StubHttp.Json(new JsonObject { ["id_token"] = id, ["access_token"] = "a", ["refresh_token"] = "r", ["expires_in"] = 3600, ["scope"] = "openid chatgpt.tokens.use.direct" }.ToJsonString());
    }

    void Browser(string url, string extra = "&client_id=oaiapp_1&code=c") => Task.Run(async () =>
    {
        var q = HttpUtility.ParseQueryString(new Uri(url).Query); nonce = q["nonce"]!;
        using var http = new HttpClient(); await http.GetAsync($"{q["redirect_uri"]}?state={q["state"]}{extra}");
    });

    [Fact]
    public async Task Sign_in_saves_tokens_and_client()
    {
        var p = new ChatGptProvider(new HttpClient(new StubHttp(Server)), secrets);
        await p.SignInAsync(u => Browser(u), default);
        Assert.True(p.IsSignedIn); Assert.Contains("oaiapp_1", secrets["chatgpt-account"]);
        await p.SignInAsync(u => { Assert.Contains("client_id=oaiapp_1", u); Assert.DoesNotContain("agent_name_hint", u); Browser(u, "&code=c"); }, default);
        // Вход, сделанный под прежним именем программы, регистрируется заново.
        var account = System.Text.Json.Nodes.JsonNode.Parse(secrets["chatgpt-account"])!.AsObject(); account.Remove("name"); secrets["chatgpt-account"] = account.ToJsonString(); var host = secrets["chatgpt-host"];
        await p.SignInAsync(u => { Assert.Contains("agent_name_hint=Japanese%20AI%20Teacher", u); Browser(u); }, default); Assert.NotEqual(host, secrets["chatgpt-host"]);
    }

    [Fact]
    public async Task Refusal_in_browser_is_reported()
    {
        var p = new ChatGptProvider(new HttpClient(new StubHttp(Server)), secrets);
        Assert.Equal(AiError.NotAllowed, (await Assert.ThrowsAsync<AiException>(() => p.SignInAsync(u => Browser(u, "&error=access_denied"), default))).Kind); Assert.False(p.IsSignedIn);
    }

    /// <summary>Настоящий сервер OpenAI с выдуманным кодом: запрос обязан дойти и получить отказ. Аккаунт не нужен.</summary>
    [Fact(Explicit = true)]
    public async Task Real_server_refuses_fake_code()
    {
        var e = await Assert.ThrowsAsync<AiException>(() => new ChatGptProvider(new HttpClient(), secrets).SignInAsync(u => Browser(u), default));
        TestContext.Current.TestOutputHelper!.WriteLine($"{e.Kind}: {e.Message}");
    }
}
