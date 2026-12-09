using System.Diagnostics;
using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Core.Speech;
using JapaneseCompanion.Desktop;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Фраза пополам на настоящих моделях. Японскую часть говорит VOICEVOX, русскую — записи Piper (ru_RU-irina-medium) из .local/test/ru-words: они нужны только тестам.
/// Запуск: JC_REAL=1 dotnet test --filter Category=Real
/// </summary>
[Trait("Category", "Real")]
public class RussianPartTests(ITestOutputHelper output)
{
    public static bool Enabled => RealEngineTests.Enabled;

    static readonly (string Before, string Ru, string After)[] Mixed =
    [
        ("すみません、", "аптека", "はどこですか。"), ("わたしは", "зубную щётку", "がほしいです。"), ("これは", "полотенце", "ですか。"), ("すみません、", "зарядку", "はありますか。"),
        ("この", "кошелёк", "はいくらですか。"), ("", "носки", "はどこですか。"), ("きのう", "озеро", "をみました。"), ("", "вилку", "をおねがいします。"), ("", "лекарство от кашля", "をください。"),
        ("すみません、", "обменник", "はどこですか。"), ("", "расческа", "がほしいです。"), ("あの", "здание", "はなんですか。"), ("わたしは", "вегетарианец", "です。"), ("", "молоко", "をのみます。"),
        ("すみません、", "кондиционер", "がつきません。"), ("きょうは", "очень жарко", "ですね。"), ("", "мыло", "をかいたいです。"), ("この", "рубашка", "はいくらですか。"), ("", "зонтик", "をかしてください。"),
        ("この", "блюдо", "はからいですか。"), ("", "поезд", "はなんじですか。"), ("すみません、", "больница", "はどこですか。"), ("", "сувенир", "をかいたいです。"), ("すみません、", "пляж", "はちかいですか。"),
    ];
    static readonly string[] Japanese =
    [
        "コーヒーをください。", "きのう ともだちと えいがを みました。", "すみません、トイレはどこですか。", "パスポートはありますか。", "エレベーターはあちらです。", "カードでおねがいします。",
        "あしたは しんかんせんで おおさかへ いきます。", "わたしは イワンです。ロシアから きました。", "アイスクリームを ふたつ ください。", "この ラーメンは とても おいしいです。", "チェックアウトは じゅういちじです。",
        "タクシーを よびましょうか。", "はい、だいじょうぶです。", "いいえ、けっこうです。", "モスクワに すんで います。", "エアコンが つきません。", "スーツケースが おもいです。", "ワイファイの パスワードは なんですか。",
        "ジュースを ください。", "わたしは サッカーが すきです。", "コンビニは どこですか。", "カメラを わすれました。", "すみません、もう いちど おねがいします。", "いっしょに カラオケに いきませんか。",
    ];
    static readonly string[] Russian = ["где здесь вокзал", "я не понимаю", "как сказать что я потерял паспорт", "давай поговорим о погоде"];

    [Fact(Skip = "Нужны движки: JC_REAL=1", SkipUnless = nameof(Enabled))]
    public async Task Russian_parts_are_heard_and_japanese_is_not_mistaken()
    {
        var dir = Directory.CreateTempSubdirectory("jc-real").FullName;
        using (var services = App.Services(AppPaths.Find() with { Data = dir }))
        {
            await services.GetRequiredService<IEngines>().StartAsync((_, _) => { }, default);
            var tts = services.GetRequiredService<ITextToSpeech>(); var voice = services.GetRequiredService<VoiceInput>();
            int[] speakers = [2, 3, 8, 11, 13, 14, 16]; int found = 0, wrongJa = 0, n = 0; var watch = new Stopwatch();
            async Task<Transcript> Hear(AudioClip c) { watch.Start(); try { return await voice.RecognizeAsync(c, default); } finally { watch.Stop(); n++; } }
            for (int i = 0; i < Mixed.Length; i++)
            {
                var (before, ru, after) = Mixed[i]; int spk = speakers[i % speakers.Length]; var pause = new short[(int)(16000 * new[] { 0, 0.15, 0.3 }[i % 3])];
                var parts = new List<short[]>();
                if (before.Length > 0) parts.AddRange([Samples(await tts.SynthesizeAsync(before, spk, 1, default)), pause]);
                parts.AddRange([Speak(ru), pause, Samples(await tts.SynthesizeAsync(after, spk, 1, default))]);
                var heard = await Hear(Clip(parts)); bool ok = DialogueService.HasRussian(heard.Kana); if (ok) found++;
                output.WriteLine($"{(ok ? "  " : "!!")} {before}[{ru}]{after} => {heard.Kana}");
            }
            for (int i = 0; i < Japanese.Length; i++)
            {
                var heard = await Hear(Clip([Samples(await tts.SynthesizeAsync(Japanese[i], speakers[i % speakers.Length], 1, default))]));
                bool bad = DialogueService.HasRussian(heard.Kana); if (bad) wrongJa++;
                output.WriteLine($"{(bad ? "!!" : "  ")} {Japanese[i]} => {heard.Kana}");
            }
            int whole = 0;
            foreach (var text in Russian)
            {
                var heard = await Hear(Clip([Speak(text)])); bool ok = !heard.Kana.Any(JapaneseCompanion.Core.Japanese.KanaText.IsKana); if (ok) whole++;
                output.WriteLine($"{(ok ? "  " : "!!")} {text} => {heard.Kana}");
            }
            output.WriteLine($"Русские вставки найдены в {found} из {Mixed.Length}, ложных в японских {wrongJa} из {Japanese.Length}, русских фраз целиком {whole} из {Russian.Length}, в среднем {watch.ElapsedMilliseconds / n} мс на фразу");
            Assert.Equal(0, wrongJa); Assert.True(found >= Mixed.Length * 3 / 4, $"Найдено {found}"); Assert.True(whole >= Russian.Length - 1, $"Целиком {whole}");
        }
        SqliteConnection.ClearAllPools(); Directory.Delete(dir, true);
    }

