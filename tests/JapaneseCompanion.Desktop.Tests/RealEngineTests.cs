using JapaneseCompanion.Core.Learning;
using System.Diagnostics;
using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Core.Japanese;
using JapaneseCompanion.Core.Speech;
using JapaneseCompanion.Core.Textbook;
using JapaneseCompanion.Desktop;
using JapaneseCompanion.Infrastructure.Textbook;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Настоящие Gemma, VOICEVOX и ReazonSpeech. Запуск: JC_REAL=1 dotnet test --filter Category=Real</summary>
[Trait("Category", "Real")]
public class RealEngineTests(ITestOutputHelper output)
{
    public static bool Enabled => Environment.GetEnvironmentVariable("JC_REAL") == "1";

    // Ответы не совпадают с подсказками. Формат: фраза=ожидаемая следующая реплика; «!» — в фразе есть ошибка ученика.
    const string Cafe = "ふたりです=seat|いいえ、あちらがいいです=othertable|いくらですか=othertable|こうちゃをください=size|ふたつおねがいします=food|いいえ、たべません=nofood|トイレはどこですか=nofood|!うちを のみます=serve|いいえ、にかいめです=country|モスクワからきました=tomorrow|!おおさかを いきます=pay|げんきんです=bye";
    const string Station = "!おおさかを いきます=when|あしたいきます=time|じゅういちじです=who|ひとりでいきます=tickets|いくらですか=tickets|いちまいください=back|きょうかえります=platform|もういちどおねがいします=platform|はい=what|おしろをみます=bye";
    const string Meeting = "イワンです。どうぞよろしく=country|モスクワからきました=job|たなかさんは？=job|エンジニアです=wake|!はちじを おきます=weekend|ほんをよみます=japanese|がっこうでべんきょうします=eat|!パンを たべます=invite|すみません、あしたはちょっと=no";
    const string Hotel = "イワンです=nights|よんぱくです=passport|はい、どうぞ=breakfast|いいえ、たべません=nobreakfast|ワイファイのパスワードは？=nobreakfast|!きょうとを いきます=room|はい=question|いいえ、ありません=luggage|だいじょうぶです=bye";
    const string Restaurant = "いいえ、ありません=people|ひとりです=seat|カウンターがいいです=drink|おちゃをください=food|おすすめはなんですか=food|すしにします=often|ときどきたべます=taste|!とても おいしいでした=more|アイスクリームをください=dessert|いいですね、ください=pay|げんきんでおねがいします=bye";
    const string Directions = "すみません、えきへいきたいです=station|いいえ、わかりません=together|きょうとへいきます=time|ちかいですか=time|よじのでんしゃです=now|はい=from|モスクワからきました=what|!ならへ しかを みました=ticket|はい、あります=has";
    const string Pharmacy = "おなかがいたいです=when|けさからです=fever|はい、すこしあります=high|はい=allergy|いいえ=after|わかりました=pay|カードでおねがいします=rest|!はい、ホテルを やすみます=bye";

    [Theory(Skip = "Нужны движки: JC_REAL=1", SkipUnless = nameof(Enabled))] [InlineData("cafe", Cafe)] [InlineData("station", Station)] [InlineData("meeting", Meeting)]
    [InlineData("hotel", Hotel)] [InlineData("restaurant", Restaurant)] [InlineData("directions", Directions)] [InlineData("pharmacy", Pharmacy)]
    public async Task Whole_scene(string scene, string script)
    {
        var dir = Directory.CreateTempSubdirectory("jc-real").FullName; var times = new List<long>(); int wrong = 0, lost = 0, misheard = 0;
        using (var services = App.Services(AppPaths.Find() with { Data = dir }))
        {
            await services.GetRequiredService<IEngines>().StartAsync((name, state) => Assert.NotEqual(EngineState.Failed, state), default);
            var d = services.GetRequiredService<DialogueService>(); var tts = services.GetRequiredService<ITextToSpeech>(); var voice = services.GetRequiredService<VoiceInput>();
            Assert.Contains(await tts.GetVoicesAsync(default), v => v is { Id: 2, Credit: "VOICEVOX:四国めたん" });
            var s = await d.StartAsync(scene, "ollama");
            foreach (var step in script.Split('|').Select(x => x.Split('=')))
            {
                bool mistake = step[0][0] == '!'; var text = step[0].TrimStart('!');
                // Ученика изображает синтезированный голос; дальше идёт подтверждённый текст.
                var heard = await voice.RecognizeAsync(await tts.SynthesizeAsync(text, 3, 0.9, default), default); bool same = KanaText.Key(heard.Kana) == KanaText.Key(text); if (!same) misheard++;
                var watch = Stopwatch.StartNew(); var turn = await d.AddLearnerTurnAsync(s, text, heard.Raw); var reply = await d.AnswerAsync(s, turn, default); await tts.SynthesizeAsync(reply.Ja, 2, 0.9, default); times.Add(watch.ElapsedMilliseconds);
                bool good = turn.Verdict is "correct" or "natural_variant"; if (good == mistake) wrong++;
                if (s.LineId != step[1]) lost++;
                output.WriteLine($"{times[^1]} мс | {text} | {(same ? "=" : heard.Raw)} | {(good == mistake ? "НЕВЕРНО " : "")}{turn.Verdict} {turn.Recommended} {turn.Explanation} | {(s.LineId == step[1] ? "" : "НЕ ТУДА ")}{s.LineId}");
                if (s.LineId != step[1]) break;
            }
            output.WriteLine($"Реплик {times.Count}, среднее {times.Average():0} мс, максимум {times.Max()} мс, неверных оценок {wrong}, не расслышано {misheard}");
            Assert.Equal(0, lost); Assert.Equal(SessionStatus.Finished, s.Status);
        }
        SqliteConnection.ClearAllPools(); Directory.Delete(dir, true);
        Assert.True(times.Average() < 4000); Assert.True(wrong <= 2, $"Неверных оценок {wrong}");
    }

