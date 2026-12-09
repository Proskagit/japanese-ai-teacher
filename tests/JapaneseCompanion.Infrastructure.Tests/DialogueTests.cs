using JapaneseCompanion.Core.Ai;
using JapaneseCompanion.Core.Conversation;
using Microsoft.EntityFrameworkCore;

public class DialogueTests : IDisposable
{
    const string Ok = """{"verdict":"correct","recommended":"","explanationRu":""}""";
    const string Free = """{"verdict":"correct","recommended":"","explanationRu":"","replyJa":"はい。","replyKana":"はい。","replyRu":"Да.","hintKana":"はい","hintRu":"да","finished":false}""";
    readonly Db db = new();
    public void Dispose() => db.Dispose();
    static string Next(string id) => $$"""{"next":"{{id}}"}""";

    async Task<(Session, Turn Learner, Turn Reply)> Say(FakeAi ai, string text)
    {
        var d = db.Service(ai); var s = await d.StartAsync("cafe", "fake"); var t = await d.AddLearnerTurnAsync(s, text, null);
        return (s, t, await d.AnswerAsync(s, t, default));
    }

    [Fact]
    public async Task Own_scene_is_free_dialogue_even_with_local_model()
    {
        var scene = new CustomScene { Id = CustomScene.NewId(), Title = "Баня", Partner = "банщик", Goal = "попариться" }; CustomScenes.Set([scene]);
        var ai = new FakeAi(false).Text("""{"replyJa":"いらっしゃいませ。昼ごはんは食べましたか。","replyKana":"いらっしゃいませ。ちゅうごはんは たべましたか。","replyRu":"Добро пожаловать.","hintKana":"はい","hintRu":"да"}""", Free);
        var d = db.Service(ai); var s = await d.StartAsync(scene.Id, "fake", new(11, "Kurono Takehiro", "", JapaneseCompanion.Core.Speech.Gender.Male));
        Assert.Equal(SessionStatus.Active, s.Status); Assert.Equal(11, s.Voice); Assert.Contains("ひるごはん", s.Turns[0].Kana.Replace(" ", "")); Assert.Contains("Ты мужчина", ai.Requests[0].Input); Assert.Contains("банщик", ai.Requests[0].Input);
        var t = await d.AddLearnerTurnAsync(s, "はい", null); var reply = await d.AnswerAsync(s, t, default); Assert.Equal("dialogue", ai.Requests[1].Name); Assert.Contains("Ты мужчина", ai.Requests[1].Input); Assert.Equal("はい。", reply.Kana);
        Assert.Equal("Баня", (await db.Store.GetAsync(s.Id)) is { } saved ? Scenes.Find(saved.SceneId).Title : null);
        CustomScenes.Set([]); Assert.Equal("Своя сцена", Scenes.Find(scene.Id).Title);
    }

    static string Help(string kind, string kana, string words = "", string reply = "") => $$"""{"kind":"{{kind}}","phraseJa":"{{kana}}","phraseKana":"{{kana}}","phraseRu":"Где аптека?","words":[{{words}}],"explanationRu":"Аптека - くすりや.","replyJa":"{{reply}}","replyKana":"{{reply}}","replyRu":"","hintKana":"","hintRu":""}""";

    [Fact]
    public async Task Russian_word_gets_japanese_phrase_card_and_same_question()
    {
        var ai = new FakeAi(false).Text(Help("word", "すみません、くすりやは どこですか。", """{"kana":"くすりや","ru":"аптека"}"""), Ok);
        var memory = new JapaneseCompanion.Core.Learning.LearningMemory(new JapaneseCompanion.Infrastructure.Persistence.MemoryStore(db.Factory), new JapaneseCompanion.Infrastructure.Japanese.KanaReader(), TimeProvider.System);
        var d = new DialogueService(db.Store, [ai], new JapaneseCompanion.Infrastructure.Japanese.KanaReader(), TimeProvider.System, memory);
        var s = await d.StartAsync("cafe", "fake"); var asked = s.Turns[^1];
        var t = await d.AddLearnerTurnAsync(s, "すみません аптека はどこですか", null); var reply = await d.AnswerAsync(s, t, default);
        Assert.Equal("help", ai.Requests[0].Name); Assert.Contains("аптека", ai.Requests[0].Input); Assert.Contains("по плану", ai.Requests[0].Input);
        Assert.Equal(DialogueService.HelpVerdict, t.Verdict); Assert.Equal("すみません、くすりやは どこですか。", t.Recommended); Assert.Equal("Аптека - くすりや. Скажите фразу целиком по-японски.", t.Explanation);
        Assert.Equal(asked.Kana, reply.Kana); Assert.Equal("すみません、くすりやは どこですか。", reply.HintKana); Assert.Equal("welcome", s.LineId);
        Assert.Contains((await memory.LoadAsync()).Words, w => w.Word.Word == "くすりや" && w.Word.Ru == "аптека");
        // Потом ученик говорит фразу целиком, и разговор идёт дальше обычным порядком.
        var next = await d.AddLearnerTurnAsync(s, "ふたりです", null); await d.AnswerAsync(s, next, default); Assert.Equal("seat", s.LineId);
        Assert.Equal(TurnStatus.Done, (await db.Store.GetAsync(s.Id))!.Turns.Single(x => x.Id == t.Id).Status);
    }

