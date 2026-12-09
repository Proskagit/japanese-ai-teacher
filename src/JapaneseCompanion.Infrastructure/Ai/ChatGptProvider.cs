using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using JapaneseCompanion.Core.Ai;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace JapaneseCompanion.Infrastructure.Ai;

/// <summary>
/// Официальный Sign in with ChatGPT: запросы идут за счёт подписки ученика. Пароль вводится только в браузере на сайте OpenAI.
/// developers.openai.com/siwc/token-sharing-open-source
/// </summary>
public class ChatGptProvider(HttpClient http, ISecretStore secrets) : IAiProvider
{
    public const string ProviderId = "chatgpt", AppName = "Japanese AI Teacher";
    const string Auth = "https://auth.openai.com", Api = "https://api.openai.com/v1", PlanScope = "chatgpt.tokens.use.direct", Dynamic = "dynamic_agent_client";
    const string TokenUrl = Auth + "/api/accounts/oauth/token", Tokens = "chatgpt", Account = "chatgpt-account", Host = "chatgpt-host";
    static readonly HashSet<string> DeadRefresh = ["invalid_grant", "invalid_refresh_token", "token_expired", "refresh_token_expired", "refresh_token_invalidated", "refresh_token_reused"];
    readonly SemaphoreSlim gate = new(1);
    string? model;
    /// <summary>Короткое обдумывание ускоряет ответ. Если сервер его не примет, больше не просим.</summary>
    bool quick = true;

    public string Id => ProviderId;
    public string Title => "ChatGPT (подписка)";
    public bool IsCloud => true;
    public bool IsSignedIn => secrets.Load(Tokens) is not null;

    public async Task WarmUpAsync(CancellationToken ct)
    {
        if (model is not null || !IsSignedIn) return;
        try { model = await PickModelAsync(await AccessTokenAsync(ct), ct); } catch (Exception e) when (e is AiException or HttpRequestException or IOException or JsonException or OperationCanceledException) { }
    }

