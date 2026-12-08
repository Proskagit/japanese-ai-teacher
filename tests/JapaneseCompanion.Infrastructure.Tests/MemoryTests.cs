using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Core.Learning;
using JapaneseCompanion.Infrastructure.Japanese;
using JapaneseCompanion.Infrastructure.Persistence;

public class MemoryTests : IDisposable
{
    readonly Db db = new(); readonly MemoryStore store; readonly LearningMemory memory;
    public MemoryTests() { store = new(db.Factory); memory = new(store, new KanaReader(), TimeProvider.System); }
    public void Dispose() => db.Dispose();
    static readonly Skill He = Skills.Find("particle.he.direction");
    static List<Attempt> Tries(string pattern, int days = 3, int scenes = 2) => [.. pattern.Select((c, i) => new Attempt(He.Code, c != 'x', c == 'h', new DateOnly(2026, 1, 1 + i % days), "s" + i % scenes, "きょうとをいきます", "きょうとへいきます"))];

    [Theory]
    [InlineData("きょうとへ いきます", "particle.he.direction verb.present")]
    [InlineData("京都に行きました。", "particle.he.direction verb.past")]
    [InlineData("きょうとを いきます", "verb.present")]
    [InlineData("でんしゃで いきます", "particle.de.transport verb.present")]
    [InlineData("うちで パンを たべません", "particle.de.place particle.wo.object verb.negative")]
    [InlineData("コーヒーを ください", "request.kudasai")]
    [InlineData("しちじに おきます", "time.ni verb.present")]
    [InlineData("にちようびに ともだちと きょうとへ いきます", "particle.he.direction particle.to.with time.ni verb.present")]
    [InlineData("いっしょに たべませんか", "invite question.ka")]
    [InlineData("わたしは アンナです。ロシアから きました。", "copula.desu from.to particle.wa verb.past")]
    [InlineData("すみません、トイレは どこですか？", "copula.desu particle.wa pointing question.ka")]
    [InlineData("はい、おねがいします", "")]
    public void Skills_are_found(string text, string expected) => Assert.Equal(expected, string.Join(' ', Skills.In(new KanaReader().Read(text)).Order()));

    [Theory]
    [InlineData("", SkillStatus.Unseen)] [InlineData("o", SkillStatus.Learning)] [InlineData("oooo", SkillStatus.Learning)] [InlineData("ooooo", SkillStatus.Mastered)] [InlineData("hhhhhhhh", SkillStatus.Learning)]
    [InlineData("x", SkillStatus.Learning)] [InlineData("xox", SkillStatus.Weak)] [InlineData("xxhhh", SkillStatus.Weak)] [InlineData("xxooo", SkillStatus.Learning)] [InlineData("oooooooox", SkillStatus.Mastered)] [InlineData("ooooooooxx", SkillStatus.Weak)]
    public void Status_follows_rules(string pattern, SkillStatus expected) => Assert.Equal(expected, LearningMemory.Judge(He, Tries(pattern)).Status);

    [Fact]
    public void One_day_or_one_scene_is_not_mastery()
    {
        Assert.Equal(SkillStatus.Learning, LearningMemory.Judge(He, Tries("oooooooo", days: 2)).Status); Assert.Equal(SkillStatus.Learning, LearningMemory.Judge(He, Tries("oooooooo", scenes: 1)).Status);
    }

    async Task<Turn> Say(string text, string verdict, string better = "")
    {
        var d = db.Service(new FakeAi(false).Text($$"""{"verdict":"{{verdict}}","recommended":"{{better}}","explanationRu":""}""")); var s = await d.StartAsync("cafe", "fake"); var t = await d.AddLearnerTurnAsync(s, text, null);
        await d.AnswerAsync(s, t, default); return t;
    }
    async Task<SkillState> State(string code) => (await new LearningMemory(new MemoryStore(db.Factory), new KanaReader(), TimeProvider.System).LoadAsync()).Skills.Single(s => s.Skill.Code == code);

