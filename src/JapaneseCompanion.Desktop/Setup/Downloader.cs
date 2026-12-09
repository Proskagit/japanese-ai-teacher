using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;

namespace JapaneseCompanion.Desktop.Setup;

/// <summary>Ошибка подготовки, которую видит ученик.</summary>
public class SetupException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Качает файл в «имя.part» с докачкой после обрыва и сверяет SHA-256. Готовый файл появляется только после сверки,
/// поэтому существующий файл считается целым.
/// </summary>
public class Downloader(HttpClient http)
{
    public static TimeSpan Pause { get; set; } = TimeSpan.FromSeconds(2);

    public async Task GetAsync(string url, string file, string? sha256, Action<long, long> progress, CancellationToken ct)
    {
        if (File.Exists(file)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var part = file + ".part";
        for (int attempt = 1; ; attempt++)
        {
            try { await ResumeAsync(url, part, progress, ct); break; }
            catch (Exception e) when (e is HttpRequestException or IOException && !ct.IsCancellationRequested)
            {
                if (attempt >= 4) throw new SetupException($"Не удалось скачать {Path.GetFileName(file)} с {new Uri(url).Host}. Проверьте интернет и нажмите «Повторить»: скачанное не пропадёт.", e);
                await Task.Delay(Pause * attempt, ct);
            }
        }
        if (sha256 is not null && !string.Equals(await HashAsync(part, ct), sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(part);
            throw new SetupException($"Файл {Path.GetFileName(file)} скачался с ошибкой. Нажмите «Повторить».");
        }
        File.Move(part, file, true);
    }

    async Task ResumeAsync(string url, string part, Action<long, long> progress, CancellationToken ct)
    {
        long have = File.Exists(part) ? new FileInfo(part).Length : 0;
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (have > 0) request.Headers.Range = new(have, null);
        using var r = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        // Файл уже скачан целиком: дальше решает сверка.
        if (r.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable) return;
        r.EnsureSuccessStatusCode();
        if (r.StatusCode != HttpStatusCode.PartialContent) have = 0;
        long total = have + (r.Content.Headers.ContentLength ?? 0), done = have;
        await using var source = await r.Content.ReadAsStreamAsync(ct);
        await using var target = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
        var buffer = new byte[1 << 16]; var tick = Stopwatch.StartNew();
        progress(done, total);
        for (int n; (n = await source.ReadAsync(buffer, ct)) > 0;)
        {
            await target.WriteAsync(buffer.AsMemory(0, n), ct); done += n;
            if (tick.ElapsedMilliseconds > 250) { progress(done, total); tick.Restart(); }
        }
        progress(done, total);
    }

    public static async Task<string> HashAsync(string file, CancellationToken ct)
    {
        await using var s = File.OpenRead(file);
        return Convert.ToHexString(await SHA256.HashDataAsync(s, ct));
    }
}