    [Fact]
    public async Task Free_dialogue_turns_where_learner_asks()
    {
        var scene = new CustomScene { Id = CustomScene.NewId(), Title = "Баня", Partner = "банщик", Goal = "попариться" }; CustomScenes.Set([scene]);
        var ai = new FakeAi(false).Text("""{"replyJa":"こんにちは。","replyKana":"こんにちは。","replyRu":"","hintKana":"","hintRu":""}""", Help("steer", "", reply: "てんきの はなしを しましょう。"));
        var d = db.Service(ai); var s = await d.StartAsync(scene.Id, "fake");
        var t = await d.AddLearnerTurnAsync(s, "давай поговорим о погоде", null); var reply = await d.AnswerAsync(s, t, default);
        Assert.Contains("свободный", ai.Requests[1].Input); Assert.Equal("てんきの はなしを しましょう。", reply.Kana); Assert.Null(t.Recommended); Assert.Equal(DialogueService.HelpVerdict, t.Verdict);
        CustomScenes.Set([]);
    }

    [Theory] [InlineData("とても いいです が、 もっと よければ いいです。", "とても いいですが、 もっと よければ いいです。")] [InlineData("わたし は イワン です か", "わたしは イワン ですか")] [InlineData("はなしを しましょう", "はなしを しましょう")]
    public void Spaces_before_particles_are_removed(string kana, string tidy) => Assert.Equal(tidy, DialogueService.Tidy(kana));

    [Theory] [InlineData("phrase", "")] [InlineData("word", "аптека")]
    public async Task Help_without_japanese_is_refused(string kind, string kana)
    {
        var d = db.Service(new FakeAi(false).Text(Help(kind, kana))); var s = await d.StartAsync("cafe", "fake"); var t = await d.AddLearnerTurnAsync(s, "как сказать два кофе", null);
        await Assert.ThrowsAsync<AiException>(() => d.AnswerAsync(s, t, default));
        Assert.Equal(TurnStatus.Pending, t.Status); Assert.Null(t.Verdict); Assert.Equal(2, s.Turns.Count);
    }

    [Fact]
    public async Task Reply_moves_scene_and_is_saved()
    {
        var (s, _, reply) = await Say(new FakeAi(false).Text(Ok), "ふたりです");
        Assert.Contains("せき", reply.Kana); Assert.Equal(3, s.Turns.Count);
        var saved = (await db.Store.GetAsync(s.Id))!;
        Assert.Equal("seat", saved.LineId); Assert.Equal(3, saved.Turns.Count); Assert.All(saved.Turns, t => Assert.Equal(TurnStatus.Done, t.Status));
    }

    [Fact]
    public async Task Counter_question_is_answered_and_not_an_error()
    {
        var (s, learner, reply) = await Say(new FakeAi(false).Text("""{"verdict":"off_topic","recommended":"x","explanationRu":"y"}"""), "トイレはどこですか");
        Assert.Equal("トイレは あちらです。 なんめいさまですか。", reply.Kana); Assert.Equal("welcome", s.LineId); Assert.Equal("correct", learner.Verdict); Assert.Null(learner.Explanation);
    }

