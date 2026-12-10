using JapaneseCompanion.Core.Ai;
using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Core.Japanese;
using JapaneseCompanion.Core.Learning;
using JapaneseCompanion.Core.Textbook;
using JapaneseCompanion.Infrastructure.Japanese;
using JapaneseCompanion.Infrastructure.Persistence;

public class Clock : TimeProvider
{
    public DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

public class CourseTests : IDisposable
{
    readonly Db db = new(); readonly KanaReader kana = new(); readonly Clock clock = new(); readonly ReviewStore reviews; readonly MemoryStore memory; readonly CourseRunner course; readonly FakeAi ai = new(false); readonly DialogueService d;
    public CourseTests()
    {
        reviews = new(db.Factory); memory = new(db.Factory); var books = new TextbookStore(db.Factory, kana); course = new(memory, reviews, kana, clock, books);
        d = new(db.Store, [ai], kana, clock, null, books, course);
    }
    public void Dispose() => db.Dispose();

    Task<Turn> Say(Session s, string text) => Answer(s, text, false);
    async Task<Turn> Answer(Session s, string text, bool hint) => await d.AnswerAsync(s, await d.AddLearnerTurnAsync(s, text, null, hint), default);

    /// <summary>Верный ответ на текущий шаг.</summary>
    async Task<string> Right(Session s)
    {
        var step = CourseRunner.Step(s)!;
        return step[0] switch { 'x' => Course.Point(CoursePlan.PointId(step)).Items[step[^1] - '0'].Answers[0], 't' => s.Turns[^1].HintKana!, _ => (await reviews.FindAsync(step[2..]))!.Word };
    }
    async Task Finish(Session s) { while (s.Status == SessionStatus.Active) if (CourseRunner.IsIntro(CourseRunner.Step(s))) await d.ContinueAsync(s); else await Say(s, await Right(s)); }

    [Fact]
    public void Course_is_complete()
    {
        Assert.Equal(Enumerable.Range(1, 25), Course.Lessons.Select(l => l.Number)); Assert.Equal(43, Course.Points.Count(p => p.Lesson <= 12)); Assert.InRange(Course.Points.Count, 80, 90);
        Assert.All(Course.Lessons, l => Assert.Equal(2, l.Talks.Count));
        Assert.All(Course.Points, p => { Assert.Equal(3, p.Items.Count); Assert.All(new[] { p.Text, p.Watch, p.Instruction, p.Example.Kana, p.Sample.Cue }, Assert.NotEmpty); });
        var japanese = Course.Points.SelectMany(p => p.Items.Append(p.Sample).SelectMany(i => i.Answers).Append(p.Example.Kana)).Concat(Course.Lessons.SelectMany(l => l.Talks).SelectMany(t => new[] { t.Question.Kana, t.Hint.Kana }));
        Assert.All(japanese, t => Assert.All(t, c => Assert.True(KanaText.IsKana(c) || "。、 ".Contains(c), $"{c} в {t}")));
        // Распознавание и клавиатура дают кану: чтение образца не должно её менять.
        Assert.All(japanese, t => Assert.Equal(KanaText.Key(t), KanaText.Key(kana.Read(t))));
    }

    [Fact]
    public void Japanese_lines_have_translation() =>
        Assert.All(Course.Points.SelectMany(p => p.Items.Append(p.Sample)), i => Assert.Equal(i.Cue.Any(KanaText.IsKana), i.Ru.Length > 0));

    [Fact]
    public async Task Lesson_goes_from_overview_to_tasks_and_talk()
    {
        var s = await d.StartAsync("lesson-6", "fake"); Assert.StartsWith("Урок 6", s.Turns[0].Task); Assert.Contains("を: что делаете", s.Turns[0].Task); Assert.Equal("", s.Turns[0].Ja);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => { await d.ContinueAsync(s); await d.ContinueAsync(s); await d.ContinueAsync(s); });
        Assert.StartsWith("Новая тема", s.Turns[1].Task); Assert.StartsWith("Задание 1 из 3", s.Turns[2].Task); Assert.Contains("Пример:", s.Turns[2].Task); Assert.Equal("Ем хлеб.", s.Turns[2].Ru);
        var restored = (await db.Store.FindActiveAsync())!; Assert.Equal("2", restored.LineId); Assert.Equal("x:6.1.0", CourseRunner.Step(restored));
        await Finish(restored); Assert.Equal(SessionStatus.Finished, restored.Status); Assert.Equal(14, restored.Turns.Count(t => t.Role == TurnRole.Learner)); Assert.Empty(ai.Requests);
        Assert.All((await course.StatesAsync()).Where(p => p.Point.Lesson == 6), p => Assert.Equal(PointStatus.Known, p.Status));
    }

