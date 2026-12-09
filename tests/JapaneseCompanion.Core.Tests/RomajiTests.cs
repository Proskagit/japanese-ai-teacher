using JapaneseCompanion.Core.Japanese;

public class RomajiTests
{
    // Пары «ввод=результат» после подтверждения.
    const string Cases = """
        a=あ i=い u=う e=え o=お ka=か ki=き ku=く ke=け ko=こ sa=さ shi=し si=し su=す se=せ so=そ ta=た chi=ち ti=ち tsu=つ tu=つ te=て to=と
        na=な ni=に nu=ぬ ne=ね no=の ha=は hi=ひ fu=ふ hu=ふ he=へ ho=ほ ma=ま mi=み mu=む me=め mo=も ya=や yu=ゆ yo=よ ra=ら ri=り ru=る re=れ ro=ろ la=ら lo=ろ wa=わ wo=を n=ん
        ga=が gi=ぎ gu=ぐ ge=げ go=ご za=ざ ji=じ zi=じ zu=ず ze=ぜ zo=ぞ da=だ di=ぢ du=づ dzu=づ dzi=ぢ de=で do=ど ba=ば bi=び bu=ぶ be=べ bo=ぼ pa=ぱ pi=ぴ pu=ぷ pe=ぺ po=ぽ
        kya=きゃ kyu=きゅ kyo=きょ sha=しゃ shu=しゅ sho=しょ sya=しゃ cha=ちゃ chu=ちゅ cho=ちょ tya=ちゃ cya=ちゃ nya=にゃ nyu=にゅ nyo=にょ hya=ひゃ hyo=ひょ mya=みゃ myo=みょ rya=りゃ ryu=りゅ ryo=りょ
        gya=ぎゃ gyu=ぎゅ gyo=ぎょ ja=じゃ ju=じゅ jo=じょ jya=じゃ zya=じゃ bya=びゃ byo=びょ pya=ぴゃ pyu=ぴゅ pyo=ぴょ fa=ふぁ fi=ふぃ fe=ふぇ fo=ふぉ va=ゔぁ vu=ゔ she=しぇ che=ちぇ je=じぇ thi=てぃ dhi=でぃ wi=うぃ we=うぇ tsa=つぁ xtsu=っ xtu=っ xa=ぁ xya=ゃ
        kitte=きって matcha=まっちゃ macchi=まっち zasshi=ざっし gakkou=がっこう kippu=きっぷ issho=いっしょ chotto=ちょっと beddo=べっど
        hon=ほん honn=ほん onna=おんな minna=みんな konnichiwa=こんにちは konbanwa=こんばんは shinbun=しんぶん shimbun=しんぶん sammai=さんまい kin'youbi=きんようび shin'you=しんよう hon'ya=ほんや honya=ほにゃ ten'in=てんいん annai=あんない sannin=さんにん enpitsu=えんぴつ
        benkyou=べんきょう kyouto=きょうと toukyou=とうきょう kuukou=くうこう ryokou=りょこう byouin=びょういん shashin=しゃしん jitensha=じてんしゃ densha=でんしゃ gyuunyuu=ぎゅうにゅう hyaku=ひゃく happyaku=はっぴゃく
        KO-HI-=コーヒー PAN=パン Roshia=ロしあ TEREBI=テレビ SHATSU=シャツ KITTE=キッテ HONN=ホン ra-men=らーめん hai.=はい。 e?=え？ ee,iidesune=ええ、いいですね desuka?=ですか？
        """;

    public static TheoryData<string, string> Data()
    {
        var d = new TheoryData<string, string>();
        foreach (var pair in Cases.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) { var p = pair.Split('='); d.Add(p[0], p[1]); }
        return d;
    }

    [Fact] public void Table_has_at_least_150_cases() => Assert.True(Data().Count >= 150, Data().Count.ToString());

    [Theory, MemberData(nameof(Data))]
    public void Whole_text(string romaji, string kana) => Assert.Equal(kana, RomajiConverter.Convert(romaji, KanaMode.Hiragana, true));

    [Theory, MemberData(nameof(Data))]
    public void Typed_letter_by_letter(string romaji, string kana) => Assert.Equal(kana, RomajiConverter.Convert(Type(romaji), KanaMode.Hiragana, true));

