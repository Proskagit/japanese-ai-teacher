using JapaneseCompanion.Core.Speech;
using JapaneseCompanion.Infrastructure.Japanese;

public class SpeechTests
{
    class Heard(string text) : ISpeechToText { public Task<string> TranscribeAsync(AudioClip a, SpeechLanguage language, CancellationToken ct) => Task.FromResult(text); }
    static AudioClip Loud => new([.. Enumerable.Range(0, 32000).SelectMany(i => BitConverter.GetBytes((short)(i % 2 == 0 ? 8000 : -8000)))], 16000);

    [Theory]
    [InlineData("すみませんアプテカはどこですか", "すみません。アプテカはどこですか？")]
    [InlineData("すみません аптека はどこですか", "すみません。 аптека はどこですか？")]
    [InlineData("私は зубную щётку が欲しいです", "わたしは зубную щётку がほしいです。")]
    [InlineData("где здесь вокзал", "где здесь вокзал")]
    public async Task Russian_words_stay_apart_from_kana(string raw, string kana) =>
        Assert.Equal(kana, (await new VoiceInput(new Heard(raw), new KanaReader()).RecognizeAsync(Loud, default)).Kana);

    [Theory] [InlineData("エレベーター", true)] [InlineData("チェックアウト", true)] [InlineData("アジアハ", false)] [InlineData("クリウチアトル", false)]
    public void Katakana_words_are_known_from_dictionary(string word, bool known) => Assert.Equal(known, new KanaReader().IsWord(word));
}
