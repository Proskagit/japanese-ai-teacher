using JapaneseCompanion.Infrastructure;
using JapaneseCompanion.Infrastructure.Ai;
using JapaneseCompanion.Infrastructure.Speech;
using Microsoft.Extensions.Logging;

namespace JapaneseCompanion.Desktop;

public enum EngineState { Starting, Ready, Failed }
public interface IEngines { Task StartAsync(Action<string, EngineState> report, CancellationToken ct); }
public record LocalHttp(HttpClient Ollama, HttpClient Voicevox);

public record AppPaths(string Data, string Engines)
{
    const string Name = "JapaneseAITeacher", OldName = "JapaneseCompanion";
    static string Root => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>Программа раньше называлась иначе. Пока прежнюю папку не удалось переименовать, работаем в ней: прогресс важнее имени.</summary>
    public static string DataFolder(string root) { string now = Path.Combine(root, Name), old = Path.Combine(root, OldName); return !Directory.Exists(now) && Directory.Exists(old) ? old : now; }
    public static void RenameOldData() => RenameOldData(Root);
    public static void RenameOldData(string root)
    {
        var old = DataFolder(root); if (Path.GetFileName(old) != OldName) return;
        // Папка занята, например открыта прежняя версия: попробуем при следующем запуске.
        try { Directory.Move(old, Path.Combine(root, Name)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Движки ищем в JC_ENGINES, затем в папке .local рядом с приложением и выше.</summary>
    public static AppPaths Find()
    {
        var data = Environment.GetEnvironmentVariable("JC_DATA") ?? DataFolder(Root);
        var engines = Environment.GetEnvironmentVariable("JC_ENGINES");
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); engines is null && d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, ".local", "models"))) engines = Path.Combine(d.FullName, ".local");
        return new(data, engines ?? Path.Combine(data, "engines"));
    }
}

public class LocalEngines(AppPaths paths, EngineHost host, LocalHttp http, OllamaProvider ollama, ReazonSpeech asr, ILogger<LocalEngines> log) : IEngines
{
    static string Exe => OperatingSystem.IsWindows() ? ".exe" : "";

    public Task StartAsync(Action<string, EngineState> report, CancellationToken ct)
    {
        async Task Run(string name, Func<Task> start)
        {
            report(name, EngineState.Starting);
            try { await start(); report(name, EngineState.Ready); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception e) { log.LogError(e, "Не запустился движок {Engine}", name); report(name, EngineState.Failed); }
        }
        return Task.WhenAll(
            Run("Распознавание", asr.WarmUpAsync),
            Run("Озвучка", () => host.EnsureAsync(http.Voicevox, "version", Path.Combine(paths.Engines, "voicevox", "run" + Exe), $"--host 127.0.0.1 --port {http.Voicevox.BaseAddress!.Port}", new Dictionary<string, string>(), TimeSpan.FromSeconds(90), ct)),
            Run("Преподаватель", async () => { await StartOllamaAsync(ct); await ollama.WarmUpAsync(ct); }));
    }

    /// <summary>Запускает Ollama со своей папкой моделей. Нужна и для работы, и для загрузки модели при подготовке.</summary>
    public async Task<Uri> StartOllamaAsync(CancellationToken ct)
    {
        var env = new Dictionary<string, string> { ["OLLAMA_HOST"] = http.Ollama.BaseAddress!.Authority, ["OLLAMA_MODELS"] = Path.Combine(paths.Engines, "models", "ollama") };
        await host.EnsureAsync(http.Ollama, "api/version", Path.Combine(paths.Engines, "ollama", "ollama" + Exe), "serve", env, TimeSpan.FromSeconds(60), ct);
        return http.Ollama.BaseAddress;
    }
}