    /// <summary>Своя сцена с локальной Gemma: разговор свободный, реплики не пустые и с верным чтением.</summary>
    [Theory(Skip = "Нужны движки: JC_REAL=1", SkipUnless = nameof(Enabled))] [InlineData(Gender.Female)] [InlineData(Gender.Male)]
    public async Task Own_scene_with_local_model(Gender gender)
    {
        var dir = Directory.CreateTempSubdirectory("jc-real").FullName;
        using (var services = App.Services(AppPaths.Find() with { Data = dir }))
        {
            await services.GetRequiredService<IEngines>().StartAsync((name, state) => Assert.NotEqual(EngineState.Failed, state), default);
            var scene = new CustomScene { Id = CustomScene.NewId(), Title = "Парикмахерская", Partner = "парикмахер", Goal = "записаться на стрижку на завтра и сказать, как подстричь" }; CustomScenes.Set([scene]);
            var d = services.GetRequiredService<DialogueService>(); var watch = Stopwatch.StartNew();
            var s = await d.StartAsync(scene.Id, "ollama", new(gender == Gender.Female ? 2 : 11, "", "", gender)); output.WriteLine($"{watch.ElapsedMilliseconds} мс | {s.Turns[0].Kana} | {s.Turns[0].Ru} | подсказка: {s.Turns[0].HintKana}");
            foreach (var text in new[] { "あした かみを きりたいです", "!じゅうじを おねがいします", "みじかく おねがいします", "いくらですか" })
            {
                watch.Restart(); var t = await d.AddLearnerTurnAsync(s, text.TrimStart('!'), null); var r = await d.AnswerAsync(s, t, default);
                output.WriteLine($"{watch.ElapsedMilliseconds} мс | {text} | {t.Verdict} {t.Recommended} {t.Explanation} | {r.Kana} | {r.Ru}");
                Assert.False(string.IsNullOrWhiteSpace(r.Kana)); Assert.All(r.Kana, c => Assert.False(c is >= '一' and <= '龯', r.Kana));
                if (s.Status == SessionStatus.Finished) break;
            }
        }
        SqliteConnection.ClearAllPools(); Directory.Delete(dir, true);
    }

    [Fact(Skip = "Нужны движки: JC_REAL=1", SkipUnless = nameof(Enabled))]
    public async Task Unknown_words_are_translated()
    {
        var dir = Directory.CreateTempSubdirectory("jc-real").FullName;
        using (var services = App.Services(AppPaths.Find() with { Data = dir }))
        {
            await services.GetRequiredService<IEngines>().StartAsync((_, _) => { }, default); var words = services.GetRequiredService<WordLookup>();
            foreach (var (text, part) in new[] { ("くすりを ください。", "くすり"), ("まどを あけて ください。", "まど"), ("この みちは ながいです。", "みち"), ("この みちは ながいです。", "なが"), ("ねこがすきです。", "ねこ"), ("あめですね。", "あめ"), ("なつやすみに うみへ いきます。", "なつ"), ("にもつは おもいですか。", "おも") })
            {
                var w = Glossary.Find(text, text.IndexOf(part))!; var t = Stopwatch.StartNew(); var m = await words.TranslateAsync(text, w, default);
                output.WriteLine($"{text} [{w.Text}] {m.Word} = {m.Ru} ({(m.FromAi ? "AI" : "словарик")}, {t.ElapsedMilliseconds} мс)"); Assert.NotEmpty(m.Ru);
            }
            // Выделенный кусок фразы, правая кнопка.
            foreach (var (text, part) in new[] { ("とても いいですが、 もっと よければ いいです。", "もっと よければ"), ("きょうは なにを しましたか。", "なにを しましたか"), ("しんかんせんで おおさかへ いきます。", "おおさかへ いきます") })
            {
                var t = Stopwatch.StartNew(); var m = await words.TranslatePartAsync(text, part, default);
                output.WriteLine($"{text} [{part}] = {m.Ru} ({t.ElapsedMilliseconds} мс)"); Assert.NotEmpty(m.Ru); Assert.DoesNotContain(m.Ru, c => KanaText.IsKana(c));
            }
        }
        SqliteConnection.ClearAllPools(); Directory.Delete(dir, true);
    }