    [Fact]
    public async Task Progress_survives_restart_and_dispute_removes_error()
    {
        var first = await Say("きょうとをいきます", "minor_error", "きょうとへいきます"); await Say("おおさかをいきます", "minor_error", "おおさかへいきます");
        var s = await State(He.Code); Assert.Equal((SkillStatus.Weak, 2, "おおさかをいきます"), (s.Status, s.Errors, s.LastError!.Said)); Assert.Equal(0, (await State("verb.present")).Errors);
        await store.SetDisputedAsync(first, true); Assert.Equal((SkillStatus.Learning, 1), ((await State(He.Code)).Status, (await State(He.Code)).Errors));
        await store.SetDisputedAsync(first, false); Assert.Equal(2, (await State(He.Code)).Errors);
    }

    [Theory] [InlineData("uncertain")] [InlineData("off_topic")] [InlineData("understandable_unnatural")]
    public async Task Doubtful_verdict_does_not_change_progress(string verdict) { await Say("きょうとをいきます", verdict, "きょうとへいきます"); Assert.Equal(SkillStatus.Unseen, (await State(He.Code)).Status); }

    [Fact]
    public async Task Words_are_not_duplicated()
    {
        var now = DateTime.UtcNow; await store.SaveWordAsync("こーひー", "кофе?", true, now); await store.SaveWordAsync("コーヒー", "кофе", false, now); await store.SaveWordAsync("コーヒー", "напиток", true, now);
        var w = Assert.Single(await store.WordsAsync()); Assert.Equal(("кофе", false, 3), (w.Ru, w.FromAi, w.Lookups));
        await Say("コーヒーを ください", "correct"); Assert.Equal(1, Assert.Single((await memory.LoadAsync()).Words).Uses);
    }

    [Fact]
    public async Task Cloud_gets_weaknesses_and_call_log_names_blocks()
    {
        await Say("きょうとをいきます", "minor_error", "きょうとへいきます"); await Say("おおさかをいきます", "minor_error", "おおさかへいきます"); await store.SaveWordAsync("ねこ", "кошка", true, DateTime.UtcNow);
        var ai = new FakeAi(true).Text("""{"verdict":"correct","recommended":"","explanationRu":"","replyJa":"はい。","replyKana":"はい。","replyRu":"Да.","hintKana":"","hintRu":"","finished":false}""");
        var d = new DialogueService(db.Store, [ai], new KanaReader(), TimeProvider.System, memory); var s = await d.StartAsync("cafe", "fake"); await d.AnswerAsync(s, await d.AddLearnerTurnAsync(s, "はい", null), default);
        Assert.Contains("おおさかへいきます", ai.Requests[0].Input); Assert.Contains("ねこ - кошка", ai.Requests[0].Input);
        using var ctx = db.Factory.CreateDbContext(); Assert.Equal("turns:1 weaknesses:1 words:1", ctx.AiCalls.Single(c => c.IsCloud).Blocks);
    }

    [Fact]
    public void Request_never_exceeds_limit()
    {
        var big = new string('あ', 200); var turns = Enumerable.Range(0, 50).Select(i => new Turn { Role = TurnRole.Learner, Kana = big, Ja = big });
        var skills = Skills.All.Select(k => new SkillState(k, SkillStatus.Weak, 0, 2, new(k.Code, false, false, default, "cafe", big, big))).ToList();
        var words = Enumerable.Range(0, 50).Select(i => new WordState(new() { Key = $"{i}", Word = big, Ru = big }, 0)).ToList();
        var r = Prompts.Free(Scenes.Cafe, turns, big, new(skills, words, 1, 1));
        Assert.InRange(ContextBuilder.Estimate(r.Instructions + r.Schema + r.Input), 1, ContextBuilder.MaxTokens); Assert.Contains(big, r.Input);
    }
}
