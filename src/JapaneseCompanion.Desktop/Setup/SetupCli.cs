using Microsoft.Extensions.DependencyInjection;

namespace JapaneseCompanion.Desktop.Setup;

/// <summary>
/// «JapaneseAITeacher.exe --setup»: скачать недостающие движки без окна и выйти. Ход пишется в logs/setup.log.
/// Код выхода 0 — всё на месте, 1 — ошибка. Так установку с нуля проверяет сервер GitHub.
/// </summary>
public static class SetupCli
{
    public static int Run()
    {
        var paths = AppPaths.Find();
        var log = Path.Combine(paths.Data, "logs", "setup.log"); Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        using var writer = new StreamWriter(log, append: true) { AutoFlush = true };
        void Write(string line) { lock (writer) writer.WriteLine($"{DateTime.Now:HH:mm:ss} {line}"); }
        try
        {
            using var services = App.Services(paths);
            var setup = services.GetRequiredService<EngineSetup>();
            foreach (var part in setup.Missing())
            {
                Write($"{part.Title}: начинаю");
                string? last = null;
                var progress = new SyncProgress(s =>
                {
                    var text = s.Status ?? (s.Total > 0 ? $"{100 * s.Done / s.Total}%" : null);
                    if (text is not null && text != last && (s.Status is not null || text.EndsWith("0%"))) Write($"{part.Title}: {last = text}");
                });
                part.InstallAsync(new(setup.Engines, setup.Downloader, progress), default).GetAwaiter().GetResult();
                Write($"{part.Title}: готово");
            }
            var missing = setup.Missing();
            if (missing.Count > 0) { Write("Не на месте: " + string.Join(", ", missing.Select(p => p.Title))); return 1; }
            Write("Все движки на месте"); return 0;
        }
        catch (Exception e) { Write("Ошибка: " + e); return 1; }
    }

    /// <summary>Отчёт прямо в этом потоке: окна и его очереди здесь нет.</summary>
    class SyncProgress(Action<SetupStep> report) : IProgress<SetupStep> { public void Report(SetupStep value) => report(value); }
}
