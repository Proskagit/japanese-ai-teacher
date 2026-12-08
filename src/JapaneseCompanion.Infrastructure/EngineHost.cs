using System.Diagnostics;

namespace JapaneseCompanion.Infrastructure;

/// <summary>
/// Запускает Ollama и VOICEVOX без окон. Уже работающий на том же адресе движок используется как есть и не закрывается.
/// Закрыть свои движки вместе с приложением — дело системной части.
/// </summary>
public abstract class EngineHost : IDisposable
{
    /// <summary>Процесс запущен: привязать его к приложению.</summary>
    protected abstract void Own(Process process);
    public abstract void Dispose();

    public async Task EnsureAsync(HttpClient http, string probe, string exe, string args, IReadOnlyDictionary<string, string> env, TimeSpan timeout, CancellationToken ct)
    {
        if (await RespondsAsync(http, probe, ct)) return;
        if (!File.Exists(exe)) throw new FileNotFoundException($"Не найден {exe}");
        var info = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe) };
        foreach (var (k, v) in env) info.Environment[k] = v;
        var p = Process.Start(info)!;
        try { Own(p); } catch { p.Kill(true); throw; }
        var watch = Stopwatch.StartNew();
        while (!await RespondsAsync(http, probe, ct))
        {
            if (p.HasExited) throw new InvalidOperationException($"{Path.GetFileName(exe)} закрылся с кодом {p.ExitCode}");
            if (watch.Elapsed > timeout) throw new TimeoutException($"{Path.GetFileName(exe)} не ответил за {timeout.TotalSeconds:0} с");
            await Task.Delay(300, ct);
        }
    }

    static async Task<bool> RespondsAsync(HttpClient http, string probe, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct); limit.CancelAfter(1500);
        try { using var r = await http.GetAsync(probe, limit.Token); return r.IsSuccessStatusCode; }
        catch (Exception e) when (e is HttpRequestException || (e is OperationCanceledException && !ct.IsCancellationRequested)) { return false; }
    }
}