    /// <summary>Весь учебник пользователя: JC_BOOK=путь к PDF. Вывод только со счётчиками и вопросами AI, без текста книги.</summary>
    [Fact(Skip = "Нужны движки: JC_REAL=1", SkipUnless = nameof(Enabled))]
    public async Task Whole_textbook_is_imported()
    {
        if (Environment.GetEnvironmentVariable("JC_BOOK") is not { } book) return;
        var dir = Environment.GetEnvironmentVariable("JC_BOOK_DATA") ?? Directory.CreateTempSubdirectory("jc-book").FullName;
        using var services = App.Services(AppPaths.Find() with { Data = dir }); var store = services.GetRequiredService<ITextbookStore>(); var t = Stopwatch.StartNew();
        await services.GetRequiredService<TextbookImporter>().ImportAsync(book, new Progress<string>(), default); output.WriteLine($"Импорт {t.Elapsed.TotalSeconds:0} с");
        for (int n = 1; n <= 25; n++)
        {
            var f = await store.FragmentsAsync(n, null); Assert.NotNull(LessonPractice.Pick(f, 1, 1));
            output.WriteLine($"Урок {n}: с. {f.Min(x => x.PrintedPage)}-{f.Max(x => x.PrintedPage)}, слов {(await store.WordsAsync(n)).Count}, проверить {f.Count(x => x.Status == FragmentStatus.Review)} из {f.Count}, для вопросов {f.Count(x => x.Section is TextbookParser.Patterns or TextbookParser.Examples && x.Status != FragmentStatus.Review)}; {string.Join(' ', f.GroupBy(x => x.Section).Select(g => $"{g.Key}:{g.Count()}"))}");
        }
        Assert.Empty(await store.FragmentsAsync(26, null));
        await services.GetRequiredService<IEngines>().StartAsync((_, _) => { }, default); var d = services.GetRequiredService<DialogueService>();
        foreach (var n in new[] { 9, 10 })
        {
            var s = await d.StartAsync(LessonPractice.SceneId(n), "ollama");
            for (int i = 0; i < LessonPractice.Questions; i++) { var q = s.Turns[^1]; output.WriteLine($"[{q.Source}] {q.Ja} | {q.Kana} | {q.Ru} | {q.HintKana} | {q.HintRu}"); t.Restart(); await d.AnswerAsync(s, await d.AddLearnerTurnAsync(s, q.HintKana ?? "はい", null), default); }
        }
    }