    [Theory] [InlineData("ふたり です。", "correct")] [InlineData("わたしたちは ふたりです。", "correct")] [InlineData("ふたりでした", "minor_error")]
    public async Task Correction_without_real_change_is_not_an_error(string recommended, string verdict)
    {
        var (_, learner, _) = await Say(new FakeAi(false).Text($$"""{"verdict":"minor_error","recommended":"{{recommended}}","explanationRu":"?"}"""), "ふたりです");
        Assert.Equal(verdict, learner.Verdict);
    }

    [Fact]
    public async Task Turn_survives_failure_and_restart_then_retries()
    {
        var d = db.Service(new FakeAi(false, new AiException(AiError.Unavailable, "нет сети")));
        var s = await d.StartAsync("cafe", "fake"); var t = await d.AddLearnerTurnAsync(s, "ふたりです", "二人です");
        await Assert.ThrowsAsync<AiException>(() => d.AnswerAsync(s, t, default));

        var restored = (await db.Store.FindActiveAsync())!; var pending = restored.Turns.Single(x => x.Status == TurnStatus.Pending);
        Assert.Equal(("ふたりです", "二人です"), (pending.Kana, pending.RawAsr));
        await db.Service(new FakeAi(false).Text(Ok)).AnswerAsync(restored, pending, default);
        Assert.Equal(3, (await db.Store.GetAsync(s.Id))!.Turns.Count);
    }

    [Theory]
    [InlineData("не json")] [InlineData("null")] [InlineData("{}")] [InlineData("""{"verdict":"great","recommended":"","explanationRu":""}""")] [InlineData("""{"verdict":"correct","recommended":null,"explanationRu":""}""")]
    public async Task Bad_json_changes_nothing(string json)
    {
        var d = db.Service(new FakeAi(false).Text(json)); var s = await d.StartAsync("cafe", "fake"); var t = await d.AddLearnerTurnAsync(s, "はい", null);
        Assert.Equal(AiError.BadResponse, (await Assert.ThrowsAsync<AiException>(() => d.AnswerAsync(s, t, default))).Kind);
        var saved = (await db.Store.GetAsync(s.Id))!; Assert.Equal("welcome", saved.LineId); Assert.Equal(TurnStatus.Pending, saved.Turns[^1].Status); Assert.Null(saved.Turns[^1].Verdict);
    }

    [Fact]
    public async Task Fork_asks_ai_and_rejects_invented_line()
    {
        var ai = new FakeAi(false).Text(Ok, Next("bye"), Ok, Next("othertable")); var d = db.Service(ai); var s = await d.StartAsync("cafe", "fake");
        await d.AnswerAsync(s, await d.AddLearnerTurnAsync(s, "ひとりです。", null), default); Assert.Equal("seat", s.LineId); Assert.Empty(ai.Requests);
        var t = await d.AddLearnerTurnAsync(s, "いいえ", null);
        await Assert.ThrowsAsync<AiException>(() => d.AnswerAsync(s, t, default)); Assert.Equal("seat", s.LineId);
        await d.AnswerAsync(s, t, default); Assert.Equal("othertable", s.LineId);
    }

    [Fact]
    public async Task Partner_asks_again_only_once()
    {
        const string off = """{"verdict":"off_topic","recommended":"","explanationRu":"?"}""";
        var d = db.Service(new FakeAi(false).Text(off, off)); var s = await d.StartAsync("cafe", "fake");
        await d.AnswerAsync(s, await d.AddLearnerTurnAsync(s, "ほんです", null), default); Assert.Equal("welcome", s.LineId);
        await d.AnswerAsync(s, await d.AddLearnerTurnAsync(s, "ほんです", null), default); Assert.Equal("seat", s.LineId);
    }

    [Fact]
    public async Task Pending_turn_can_be_withdrawn()
    {
        var d = db.Service(new FakeAi(false)); var s = await d.StartAsync("cafe", "fake"); var t = await d.AddLearnerTurnAsync(s, "はい", null);
        await Assert.ThrowsAsync<InvalidOperationException>(() => d.AddLearnerTurnAsync(s, "いいえ", null));
        await d.WithdrawAsync(s, t); Assert.Single((await db.Store.GetAsync(s.Id))!.Turns);
    }

