using System.Diagnostics;
using JapaneseCompanion.Core.Speech;
using JapaneseCompanion.Platform.Mac;

/// <summary>Системная часть на настоящем macOS. На Windows файл не компилируется.</summary>
public class MacTests(ITestOutputHelper output)
{
    [Fact]
    public void Keychain_keeps_secret()
    {
        var service = "JapaneseCompanion-test-" + Guid.NewGuid(); var a = new KeychainSecretStore(service);
        Assert.Null(a.Load("k")); a.Save("k", "секрет 1"); a.Save("k", "секрет 2"); a.Save("other", new string('x', 8000));
        try { var b = new KeychainSecretStore(service); Assert.Equal("секрет 2", b.Load("k")); Assert.Equal(8000, b.Load("other")!.Length); }
        finally { a.Delete("k"); a.Delete("other"); }
        Assert.Null(new KeychainSecretStore(service).Load("k"));
    }

    /// <summary>На сервере может не быть звукового устройства: тогда обязана быть понятная ошибка, а не зависание.</summary>
    [Fact]
    public async Task Sound_plays_to_the_end_and_stops_on_request()
    {
        var mics = new MacMicrophone().Microphones; output.WriteLine("Микрофоны: " + string.Join(", ", mics)); var player = new MacSpeaker(); var watch = Stopwatch.StartNew();
        try { await player.PlayAsync(new(new byte[48000], 24000), default).WaitAsync(TimeSpan.FromSeconds(8)); } catch (SpeechException e) { output.WriteLine(e.Message); return; }
        output.WriteLine($"Секунда звука: {watch.ElapsedMilliseconds} мс"); Assert.InRange(watch.ElapsedMilliseconds, 900, 4500);
        using var cts = new CancellationTokenSource(300); watch.Restart(); await player.PlayAsync(new(new byte[48000 * 5], 24000), cts.Token); Assert.InRange(watch.ElapsedMilliseconds, 200, 3000);
    }

    [Fact]
    public async Task Microphone_records_or_explains()
    {
        var mic = new MacMicrophone();
        try { mic.Start(null); await Task.Delay(1000); var clip = await mic.StopAsync(); output.WriteLine($"Записано {clip.Pcm.Length / 32} мс"); Assert.InRange(clip.Pcm.Length / 32, 900, 2500); }
        catch (SpeechException e) { output.WriteLine(e.Message); }
    }

    public static bool Installed => Environment.GetEnvironmentVariable("JC_MAC_ENGINES") == "1";

    /// <summary>Движки, которые поставил scripts/mac-install.sh: VOICEVOX говорит, ReazonSpeech слушает.</summary>
    [Fact(Skip = "Нужны движки: JC_MAC_ENGINES=1", SkipUnless = nameof(Installed))]
    public async Task Installed_engines_speak_and_listen()
    {
        using var services = JapaneseCompanion.Desktop.App.Services(JapaneseCompanion.Desktop.AppPaths.Find() with { Data = Directory.CreateTempSubdirectory("jc-mac").FullName }); T Get<T>() where T : notnull => (T)services.GetService(typeof(T))!;
        var states = new System.Collections.Concurrent.ConcurrentDictionary<string, JapaneseCompanion.Desktop.EngineState>(); await Get<JapaneseCompanion.Desktop.IEngines>().StartAsync((n, s) => states[n] = s, default); output.WriteLine(string.Join(", ", states));
        var watch = Stopwatch.StartNew(); var clip = await Get<ITextToSpeech>().SynthesizeAsync("駅はどこですか。", 2, 0.9, default); output.WriteLine($"Озвучка {watch.ElapsedMilliseconds} мс");
        watch.Restart(); var heard = await Get<VoiceInput>().RecognizeAsync(clip, default); output.WriteLine($"Распознавание {watch.ElapsedMilliseconds} мс: {heard.Raw}"); Assert.Contains("えきはどこですか", heard.Kana.Replace(" ", ""));
    }

    class Host : IDisposable { readonly MacEngineHost host = new(); public void Own(Process p) => typeof(MacEngineHost).GetMethod("Own", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(host, [p]); public void Dispose() => host.Dispose(); }

    [Fact]
    public async Task Engine_is_closed_with_the_app()
    {
        using var p = Process.Start(new ProcessStartInfo("/bin/sleep", "100") { UseShellExecute = false })!; int id = p.Id;
        using (var h = new Host()) h.Own(Process.GetProcessById(id));
        await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
    }
}