    [Fact(Skip = "Нужны настоящие движки: JC_REAL=1", SkipUnless = nameof(Enabled))]
    public async Task Course_answers_are_judged()
    {
        using var services = App.Services(AppPaths.Find() with { Data = Directory.CreateTempSubdirectory("jc-course").FullName });
        await services.GetRequiredService<IEngines>().StartAsync((_, _) => { }, default); var ai = services.GetRequiredService<JapaneseCompanion.Infrastructure.Ai.OllamaProvider>();
        output.WriteLine(string.Join(" | ", (await services.GetRequiredService<ITextToSpeech>().GetVoicesAsync(default)).Select(v => v.Title)));
        // Плюс — ответ верный, но не записан среди образцов; минус — ошибка.
        string[] cases = ["+1.1.0 ぼくはエンジニアです", "-1.1.2 アンナさんはいしゃです", "-1.3.0 かいしゃのロシアです", "-1.2.1 たなかさんはいしゃです", "+2.3.0 これはなにですか", "-3.3.0 みずがください", "+3.3.0 すみません、みずをください", "+4.1.1 あしたはしごとをしません", "-4.1.2 きのうべんきょうしません", "-4.2.0 ろくじでおきます", "+5.1.0 わたしはきょうとへあしたいきます", "-5.1.1 きのうぎんこうへいきます",
            "-5.2.0 バスにえきへいきます", "+5.3.2 だれといっしょにいきますか", "-6.1.0 パンがたべます", "+6.1.2 わたしはしゃしんをとります", "-6.2.2 なにもたべました", "-6.2.0 なにをたべますか", "+6.4.1 コーヒーをいっしょにのみませんか", "+6.4.0 きょうとへいっしょにいきませんか", "-6.4.2 えきにあいましょう", "-7.1.0 はしをたべます", "-7.2.0 ともだちをほんをあげます", "-7.3.1 たなかさんにかさをかしました",
            "+7.4.1 いいえ、まだかいません", "-7.4.1 いいえ、かいませんでした", "+8.1.0 このラーメンはとてもおいしいです", "-8.2.1 いくないです", "-8.3.0 きれいへやです", "-8.3.1 あたらしいのくるまです", "+8.4.2 たかいですけど、おいしいです", "-8.4.2 やすいですが、おいしいです",
            "-9.1.0 にほんりょうりをすきです", "+9.1.0 にほんりょうりがだいすきです", "-9.2.1 じかんにあります", "-9.3.1 えいごがあまりわかります", "-9.3.0 にほんごにすこしわかります", "+9.4.1 あついから、みずをのみます", "-9.4.0 かいませんから、おかねがありません",
            "-10.1.1 にわにねこがあります", "-10.2.0 なかのかばんです", "+10.3.0 すみません、トイレはどちらですか", "-10.3.2 たなかさんはどこにありますか", "-10.4.0 へやにだれもいます", "+10.4.2 たまごやパンがあります",
            "-11.1.0 みっつをサンドイッチください", "+11.1.0 サンドイッチをみっつおねがいします", "-11.2.1 よっつです", "+11.2.0 さんまいください", "-11.3.1 さんじかかります", "-11.3.2 にほんにいちじかんいます", "+11.4.2 いちまいだけください",
            "-12.1.0 さむいでした", "-12.1.1 いかったです", "-12.2.0 いいえ、たかいじゃありませんでした", "-12.3.0 きょうとはとうきょうよりにぎやかです", "+12.3.2 ちかてつがはやいです", "+12.4.2 このラーメンがいちばんうまいです", "-12.4.1 のみものでコーヒーをいちばんすきです",
            "-13.1.0 あたらしいスマホをほしいです", "+13.2.1 にほんごをならいたいです", "-13.3.0 こうえんへさくらをみるにいきます", "-14.1.0 のみて", "+14.2.0 おなまえをここにかいてください", "-14.3.1 あめがふります", "-14.4.0 しゃしんをとりますか",
            "-15.1.0 ここにすわるもいいですか", "+15.2.1 ここにじてんしゃをおいてはいけません", "-15.3.2 しっていません", "-16.1.0 きょうとへいきて、おてらをみます", "-16.3.1 やすいで、おいしいです", "-16.2.0 ごはんをたべるから、さんぽします",
            "-17.1.0 しんぱいしなくてください", "+17.2.0 うちにかえらないといけません", "-17.3.2 いいえ、はらわなくていけません", "-18.1.0 にほんりょうりをつくりますことができます", "+18.3.0 りょこうまえにきっぷをかいます",
            "-19.1.0 すしをたべることがありますか", "+19.1.1 さくらをみたことはありません", "-19.3.0 さむいになりました", "-20.1.1 あしたははたらきない", "+20.2.0 このラーメン、おいしい", "-20.2.1 きのうはあめだ",
            "-21.1.0 たなかさんはきますとおもいます", "+21.2.1 ともだちはにほんにいくといっていました", "-21.3.0 たなかさんはうちにいますでしょう", "-22.1.0 コーヒーをのんでいるのひとはたなかさんです", "-22.3.0 ぼうしをきているひとはだれですか",
            "-23.1.0 さむいのとき、あついおちゃをのみます", "-23.3.0 ひだりへまがったと、ゆうびんきょくがあります", "-24.1.0 せんせいがわたしにほんをあげました", "+24.2.1 たなかさんがかさをかしてくださいました", "-24.3.1 たなかさんにしゃしんをとってくれました",
            "-25.1.1 やすいたら、かいます", "+25.2.0 にほんについたら、メールをおくります", "-25.3.0 つかれたも、べんきょうします"];
        int wrong = 0;
        foreach (var c in cases)
        {
            var p = c[1..].Split(' ', 2); var point = Course.Point(CoursePlan.PointId("x:" + p[0])); var r = Prompts.Parse<Assessment>((await ai.CompleteAsync(Prompts.Task(point, point.Items[p[0][^1] - '0'], p[1]), default)).Json);
            bool ok = r.Verdict is "correct" or "natural_variant", fine = r.Verdict != "uncertain" && ok == (c[0] == '+'); if (!fine) wrong++;
            output.WriteLine($"{(fine ? "  " : "!!")} {c} → {r.Verdict} | {r.Recommended} | {r.ExplanationRu}");
        }
        output.WriteLine($"Не совпало: {wrong} из {cases.Length}"); Assert.InRange(wrong, 0, 11);
    }
}
