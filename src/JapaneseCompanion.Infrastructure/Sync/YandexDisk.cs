using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using JapaneseCompanion.Core.Ai;
using JapaneseCompanion.Infrastructure.Persistence;

namespace JapaneseCompanion.Infrastructure.Sync;

/// <param name="Sessions">Сколько занятий пришло с других устройств.</param>
/// <param name="Problem">Файл другого устройства, который не удалось прочитать.</param>
public record SyncResult(int Sessions, string? Problem);

/// <summary>
/// Прогресс в папке программы на Яндекс Диске: у каждого устройства свой файл, чужие оно только читает.
/// Программе доступна лишь её папка. Вход через PKCE, секрета приложения нет, поэтому токен не обновляется: когда он истечёт, нужен новый вход.
/// yandex.ru/dev/id/doc/ru/codes/screen-code, yandex.ru/dev/disk-api/doc/ru/concepts/app-folders
/// </summary>
public class YandexDisk(HttpClient http, ISecretStore secrets, ProgressSync progress, string clientId)
{
    const string Token = "yandex", Device = "yandex-device", Api = "https://cloud-api.yandex.net/v1/disk/resources", Extension = ".jcsync";
    readonly SemaphoreSlim gate = new(1);
    readonly Dictionary<string, string> merged = [];
    string? verifier;

    public bool IsAvailable => clientId.Length > 0;
    public bool IsConnected => secrets.Load(Token) is not null;

    /// <summary>Страница Яндекса, где ученик разрешает доступ и получает код.</summary>
    public string BeginSignIn()
    {
        verifier = B64(RandomNumberGenerator.GetBytes(48)); var challenge = B64(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(verifier)));
        return $"https://oauth.yandex.ru/authorize?response_type=code&client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString("https://oauth.yandex.ru/verification_code")}&scope=cloud_api%3Adisk.app_folder&force_confirm=yes&code_challenge={challenge}&code_challenge_method=S256";
    }
    static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public Task SignInAsync(string code, CancellationToken ct) => Guard(async () =>
    {
        if (verifier is null) throw new BackupException("Сначала откройте страницу Яндекса.");
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "authorization_code", ["code"] = code.Trim(), ["client_id"] = clientId, ["code_verifier"] = verifier });
        using var res = await http.PostAsync("https://oauth.yandex.ru/token", form, ct); var body = await res.Content.ReadAsStringAsync(ct);
        if (res.StatusCode == HttpStatusCode.BadRequest) throw new BackupException("Яндекс не принял код. Скопируйте его целиком или получите новый.");
        if (!res.IsSuccessStatusCode) throw Failure(res.StatusCode);
        secrets.Save(Token, (string?)JsonNode.Parse(body)?["access_token"] ?? throw new JsonException()); verifier = null; return true;
    }, ct);

    public void SignOut() { secrets.Delete(Token); merged.Clear(); }

    public async Task<SyncResult> SyncAsync(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try { return await Guard(() => RunAsync(ct), ct); } finally { gate.Release(); }
    }

    async Task<SyncResult> RunAsync(CancellationToken ct)
    {
        int sessions = 0; string? problem = null; var items = (await ApiAsync("?path=app%3A%2F&limit=200&fields=_embedded.items.name,_embedded.items.md5,_embedded.items.type", ct))["_embedded"]?["items"]?.AsArray() ?? [];
        foreach (var item in items)
        {
            string name = (string?)item?["name"] ?? "", md5 = (string?)item?["md5"] ?? ""; if (!name.EndsWith(Extension, StringComparison.Ordinal) || (string?)item!["type"] != "file" || (md5 != "" && merged.GetValueOrDefault(name) == md5)) continue;
            var data = await http.GetByteArrayAsync(await LinkAsync("/download?path=" + At(name), ct), ct);
            try { sessions += await Task.Run(() => progress.Merge(data), ct); merged[name] = md5; } catch (BackupException e) { problem = $"Файл {name} пропущен. {e.Message}"; }
        }
        // Отправляем после объединения: свой файл никогда не станет беднее того, что уже было на Диске.
        if (await Task.Run(progress.Pack, ct) is { } packed)
        {
            var name = FileName(); var link = await LinkAsync("/upload?overwrite=true&path=" + At(name), ct);
            using var res = await http.PutAsync(link, new ByteArrayContent(packed), ct); if (!res.IsSuccessStatusCode) throw Failure(res.StatusCode);
            merged[name] = Convert.ToHexStringLower(MD5.HashData(packed));
        }
        return new(sessions, problem);
    }

    /// <summary>Номер устройства лежит рядом со входом, а не в базе: восстановленная на другом ПК копия не займёт чужой файл.</summary>
    string FileName()
    {
        var id = secrets.Load(Device); if (id is null) secrets.Save(Device, id = Guid.NewGuid().ToString("N")[..8]);
        return $"{new string([.. Environment.MachineName.Where(c => char.IsLetterOrDigit(c) || c == '-')])}-{id}{Extension}";
    }
    static string At(string name) => Uri.EscapeDataString("app:/" + name);

    async Task<JsonNode> ApiAsync(string query, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Api + query); req.Headers.Authorization = new("OAuth", secrets.Load(Token) ?? throw new BackupException("Сначала подключите Яндекс Диск."));
        using var res = await http.SendAsync(req, ct);
        if (res.StatusCode == HttpStatusCode.Unauthorized) { SignOut(); throw Failure(res.StatusCode); }
        if (!res.IsSuccessStatusCode) throw Failure(res.StatusCode);
        return JsonNode.Parse(await res.Content.ReadAsStringAsync(ct)) ?? throw new JsonException();
    }

    /// <summary>Файлы ходят по отдельной временной ссылке, токен туда не передаём.</summary>
    async Task<Uri> LinkAsync(string query, CancellationToken ct) => Uri.TryCreate((string?)(await ApiAsync(query, ct))["href"], UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? u : throw new JsonException();

    static BackupException Failure(HttpStatusCode status) => new((int)status switch
    {
        401 => "Вход в Яндекс Диск устарел. Подключите его заново в настройках.",
        403 => "Яндекс Диск отказал в доступе. Проверьте, что на Диске есть место.",
        413 or 507 => "На Яндекс Диске не хватает места.",
        _ => $"Яндекс Диск временно недоступен (код {(int)status})."
    });

    static async Task<T> Guard<T>(Func<Task<T>> act, CancellationToken ct)
    {
        try { return await act(); }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested)) { throw new BackupException("Нет связи с Яндекс Диском.", e); }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { throw new BackupException("Яндекс Диск прислал непонятный ответ.", e); }
        catch (CryptographicException e) { throw new BackupException("Не получилось сохранить вход в Яндекс Диск на этом компьютере.", e); }
    }
}