    [Fact]
    public async Task Unknown_answer_goes_to_ai_and_shows_sample()
    {
        var s = await d.StartAsync("lesson-6", "fake"); await d.ContinueAsync(s); await d.ContinueAsync(s);
        ai.Text("""{"verdict":"off_topic","recommended":"","explanationRu":"Другое."}""", """{"verdict":"natural_variant","recommended":"x","explanationRu":"y"}""", """{"verdict":"minor_error","recommended":"しゃしんをとる","explanationRu":"z"}""");
        await Say(s, "たべます"); var t = s.Turns[^2]; Assert.Equal(("minor_error", "パンを たべます。", "x:6.1.0"), (t.Verdict, t.Recommended, t.Step)); Assert.Contains("Ем хлеб.", ai.Requests[0].Input);
        await Say(s, "うたをききます"); Assert.Equal("natural_variant", s.Turns[^2].Verdict); Assert.Null(s.Turns[^2].Recommended);
        // Модель «исправила» на то же самое: оценке не верим.
        await Say(s, "しゃしんをとる"); Assert.Equal("uncertain", s.Turns[^2].Verdict);
        // わたしは необязательно, подсказка даёт «частично», «Не знаю» — «повторить». AI для этого не нужен.
        await d.ContinueAsync(s); await Answer(s, "わたしはなにをのみますか", true); Assert.Equal("correct", s.Turns[^2].Verdict); Assert.Equal(PointStatus.Partial, State("6.2", await course.StatesAsync()));
        await Say(s, CourseRunner.GiveUp); Assert.Equal(PointStatus.Repeat, State("6.2", await course.StatesAsync())); Assert.Equal(3, ai.Requests.Count);
        await d.RedoAsync(s, s.Turns[^2]); Assert.Equal("x:6.2.1", CourseRunner.Step(s)); await Say(s, "きのうなにをしましたか"); Assert.Equal(PointStatus.Partial, State("6.2", await course.StatesAsync()));
    }
    [Fact]
    public async Task Example_on_topic_card_can_be_repeated_aloud()
    {
        var s = await d.StartAsync("lesson-6", "fake"); await d.ContinueAsync(s); Assert.True(CourseRunner.IsRepeat(CourseRunner.Step(s)));
        var example = Course.Point("6.1").Example.Kana;
        await Say(s, "みずをたべます"); Assert.Equal(("minor_error", example), (s.Turns[^2].Verdict, s.Turns[^2].Recommended)); Assert.StartsWith("Задание 1 из 3", s.Turns[^1].Task);
        await d.RedoAsync(s, s.Turns[^2]); Assert.True(CourseRunner.IsRepeat(CourseRunner.Step(s))); await Say(s, example); Assert.Equal("correct", s.Turns[^2].Verdict);
        Assert.Empty(ai.Requests); Assert.Equal(PointStatus.New, State("6.1", await course.StatesAsync()));
    }

    static PointStatus State(string id, IReadOnlyList<PointState> all) => all.First(p => p.Point.Id == id).Status;

    [Fact]
    public async Task Diagnostic_sorts_topics_and_repeats_after_error()
    {
        var s = await d.StartAsync(CoursePlan.Diagnostic, "fake"); Assert.Null(s.Turns[0].HintKana); Assert.StartsWith("Задание 1 из 19", s.Turns[0].Task);
        await Say(s, CourseRunner.GiveUp); Assert.Equal("x:1.1.1", CourseRunner.Step(s)); await Say(s, await Right(s));
        await Say(s, CourseRunner.GiveUp); await Say(s, CourseRunner.GiveUp); await Finish(s);
        var all = await course.StatesAsync(); Assert.Equal((PointStatus.Partial, PointStatus.Repeat, PointStatus.Known, PointStatus.New), (State("1.1", all), State("1.2", all), State("1.3", all), State("7.1", all)));
        var day = CourseRunner.Steps(await d.StartAsync(CoursePlan.Daily, "fake")); Assert.Equal(["i:1.2", "x:1.2.0", "x:1.2.1", "x:1.2.2", "n:7.1"], day.Take(5));
    }

