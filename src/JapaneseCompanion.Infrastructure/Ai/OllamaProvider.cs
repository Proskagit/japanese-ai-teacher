using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using JapaneseCompanion.Core.Ai;

namespace JapaneseCompanion.Infrastructure.Ai;

public class OllamaProvider(HttpClient http, string model) : IAiProvider
{
    public const string ProviderId = "ollama";
    public string Id => ProviderId;
    public string Title => "Локально (Gemma)";
    public bool IsCloud => false;

    public async Task<AiResponse> CompleteAsync(AiRequest r, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["model"] = model, ["stream"] = false, ["think"] = false, ["keep_alive"] = "30m", ["format"] = JsonNode.Parse(r.Schema),
            ["options"] = new JsonObject { ["temperature"] = 0, ["num_ctx"] = 4096, ["num_predict"] = 800 },
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "system", ["content"] = r.Instructions }, new JsonObject { ["role"] = "user", ["content"] = r.Input })
        };
        try
        {
            using var res = await http.PostAsJsonAsync("api/chat", body, ct);
            if (!res.IsSuccessStatusCode) throw new AiException(AiError.Unavailable, $"Локальная модель {model} не ответила (код {(int)res.StatusCode}). Фраза сохранена.");
            var j = (await res.Content.ReadFromJsonAsync<JsonNode>(ct))!;
            return new((string?)j["message"]?["content"] ?? "", model, (int?)j["prompt_eval_count"] ?? 0, (int?)j["eval_count"] ?? 0);
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        { throw new AiException(AiError.Unavailable, "Локальная модель недоступна. Фраза сохранена, нажмите «Повторить».", e); }
        catch (JsonException e) { throw new AiException(AiError.BadResponse, "Локальная модель прислала повреждённый ответ. Нажмите «Повторить».", e); }
    }

    /// <summary>Загрузить модель в видеопамять заранее.</summary>
    public async Task WarmUpAsync(CancellationToken ct) { using var res = await http.PostAsJsonAsync("api/generate", new { model, keep_alive = "30m", options = new { num_ctx = 4096 } }, ct); res.EnsureSuccessStatusCode(); }
}