    /// <summary>Gemma понимает, чего хочет ученик: слово, «как сказать» или другая тема.</summary>
    [Fact(Skip = "Нужны движки: JC_REAL=1", SkipUnless = nameof(Enabled))]
    public async Task Teacher_answers_russian_parts_with_local_model()
    {
        var dir = Directory.CreateTempSubdirectory("jc-real").FullName;
        using (var services = App.Services(AppPaths.Find() with { Data = dir }))
        {
            await services.GetRequiredService<IEngines>().StartAsync((_, _) => { }, default); var d = services.GetRequiredService<DialogueService>();
            var scene = new CustomScene { Id = CustomScene.NewId(), Title = "Прогулка по Киото", Partner = "японский друг", Goal = "поболтать о поездке" }; CustomScenes.Set([scene]);
            // Ожидаемое: kind и то, что должно быть в японской фразе (каной), если она нужна.
            (string Scene, string Said, string Kind, string Has)[] cases =
            [
                ("pharmacy", "すみません、 жаропонижающее はありますか", "word", "ねつ"), ("cafe", "すみません аптека はどこですか", "word", "くすり|やっきょく"), ("hotel", "полотенце をください", "word", "タオル"),
                ("station", "как сказать что я потерял билет", "phrase", "きっぷ"), ("restaurant", "как сказать у меня аллергия на орехи", "phrase", "アレルギー"),
                (scene.Id, "давай поговорим о погоде", "steer", ""), (scene.Id, "давай лучше поговорим про еду", "steer", ""),
            ];
            int wrong = 0;
            foreach (var (id, said, kind, has) in cases)
            {
                var s = await d.StartAsync(id, "ollama"); var t = await d.AddLearnerTurnAsync(s, said, null); var watch = Stopwatch.StartNew(); var reply = await d.AnswerAsync(s, t, default);
                string phrase = t.Recommended ?? ""; bool ok = kind == "steer" ? t.Recommended is null && reply.Kana != s.Turns[0].Kana : has.Split('|').Any(h => JapaneseCompanion.Core.Japanese.KanaText.Key(phrase).Contains(JapaneseCompanion.Core.Japanese.KanaText.Key(h)));
                if (!ok) wrong++;
                output.WriteLine($"{(ok ? "  " : "!!")} {watch.ElapsedMilliseconds} мс | {said} | {phrase} | {t.Explanation} | {reply.Kana} | {reply.HintKana}");
            }
            CustomScenes.Set([]);
            Assert.True(wrong <= 1, $"Неверно {wrong}");
        }
        SqliteConnection.ClearAllPools(); Directory.Delete(dir, true);
    }

    /// <summary>Записи делает scripts/russian-test-voice.py (Piper): в sherpa-onnx 2 у Piper нет своего фонемайзера.</summary>
    static short[] Speak(string text)
    {
        var path = Path.Combine(AppPaths.Find().Engines, "test", "ru-words", text + ".wav");
        Assert.True(File.Exists(path), $"Нет {path}: запустите python scripts/russian-test-voice.py");
        var bytes = File.ReadAllBytes(path); int rate = BitConverter.ToInt32(bytes, 24);
        return Samples(new(bytes[44..], rate));
    }

    static short[] Samples(AudioClip c)
    {
        var x = new short[c.Pcm.Length / 2]; for (int i = 0; i < x.Length; i++) x[i] = BitConverter.ToInt16(c.Pcm, i * 2);
        if (c.SampleRate == 16000) return x;
        int n = (int)((long)x.Length * 16000 / c.SampleRate); var r = new short[n];
        // Усредняем соседние отсчёты: простое прореживание даёт призвуки, которых нет в микрофоне.
        double step = (double)c.SampleRate / 16000;
        for (int i = 0; i < n; i++) { int a = (int)(i * step), b = Math.Min(x.Length, Math.Max(a + 1, (int)((i + 1) * step))); double sum = 0; for (int k = a; k < b; k++) sum += x[k]; r[i] = (short)(sum / (b - a)); }
        return r;
    }

    static AudioClip Clip(IEnumerable<short[]> parts) => new([.. parts.SelectMany(p => p).SelectMany(BitConverter.GetBytes)], 16000);
}