    static string Type(string keys, KanaMode mode = KanaMode.Hiragana) => keys.Aggregate("", (text, key) => RomajiConverter.Convert(text + key, mode));

    [Theory]
    [InlineData("watashi wa nihongo o benkyou shimasu", "わたしはにほんごをべんきょうします")]
    [InlineData("doko e ikimasu ka?", "どこへいきますか？")]
    [InlineData("kyou wa", "きょうは")]
    [InlineData("konbanwa gen desu. чем вы занимались сегодня", "こんばんはげんです。 чем вы занимались сегодня")]
    [InlineData("sumimasen аптека wa doko desu ka", "すみません аптека はどこですか")]
    [InlineData("kore wa hon dewa arimasen", "これはほんではありません")]
    [InlineData("gakusei dewaarimasen", "がくせいではありません")]
    [InlineData("ocha o kudasai", "おちゃをください")]
    [InlineData("ee, ii desu ne", "ええ、いいですね")]
    [InlineData("honn o yomimasu", "ほんをよみます")]
    [InlineData("KO-HI- o kudasai", "コーヒーをください")]
    public void Phrases_typed_with_particles(string romaji, string kana) => Assert.Equal(kana, RomajiConverter.Convert(Type(romaji), KanaMode.Hiragana, true));

    [Fact] public void Katakana_mode() => Assert.Equal("ホテル", RomajiConverter.Convert(Type("hoteru", KanaMode.Katakana), KanaMode.Katakana, true));
    [Fact] public void Off_mode_keeps_letters() => Assert.Equal("hoteru", RomajiConverter.Convert("hoteru", KanaMode.Off, true));
    [Fact] public void Unfinished_syllable_waits() { Assert.Equal("ほn", Type("hon")); Assert.Equal("きょうとs", Type("kyoutos")); }
    [Fact] public void Backspace_then_retype() => Assert.Equal("ほて", RomajiConverter.Convert(RomajiConverter.Convert("ほn"[..^1], KanaMode.Hiragana) + "te", KanaMode.Hiragana, true));
    [Fact] public void Existing_kana_is_untouched() => Assert.Equal("みずがほしい", RomajiConverter.Convert("みずgaほしい", KanaMode.Hiragana, true));
    [Fact] public void N_typed_before_existing_kana_waits() { Assert.Equal("にほnご", RomajiConverter.Convert("にほnご", KanaMode.Hiragana)); Assert.Equal("にほんご", RomajiConverter.Convert("にほnご", KanaMode.Hiragana, true)); }

    [Theory]
    [InlineData("か", "が")] [InlineData("が", "か")] [InlineData("は", "ば")] [InlineData("ぱ", "ば")] [InlineData("ハ", "バ")] [InlineData("ウ", "ヴ")] [InlineData("あ", "あ")] [InlineData("", "")] [InlineData("はし", "はじ")]
    public void Dakuten(string from, string to) => Assert.Equal(to, KanaText.ToggleDakuten(from));
    [Theory] [InlineData("は", "ぱ")] [InlineData("ば", "ぱ")] [InlineData("ぱ", "は")] [InlineData("か", "か")]
    public void Handakuten(string from, string to) => Assert.Equal(to, KanaText.ToggleHandakuten(from));
    [Theory] [InlineData("きよ", "きょ")] [InlineData("つ", "っ")] [InlineData("ッ", "ツ")] [InlineData("か", "か")]
    public void Small(string from, string to) => Assert.Equal(to, KanaText.ToggleSmall(from));

    [Theory]
    [InlineData("わたしは ロシアから きました。", "watashi wa roshiakara kimashita.")]
    [InlineData("こちらへ どうぞ。", "kochira e douzo.")]
    [InlineData("コーヒーを ください", "koohiio kudasai")]
    [InlineData("ちょっと まって", "chotto matte")]
    [InlineData("マッチ", "matchi")]
    [InlineData("きんようび", "kin'youbi")]
    public void Romanize(string kana, string romaji) => Assert.Equal(romaji, KanaRomanizer.Convert(kana));
}
