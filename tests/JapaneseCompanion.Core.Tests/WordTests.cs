using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Core.Japanese;

public class WordTests
{
    [Theory]
    [InlineData("レストランへ ごはんを たべます。", "レストランで ごはんを たべます。", "へ", "で")]
    [InlineData("パンがたべます", "パンを たべます。", "が", "を")]
    [InlineData("たべます", "パンを たべます。", "", "パン,を")]
    [InlineData("きのうぎんこうへいきます", "きのう ぎんこうへ いきました。", "いきます", "いきました")]
    [InlineData("きれいへやです", "きれいな へやです。", "", "な")]
    public void Difference_is_found(string wrong, string right, string red, string green)
    {
        var (a, b) = PhraseDiff.Compare(wrong, right); Assert.Equal((red, green), (string.Join(',', a.Where(p => p.Changed).Select(p => p.Text)), string.Join(',', b.Where(p => p.Changed).Select(p => p.Text))));
        Assert.Equal((wrong, right), (string.Concat(a.Select(p => p.Text)), string.Concat(b.Select(p => p.Text))));
    }

    [Fact]
    public void Adjective_forms_are_known()
    {
        Assert.Equal("дорогой; высокий — прошедшее время", Glossary.Find("たかかったです", 0)!.Ru); Assert.Equal(("よくなかった", "いい"), (Glossary.Find("あまりよくなかったです", 4)!.Text, Glossary.Find("あまりよくなかったです", 4)!.Lemma));
    }

    /// <summary>Без пробелов фразы курса делятся на те же слова: от этого зависят цвета, romaji и перевод. «に ほん» и «にほん» без смысла не различить.</summary>
    [Fact]
    public void Course_phrases_are_split_without_spaces()
    {
        var all = JapaneseCompanion.Core.Learning.Course.Points.SelectMany(p => p.Items.Append(p.Sample).SelectMany(i => i.Answers).Append(p.Example.Kana)).Distinct().ToList();
        static string Words(string t) => string.Join(' ', Glossary.Split(t).Select(w => w.Ru is null ? $"[{w.Text}]" : w.Text));
        Assert.Equal("", string.Join(" ; ", all.Where(t => !t.Contains("に ほん")).Where(t => Words(t) != Words(t.Replace(" ", "")) || Words(t).Contains('[')).Select(t => $"{Words(t)} != {Words(t.Replace(" ", ""))}")));
    }

    [Theory]
    [InlineData("わたしはえきへいきます。", "watashi wa eki e ikimasu.")]
    [InlineData("ははに はなを あげます。", "haha ni hana o agemasu.")]
    [InlineData("はは", "haha")]
    [InlineData("もう ひるごはんを たべましたか。（はい）", "mou hirugohan o tabemashita ka. （ hai）")]
    [InlineData("バス・えき", "basu ・ eki")]
    public void Romaji_of_phrase(string kana, string romaji) => Assert.Equal(romaji, PhraseDiff.Romaji(kana));

    [Fact]
    public void Romaji_is_added_inside_text() =>
        Assert.Equal("は (wa) и も (mo): わたしも (watashi mo), а не 山へ\nほんを よみます (hon o yomimasu) — читаю".Replace(", а не 山へ", ""), PhraseDiff.WithRomaji("は и も: わたしも\nほんを よみます — читаю"));

    static string Cut(string text) => string.Join("|", Glossary.Split(text).Select(w => w.Ru is null ? $"[{w.Text}]" : w.Text));

    [Theory]
    [InlineData("わたしのかばんはここです", "わたし|の|かばん|は|ここ|です")]
    [InlineData("コーヒーをふたつください。", "コーヒー|を|ふたつ|ください")]
    [InlineData("とうきょうへはいきませんでした", "とうきょう|へ|は|いきませんでした")]
    [InlineData("せっけんをください", "[せっけん]|を|ください")]
    [InlineData("ふくろは どこですか", "[ふくろ]|は|どこ|です|か")]
    [InlineData("にほんご も", "にほんご|も")]
    [InlineData("はるこさんとえいがをみました", "はるこ|さん|と|えいが|を|みました")]
    [InlineData("わたしはブラッドですはじめましょう", "わたし|は|[ブラッド]|です|[はじめましょう]")]
    public void Text_is_split_into_words(string text, string expected) => Assert.Equal(expected, Cut(text));

    [Fact]
    public void Punctuation_is_not_a_word()
    {
        const string text = "はい。 いいです";
        Assert.Null(Glossary.Find(text, 2)); Assert.Null(Glossary.Find(text, 99)); Assert.Equal("いい", Glossary.Find(text, 5)!.Text);
    }

    [Fact]
    public void Every_scene_word_is_known()
    {
        var phrases = Scenes.All.SelectMany(s => s.Lines).SelectMany(l => new[] { l.Full.Kana, l.Hint?.Kana }).Concat(Scenes.All.SelectMany(s => s.Asides).Append(Scenes.Repeat).Select(a => a.Answer.Kana)).OfType<string>();
        Assert.Equal("", string.Join("\n", phrases.Select(Cut).Where(c => c.Contains('[')).Distinct()));
    }

    [Theory]
    [InlineData("すみません水をください", "すみません。水をください。")]
    [InlineData("はいいいです", "はい、いいです。")]
    [InlineData("いいえ行きません", "いいえ、行きません。")]
    [InlineData("トイレはどこですか", "トイレはどこですか？")]
    [InlineData("そうですかありがとうございます", "そうですか。ありがとうございます。")]
    [InlineData("行きませんでした", "行きませんでした。")]
    [InlineData("一緒に食べませんか", "一緒に食べませんか？")]
    [InlineData("高いですが買います", "高いですが買います。")]
    [InlineData("忙しいですから行きません", "忙しいですから行きません。")]
    [InlineData("いいですね", "いいですね。")]
    [InlineData("水を", "水を")]
    [InlineData("はいります", "はいります。")]
    [InlineData("いいです。", "いいです。")]
    public void Punctuation_is_added(string heard, string expected) => Assert.Equal(expected, Punctuation.Add(heard));
}
