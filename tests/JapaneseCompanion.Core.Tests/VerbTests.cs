using JapaneseCompanion.Core.Japanese;

public class VerbTests
{
    [Theory]
    [InlineData("かき", "かいて", "かいた", "かかない", "かく")]
    [InlineData("いそぎ", "いそいで", "いそいだ", "いそがない", "いそぐ")]
    [InlineData("のみ", "のんで", "のんだ", "のまない", "のむ")]
    [InlineData("かい", "かって", "かった", "かわない", "かう")]
    [InlineData("まち", "まって", "まった", "またない", "まつ")]
    [InlineData("かえり", "かえって", "かえった", "かえらない", "かえる")]
    [InlineData("はなし", "はなして", "はなした", "はなさない", "はなす")]
    [InlineData("いき", "いって", "いった", "いかない", "いく")]
    [InlineData("たべ", "たべて", "たべた", "たべない", "たべる")]
    [InlineData("み", "みて", "みた", "みない", "みる")]
    [InlineData("おき", "おきて", "おきた", "おきない", "おきる")]
    [InlineData("し", "して", "した", "しない", "する")]
    [InlineData("べんきょうし", "べんきょうして", "べんきょうした", "べんきょうしない", "べんきょうする")]
    [InlineData("き", "きて", "きた", "こない", "くる")]
    public void Forms_are_built_from_masu_stem(string stem, string te, string ta, string nai, string dictionary)
    {
        Assert.Equal(te, Verbs.Te(stem)); Assert.Equal(ta, Verbs.Ta(stem)); Assert.Equal(nai, Verbs.Nai(stem) + "ない"); Assert.Equal(dictionary, Verbs.Dictionary(stem));
    }

    [Theory]
    [InlineData("のんで", "のみます", "пить — форма て")]
    [InlineData("たべたい", "たべます", "есть, кушать — хочу…")]
    [InlineData("いかなければ", "いきます", "идти, ехать (туда) — «если не…»; なければ なりません — «нужно»")]
    [InlineData("すわっても", "すわります", "садиться — «даже если…»")]
    [InlineData("たかくて", "たかい", "дорогой; высокий — форма て: «…и…»")]
    public void Plain_forms_are_known(string form, string lemma, string ru)
    {
        var w = Assert.Single(Glossary.Split(form)); Assert.Equal(lemma, w.Lemma); Assert.Equal(ru, w.Ru);
    }

    [Theory]
    [InlineData("すみません", "извините; простите")]
    [InlineData("した", "низ; под")]
    public void Listed_words_win_over_verb_forms(string word, string ru) => Assert.StartsWith(ru.Split(';')[0], Assert.Single(Glossary.Split(word)).Ru);
}