    public async Task<AiResponse> CompleteAsync(AiRequest r, CancellationToken ct)
    {
        try
        {
            var token = await AccessTokenAsync(ct);
            model ??= await PickModelAsync(token, ct);
            // Здесь запрещены max_output_tokens и temperature; обязательны store=false и stream=true.
            var body = new JsonObject
            {
                ["model"] = model, ["instructions"] = r.Instructions, ["store"] = false, ["stream"] = true,
                ["input"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = r.Input }),
                ["text"] = new JsonObject { ["format"] = new JsonObject { ["type"] = "json_schema", ["name"] = r.Name, ["strict"] = true, ["schema"] = JsonNode.Parse(r.Schema) } }
            };
            if (quick) body["reasoning"] = new JsonObject { ["effort"] = "low" };
            var first = await SendAsync();
            if (quick && first.StatusCode == HttpStatusCode.BadRequest) { first.Dispose(); body.Remove("reasoning"); first = await SendAsync(); quick = !first.IsSuccessStatusCode; }
            using var res = first;
            async Task<HttpResponseMessage> SendAsync()
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{Api}/responses") { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
                req.Headers.Authorization = new("Bearer", token);
                return await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            }
            if (!res.IsSuccessStatusCode) throw Failure(res.StatusCode, await res.Content.ReadAsStringAsync(ct));
            return await ReadStreamAsync(await res.Content.ReadAsStreamAsync(ct), model, ct);
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        { throw new AiException(AiError.Unavailable, "Нет связи с ChatGPT. Фраза сохранена, нажмите «Повторить».", e); }
        catch (JsonException e) { throw new AiException(AiError.BadResponse, "ChatGPT прислал повреждённый ответ. Нажмите «Повторить».", e); }
    }

    static async Task<AiResponse> ReadStreamAsync(Stream stream, string model, CancellationToken ct)
    {
        using var reader = new StreamReader(stream);
        var text = new StringBuilder();
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (!line.StartsWith("data: {")) continue;
            var e = JsonNode.Parse(line[6..])!;
            switch ((string?)e["type"])
            {
                case "response.output_text.delta": text.Append((string?)e["delta"]); break;
                case "response.completed": var u = e["response"]?["usage"]; return new(text.ToString(), model, (int?)u?["input_tokens"] ?? 0, (int?)u?["output_tokens"] ?? 0);
                case "response.failed" or "response.incomplete" or "error": throw new AiException(AiError.BadResponse, "ChatGPT не закончил ответ. Нажмите «Повторить».");
            }
        }
        throw new AiException(AiError.Unavailable, "Связь с ChatGPT оборвалась. Нажмите «Повторить».");
    }

    async Task<string> PickModelAsync(string token, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{Api}/models"); req.Headers.Authorization = new("Bearer", token);
        using var res = await http.SendAsync(req, ct); var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw Failure(res.StatusCode, body);
        var models = JsonNode.Parse(body)?["models"]?.AsArray().Where(m => (string?)m!["visibility"] == "list").Select(m => (string)m!["slug"]!).ToList() ?? [];
        return models.FirstOrDefault(m => m.Contains("luna")) ?? models.FirstOrDefault() ?? throw new AiException(AiError.NotAllowed, "Для этого аккаунта ChatGPT нет доступных моделей.");
    }

    static AiException Failure(HttpStatusCode status, string body)
    {
        string? code = null;
        try { code = (string?)(JsonNode.Parse(body) as JsonObject)?["error"]?["code"]; } catch (Exception e) when (e is JsonException or InvalidOperationException) { }
        return (int)status switch
        {
            401 => new(AiError.SignInRequired, "ChatGPT не принял вход. Войдите заново в настройках."),
            403 => new(AiError.NotAllowed, $"OpenAI отказала в доступе ({code ?? "403"}): тариф, регион или правила аккаунта. Можно продолжить с локальной моделью в новом занятии."),
            429 => new(AiError.Limit, "Лимит подписки ChatGPT исчерпан. Его видно на chatgpt.com/settings/usage."),
            _ => new(AiError.Unavailable, $"ChatGPT временно недоступен (код {(int)status}). Фраза сохранена.")
        };
    }

    async Task<string> AccessTokenAsync(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            var t = JsonNode.Parse(secrets.Load(Tokens) ?? throw new AiException(AiError.SignInRequired, "Сначала войдите в ChatGPT в настройках."))!;
            if (DateTimeOffset.UtcNow < DateTimeOffset.Parse((string)t["expires_at"]!)) return (string)t["access_token"]!;
            // Обновление токена не отменяем: старый после него уже недействителен.
            using var res = await http.PostAsync(TokenUrl, Form(("grant_type", "refresh_token"), ("client_id", (string)t["client_id"]!), ("refresh_token", (string?)t["refresh_token"] ?? ""), ("resource", Api)), CancellationToken.None);
            var body = await res.Content.ReadAsStringAsync(CancellationToken.None);
            if (!res.IsSuccessStatusCode)
            {
                var error = JsonNode.Parse(body)?["error"]; var code = error is JsonObject o ? (string?)o["code"] : (string?)error;
                if (code is null || !DeadRefresh.Contains(code)) throw Failure(res.StatusCode, body);
                secrets.Delete(Tokens); throw new AiException(AiError.SignInRequired, "Вход в ChatGPT устарел. Войдите заново в настройках.");
            }
            var fresh = JsonNode.Parse(body)!;
            foreach (var key in new[] { "access_token", "refresh_token", "id_token" }) if (fresh[key] is { } v) t[key] = v.DeepClone();
            SaveTokens(t, (int?)fresh["expires_in"]);
            return (string)t["access_token"]!;
        }
        finally { gate.Release(); }
    }

    void SaveTokens(JsonNode t, int? seconds) { t["expires_at"] = DateTimeOffset.UtcNow.AddSeconds((seconds ?? 600) - 60).ToString("O"); secrets.Save(Tokens, t.ToJsonString()); }

    public async Task SignInAsync(Action<string> openBrowser, CancellationToken ct)
    {
        var saved = secrets.Load(Account) is { } a ? JsonNode.Parse(a) : null;
        // Имя подключения задаётся при регистрации. Если программу переименовали, регистрируемся заново.
        bool renamed = saved is not null && (string?)saved["name"] != AppName; var host = renamed ? null : secrets.Load(Host);
        if (host is null) secrets.Save(Host, host = $"urn:uuid:{Guid.NewGuid()}");
        string requested = renamed ? Dynamic : (string?)saved?["client_id"] ?? Dynamic, state = Rand(), nonce = Rand(), verifier = Rand();
        var tcp = new TcpListener(IPAddress.Loopback, 0); tcp.Start(); int port = ((IPEndPoint)tcp.LocalEndpoint).Port; tcp.Stop();
        var redirect = $"http://127.0.0.1:{port}/auth/callback";
        using var listener = new HttpListener(); listener.Prefixes.Add(redirect + "/"); listener.Start();
        var q = new Dictionary<string, string>
        {
            ["client_id"] = requested, ["ext_agent_host_id"] = host, ["response_type"] = "code", ["redirect_uri"] = redirect, ["scope"] = $"openid profile email offline_access resource.invoke {PlanScope}",
            ["resource"] = Api, ["state"] = state, ["nonce"] = nonce, ["code_challenge_method"] = "S256", ["code_challenge"] = B64(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
        };
        if (requested == Dynamic) q["agent_name_hint"] = AppName;
        openBrowser($"{Auth}/api/accounts/authorize?" + string.Join("&", q.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}")));

        HttpListenerContext ctx;
        try { ctx = await listener.GetContextAsync().WaitAsync(TimeSpan.FromMinutes(5), ct); }
        catch (TimeoutException) { throw new AiException(AiError.SignInRequired, "Вход не завершён за 5 минут."); }
        // Запрос читается до ответа: после закрытия ответа он недоступен.
        var back = ctx.Request.QueryString; var page = "Вход не завершён. Причина показана в Japanese AI Teacher.";
        try { await FinishAsync(); page = "Вход выполнен. Вернитесь в Japanese AI Teacher."; }
        finally
        {
            // Если вкладку уже закрыли, входу это не мешает.
            try { ctx.Response.ContentType = "text/html"; ctx.Response.OutputStream.Write(Encoding.UTF8.GetBytes("<meta charset=utf-8>" + page)); ctx.Response.Close(); }
            catch (Exception e) when (e is HttpListenerException or IOException or InvalidOperationException) { }
        }

        async Task FinishAsync()
        {
            if (back["state"] != state) throw Rejected("ответ не от этого входа");
            if (back["error"] is not null) throw new AiException(AiError.NotAllowed, "Вход в ChatGPT отменён или запрещён.");
            var client = back["client_id"] ?? (requested == Dynamic ? null : requested);
            if (client is null || (requested != Dynamic && client != requested)) throw Rejected("неверный client_id");

            using var res = await http.PostAsync(TokenUrl, Form(("grant_type", "authorization_code"), ("client_id", client), ("code", back["code"] ?? ""), ("code_verifier", verifier), ("redirect_uri", redirect), ("resource", Api)), ct);
            var body = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) throw res.StatusCode == HttpStatusCode.BadRequest ? Rejected("OpenAI не приняла код входа") : Failure(res.StatusCode, body);
            var t = JsonNode.Parse(body)!;
            var cfg = await new ConfigurationManager<OpenIdConnectConfiguration>($"{Auth}/.well-known/openid-configuration", new OpenIdConnectConfigurationRetriever(), http).GetConfigurationAsync(ct);
            var id = await new JsonWebTokenHandler().ValidateTokenAsync((string?)t["id_token"], new TokenValidationParameters { ValidIssuer = cfg.Issuer, ValidAudience = client, IssuerSigningKeys = cfg.SigningKeys });
            if (!id.IsValid || !id.Claims.TryGetValue("nonce", out var got) || got as string != nonce || !id.Claims.TryGetValue("sub", out var sub)) throw Rejected("подпись не прошла проверку");
            if (saved is not null && (string?)saved["sub"] != sub as string) throw Rejected("это другой аккаунт ChatGPT");
            if (!((string?)t["scope"] ?? "").Split(' ').Contains(PlanScope)) throw new AiException(AiError.NotAllowed, "Вход выполнен, но использование подписки не разрешено.");
            secrets.Save(Account, new JsonObject { ["client_id"] = client, ["sub"] = sub as string, ["name"] = AppName }.ToJsonString());
            t["client_id"] = client; model = null;
            SaveTokens(t, (int?)t["expires_in"]);
        }
    }

    /// <returns>false, если OpenAI не подтвердила отзыв доступа.</returns>
    public async Task<bool> SignOutAsync(CancellationToken ct)
    {
        bool revoked = false;
        if (secrets.Load(Tokens) is { } saved)
            try
            {
                var t = JsonNode.Parse(saved)!;
                var cfg = JsonNode.Parse(await http.GetStringAsync($"{Auth}/.well-known/openid-configuration", ct))!;
                using var res = await http.PostAsync((string)cfg["revocation_endpoint"]!, Form(("token", (string?)t["refresh_token"] ?? ""), ("token_type_hint", "refresh_token"), ("client_id", (string)t["client_id"]!)), ct);
                revoked = res.IsSuccessStatusCode;
            }
            catch (Exception e) when (e is HttpRequestException or IOException or JsonException or TaskCanceledException or ArgumentNullException) { }
        secrets.Delete(Tokens);
        return revoked;
    }

    static AiException Rejected(string why) => new(AiError.SignInRequired, $"Вход остановлен: {why}. Попробуйте ещё раз.");
    static FormUrlEncodedContent Form(params (string, string)[] f) => new(f.ToDictionary(x => x.Item1, x => x.Item2));
    static string Rand() => B64(RandomNumberGenerator.GetBytes(48));
    static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