    [Fact]
    public async Task Seven_days_run_without_setup()
    {
        await new TextbookStore(db.Factory, kana).ReplaceAsync(new() { Title = "a", Path = "a", Hash = "1" }, new([], [.. new[] { "にく", "あいます[ともだちに～]", "[お]さけ", "みず", "パン", "わかりました。", "たまご" }.Select(k => new TextbookWord { Kana = k, Lesson = 6 })]));
        await memory.SaveWordAsync("えき", "станция", false, clock.Now.UtcDateTime); var seen = new List<string>();
        int fresh = Course.Points.Count(p => p.Lesson >= CoursePlan.FirstNewLesson);
        for (int day = 0; day < fresh + 3; day++, clock.Now = clock.Now.AddDays(1))
        {
            var s = await d.StartAsync(CoursePlan.Daily, "fake"); var steps = CourseRunner.Steps(s);
            Assert.InRange(steps.Count(x => x[0] == 'w'), day == 0 ? 4 : 0, CoursePlan.MaxWords); if (day == 0) Assert.Equal("Новое слово: станция", s.Turns[0].Task!.Split('\n')[0]);
            if (day < fresh) seen.Add(steps.Single(x => x[0] == 'n')); else Assert.Equal(2, steps.Count(x => x[0] == 'i'));
            await Finish(s);
        }
        Assert.Equal(Course.Points.Where(p => p.Lesson >= 6).Select(p => $"n:{p.Id}"), seen); Assert.Empty(ai.Requests);
        var card = (await reviews.FindAsync("えき"))!; Assert.True(card.Reps >= 3 && card.Lapses == 0 && card.Stability > 3, $"{card.Reps} {card.Stability}"); Assert.Contains("あいます", await reviews.KeysAsync());
        await memory.DeleteWordAsync((await memory.WordsAsync())[0].Id); Assert.Null(await reviews.FindAsync("えき"));
    }

    [Fact]
    public async Task Word_is_rescheduled_once_and_synonym_is_accepted()
    {
        await reviews.SaveAsync(new() { Key = "みるく", Word = "ミルク", Ru = "молоко", Reps = 1, Stability = 2, Difficulty = 5, LastAt = clock.Now.UtcDateTime.AddDays(-2), Due = clock.Now.UtcDateTime });
        await reviews.SaveAsync(new() { Key = "にく", Word = "にく", Ru = "мясо", Reps = 1, Stability = 2, Difficulty = 5, LastAt = clock.Now.UtcDateTime.AddDays(-2), Due = clock.Now.UtcDateTime.AddMinutes(1) });
        var s = await d.StartAsync(CoursePlan.Daily, "fake"); Assert.Equal("молоко", s.Turns[0].Ru); await Say(s, "ぎゅうにゅう"); Assert.Equal("correct", s.Turns[^2].Verdict); Assert.True((await reviews.FindAsync("みるく"))!.Stability > 2);
        await Say(s, "さかな"); Assert.Equal("にく", s.Turns[^2].Recommended); await d.RedoAsync(s, s.Turns[^2]); await Say(s, "にく"); var c = (await reviews.FindAsync("にく"))!; Assert.Equal((2, 1), (c.Reps, c.Lapses)); Assert.Equal(clock.Now.UtcDateTime.AddDays(1), c.Due);
    }

    [Fact]
    public void Fsrs_grows_after_success_and_shrinks_after_error()
    {
        var c = new ReviewCard { Key = "", Word = "", Ru = "" }; var now = clock.Now.UtcDateTime; Fsrs.Apply(c, Grade.Good, now); Assert.Equal(3.173, c.Stability, 3); Assert.Equal(now.AddDays(3), c.Due); Assert.Equal(5.28, c.Difficulty, 2);
        Fsrs.Apply(c, Grade.Good, now.AddDays(3)); Assert.InRange(c.Stability, 9, 12); double before = c.Stability;
        Fsrs.Apply(c, Grade.Again, now.AddDays(13)); Assert.InRange(c.Stability, 0.5, before / 2); Assert.Equal(1, c.Lapses);
    }
}
