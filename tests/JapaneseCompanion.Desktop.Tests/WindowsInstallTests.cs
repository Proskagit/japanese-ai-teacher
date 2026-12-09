using System.Diagnostics;
using JapaneseCompanion.Core.Speech;
using JapaneseCompanion.Desktop;
using JapaneseCompanion.Infrastructure.Textbook;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Движки, которые скачала установленная программа («JapaneseAITeacher.exe --setup»). Запуск после установки: JC_WIN_ENGINES=1. На Mac файл не компилируется.</summary>
public class WindowsInstallTests(ITestOutputHelper output)
{
    public static bool Installed => Environment.GetEnvironmentVariable("JC_WIN_ENGINES") == "1";

    [Fact(Skip = "Нужны движки: JC_WIN_ENGINES=1", SkipUnless = nameof(Installed))]
    public async Task Installed_engines_speak_and_listen()
    {
        var paths = AppPaths.Find(); output.WriteLine("Движки: " + paths.Engines);
        using var services = App.Services(paths with { Data = Directory.CreateTempSubdirectory("jc-win").FullName });
        var states = new System.Collections.Concurrent.ConcurrentDictionary<string, EngineState>(); await services.GetRequiredService<IEngines>().StartAsync((n, s) => states[n] = s, default); output.WriteLine(string.Join(", ", states));
        Assert.Equal(EngineState.Ready, states["Озвучка"]); Assert.Equal(EngineState.Ready, states["Распознавание"]);
        var watch = Stopwatch.StartNew(); var clip = await services.GetRequiredService<ITextToSpeech>().SynthesizeAsync("駅はどこですか。", 2, 0.9, default); output.WriteLine($"Озвучка {watch.ElapsedMilliseconds} мс");
        watch.Restart(); var heard = await services.GetRequiredService<VoiceInput>().RecognizeAsync(clip, default); output.WriteLine($"Распознавание {watch.ElapsedMilliseconds} мс: {heard.Raw}");
        Assert.Contains("えきはどこですか", heard.Kana.Replace(" ", ""));
    }

    /// <summary>Страница с японским текстом читается установленным NDLOCR-Lite. Картинку рисует Windows PowerShell.</summary>
    [Fact(Skip = "Нужны движки: JC_WIN_ENGINES=1", SkipUnless = nameof(Installed))]
    public async Task Installed_ocr_reads_a_page()
    {
        var folder = Directory.CreateTempSubdirectory("jc-ocr").FullName; var image = Path.Combine(folder, "0001.jpg");
        var draw = $"""
            Add-Type -AssemblyName System.Drawing; $b = New-Object System.Drawing.Bitmap 1200, 600; $g = [System.Drawing.Graphics]::FromImage($b); $g.Clear([System.Drawing.Color]::White)
            $f = New-Object System.Drawing.Font 'Yu Gothic', 48; $g.DrawString('駅はどこですか。', $f, [System.Drawing.Brushes]::Black, 80, 150); $g.DrawString('コーヒーをください。', $f, [System.Drawing.Brushes]::Black, 80, 300)
            $b.Save('{image}', [System.Drawing.Imaging.ImageFormat]::Jpeg)
            """;
        var info = new ProcessStartInfo("powershell.exe") { UseShellExecute = false }; foreach (var a in new[] { "-NoProfile", "-Command", draw }) info.ArgumentList.Add(a);
        using (var p = Process.Start(info)!) await p.WaitForExitAsync();
        Assert.True(File.Exists(image));
        var watch = Stopwatch.StartNew(); var pages = await new NdlOcr(Path.Combine(AppPaths.Find().Engines, "ndlocr")).ReadAsync(folder, new Progress<int>(), default);
        var text = string.Concat(pages.Single().Lines.Select(l => l.Text)); output.WriteLine($"{watch.ElapsedMilliseconds} мс: {text}");
        Assert.Contains("どこ", text); Assert.Contains("コーヒー", text);
    }
}
