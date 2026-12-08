using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Core.Japanese;

public class SceneTests
{
    public static TheoryData<string> Ids => [.. Scenes.All.Select(s => s.Id)];

    [Theory, MemberData(nameof(Ids))]
    public void Scene_is_connected_and_complete(string id)
    {
        var s = Scenes.Find(id);
        var ids = s.Lines.Select(l => l.Id).Concat(s.Asides.Select(a => a.Id)).Append(Scenes.Repeat.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        var seen = new HashSet<string>(); var queue = new Queue<string>([s.First.Id]);
        while (queue.TryDequeue(out var at)) if (seen.Add(at)) foreach (var n in s.Find(at).Next) queue.Enqueue(n);
        Assert.Equal(s.Lines.Length, seen.Count);
        Assert.All(s.Lines, l => Assert.Equal(l.Next.Length > 0, l.Hint is not null));
        Assert.All(s.Lines.Skip(1), l => Assert.NotEmpty(l.When));
    }

    [Theory, MemberData(nameof(Ids))]
    public void Screen_text_is_kana_only(string id)
    {
        var s = Scenes.Find(id);
        var texts = s.Lines.SelectMany(l => new[] { l.Full.Kana, l.Hint?.Kana ?? "" }).Concat(s.Asides.Select(a => a.Answer.Kana));
        Assert.All(texts, t => Assert.All(t, c => Assert.True(KanaText.IsKana(c) || "。、？ ".Contains(c), $"{c} в {t}")));
    }

    [Fact]
    public void Main_path_of_every_scene_has_enough_learner_turns() => Assert.All(Scenes.All, s =>
    {
        int n = 0; var line = s.First; while (line.Next.Length > 0) { line = s.Find(line.Next[0]); n++; }
        Assert.True(n >= 8, $"{s.Id}: {n}");
    });
}
