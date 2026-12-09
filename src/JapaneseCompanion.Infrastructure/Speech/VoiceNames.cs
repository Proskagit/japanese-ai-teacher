namespace JapaneseCompanion.Infrastructure.Speech;

/// <summary>Имена голосов VOICEVOX латиницей. Незнакомое имя остаётся как есть.</summary>
static class VoiceNames
{
    static readonly Dictionary<string, string> Names = Load("""
        四国めたん=Shikoku Metan|ずんだもん=Zundamon|春日部つむぎ=Kasukabe Tsumugi|雨晴はう=Amehare Hau|波音リツ=Namine Ritsu|玄野武宏=Kurono Takehiro|白上虎太郎=Shirakami Kotaro|青山龍星=Aoyama Ryusei
        冥鳴ひまり=Meimei Himari|九州そら=Kyushu Sora|もち子さん=Mochiko-san|剣崎雌雄=Kenzaki Mesuo|後鬼=Goki|ちび式じい=Chibishiki Jii|櫻歌ミコ=Ouka Miko|小夜/SAYO=Sayo|ナースロボ＿タイプＴ=Nurse Robo Type T
        †聖騎士 紅桜†=Holy Knight Benizakura|雀松朱司=Wakamatsu Akashi|麒ヶ島宗麟=Kigashima Sourin|春歌ナナ=Haruka Nana|猫使アル=Nekotsuka Aru|猫使ビィ=Nekotsuka Bii|中国うさぎ=Chugoku Usagi|栗田まろん=Kurita Maron
        あいえるたん=Aieru-tan|満別花丸=Manbetsu Hanamaru|琴詠ニア=Kotoyomi Nia|ぞん子=Zonko|中部つるぎ=Chubu Tsurugi|離途=Rito|黒沢冴白=Kurosawa Kohaku|ユーレイちゃん=Yurei-chan|東北ずん子=Tohoku Zunko
        東北きりたん=Tohoku Kiritan|東北イタコ=Tohoku Itako|あんこもん=Ankomon|夜語トバリ=Yogatari Tobari|暁記ミタマ=Akatsuki Mitama|里石ユカ=Satoishi Yuka|ブイブイ・コバコ=Buibui Kobako
        """);
    static Dictionary<string, string> Load(string list) => list.Split(['|', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => x.Split('=')).ToDictionary(x => x[0], x => x[1]);
    public static string Title(string name) => Names.GetValueOrDefault(name, name);
}