    [Fact]
    public async Task Answer_can_be_redone()
    {
        var d = db.Service(new FakeAi(false).Text(Ok.Replace("correct", "minor_error").Replace("\"recommended\":\"\"", "\"recommended\":\"ふたりです\""), Ok)); var s = await d.StartAsync("cafe", "fake");
        var bad = await d.AddLearnerTurnAsync(s, "ふたりを", null); await d.AnswerAsync(s, bad, default); await d.RedoAsync(s, bad);
        var saved = (await db.Store.FindActiveAsync())!; Assert.Equal("welcome", saved.LineId); Assert.Equal(2, saved.Turns.Count); Assert.True(saved.Turns[1].Retried); Assert.Equal("minor_error", saved.Turns[1].Verdict);
        await Assert.ThrowsAsync<InvalidOperationException>(() => d.RedoAsync(s, bad));
        var good = await d.AddLearnerTurnAsync(saved, "ふたりです", null); await d.AnswerAsync(saved, good, default); Assert.Equal("seat", saved.LineId); Assert.True(good.HintUsed); Assert.Equal(4, (await db.Store.GetAsync(s.Id))!.Turns.Count);
    }

    [Fact]
    public async Task Redo_reopens_finished_scene_and_hides_old_answer_from_cloud()
    {
        var ai = new FakeAi(true).Text(Free.Replace("false", "true"), Free); var d = db.Service(ai); var s = await d.StartAsync("cafe", "fake"); var t = await d.AddLearnerTurnAsync(s, "まちがい", null);
        await d.AnswerAsync(s, t, default); Assert.Equal(SessionStatus.Finished, s.Status); await d.RedoAsync(s, t); Assert.Equal(SessionStatus.Active, (await db.Store.GetAsync(s.Id))!.Status);
        await d.AnswerAsync(s, await d.AddLearnerTurnAsync(s, "はい", null), default); Assert.DoesNotContain("まちがい", ai.Requests[1].Input);
    }

    [Fact]
    public async Task Cloud_limit_blocks_request_before_it_is_sent()
    {
        var ai = new FakeAi(true).Text(Free, Free); var d = db.Service(ai); d.CloudDailyLimit = 1;
        var s = await d.StartAsync("cafe", "fake"); await d.AnswerAsync(s, await d.AddLearnerTurnAsync(s, "はい", null), default);
        var t = await d.AddLearnerTurnAsync(s, "はい", null);
        Assert.Equal(AiError.Limit, (await Assert.ThrowsAsync<AiException>(() => d.AnswerAsync(s, t, default))).Kind); Assert.Single(ai.Requests);
    }

    [Fact]
    public async Task Cloud_gets_only_last_turns()
    {
        var ai = new FakeAi(true).Text([.. Enumerable.Repeat(Free, 10)]); var d = db.Service(ai); var s = await d.StartAsync("cafe", "fake");
        for (int i = 0; i < 10; i++) await d.AnswerAsync(s, await d.AddLearnerTurnAsync(s, $"こたえ{i}", null), default);
        Assert.DoesNotContain("こたえ3\n", ai.Requests[^1].Input); Assert.Contains("こたえ5\n", ai.Requests[^1].Input); Assert.Contains("こたえ9", ai.Requests[^1].Input);
    }

    [Fact]
    public async Task New_session_closes_previous()
    {
        var d = db.Service(new FakeAi(false)); var a = await d.StartAsync("cafe", "fake"); var b = await d.StartAsync("station", "fake");
        Assert.Equal(SessionStatus.Abandoned, (await db.Store.GetAsync(a.Id))!.Status); Assert.Equal(b.Id, (await db.Store.FindActiveAsync())!.Id);
    }

    [Fact]
    public void Migration_on_existing_file_keeps_data_and_makes_backup()
    {
        new JapaneseCompanion.Infrastructure.Persistence.SettingStore(db.Factory).Save("k", "v");
        db.Factory.Initialize();
        Assert.Equal("v", new JapaneseCompanion.Infrastructure.Persistence.SettingStore(db.Factory).Load()["k"]);
        var copy = Assert.Single(Directory.GetFiles(Path.Combine(db.Dir, "backups")));
        Assert.Equal("v", new JapaneseCompanion.Infrastructure.Persistence.SettingStore(new(copy)).Load()["k"]);
        using var ctx = db.Factory.CreateDbContext(); Assert.False(ctx.Database.HasPendingModelChanges());
    }
}
