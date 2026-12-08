namespace JapaneseCompanion.Infrastructure.Speech;

/// <summary>Имена голосов VOICEVOX латиницей и стили по-русски. Незнакомое имя остаётся как есть.</summary>
static class VoiceNames
{
    static readonly Dictionary<string, string> Names = Load("""
        四国めたん=Shikoku Metan|ずんだもん=Zundamon|春日部つむぎ=Kasukabe Tsumugi|雨晴はう=Amehare Hau|波音リツ=Namine Ritsu|玄野武宏=Kurono Takehiro|白上虎太郎=Shirakami Kotaro|青山龍星=Aoyama Ryusei
        冥鳴ひまり=Meimei Himari|九州そら=Kyushu Sora|もち子さん=Mochiko-san|剣崎雌雄=Kenzaki Mesuo|後鬼=Goki|ちび式じい=Chibishiki Jii|櫻歌ミコ=Ouka Miko|小夜/SAYO=Sayo|ナースロボ＿タイプＴ=Nurse Robo Type T
        †聖騎士 紅桜†=Holy Knight Benizakura|雀松朱司=Wakamatsu Akashi|麒ヶ島宗麟=Kigashima Sourin|春歌ナナ=Haruka Nana|猫使アル=Nekotsuka Aru|猫使ビィ=Nekotsuka Bii|中国うさぎ=Chugoku Usagi|栗田まろん=Kurita Maron
        あいえるたん=Aieru-tan|満別花丸=Manbetsu Hanamaru|琴詠ニア=Kotoyomi Nia|ぞん子=Zonko|中部つるぎ=Chubu Tsurugi|離途=Rito|黒沢冴白=Kurosawa Kohaku|ユーレイちゃん=Yurei-chan|東北ずん子=Tohoku Zunko
        東北きりたん=Tohoku Kiritan|東北イタコ=Tohoku Itako|あんこもん=Ankomon|夜語トバリ=Yogatari Tobari|暁記ミタマ=Akatsuki Mitama|里石ユカ=Satoishi Yuka|ブイブイ・コバコ=Buibui Kobako
        """);
    static readonly Dictionary<string, string> Styles = Load("""
        ノーマル=обычный|ふつう=обычный|あまあま=ласковый|甘々=ласковый|ツンツン=колючий|ツンギレ=сердито-колючий|セクシー=чувственный|セクシー／あん子=чувственный, Anko|ささやき=шёпот|囁き=шёпот|ヒソヒソ=тихий шёпот|内緒話=по секрету
        ヘロヘロ=измученный|へろへろ=измученный|なみだめ=сквозь слёзы|泣き=плач|びえーん=рыдает|喜び=радость|うきうき=в предвкушении|わーい=ура!|たのしい=весёлый|楽々=беззаботный|明るい=светлый|元気=бодрый|怒り=гнев|おこ=сердитый|不機嫌=не в духе
        悲しみ=грусть|哀しみ=печаль|かなしみ=грусть|かなしい=грустный|こわがり=пугливый|びくびく=дрожит от страха|おどおど=робкий|恐怖=ужас|おどろき=удивление|呆れ=разочарование|けだるげ=вялый|低血圧=сонный|のんびり=неторопливый|おちつき=спокойный|しっとり=мягкий
        人見知り=застенчивый|ぶりっ子=кокетливый|よわよわ=слабый|つよつよ=сильный|熱血=пылкий|シリアス=серьёзный|絶望と敗北=отчаяние|覚醒=пробуждение|クイーン=королева|ボーイ=мальчишеский|ロリ=детский|つぼみ=бутон|アナウンス=диктор|読み聞かせ=чтение вслух|実況風=комментатор
        ツクモちゃん=Tsukumo-chan|第二形態=вторая форма|人間ver.=человек|人間（怒り）ver.=человек, гнев|ぬいぐるみver.=плюшевая игрушка|鬼ver.=демон
        """);

    static Dictionary<string, string> Load(string list) => list.Split(['|', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => x.Split('=')).ToDictionary(x => x[0], x => x[1]);
    public static string Title(string name, string style) => $"{Names.GetValueOrDefault(name, name)} — {Styles.GetValueOrDefault(style, style)}";
}
