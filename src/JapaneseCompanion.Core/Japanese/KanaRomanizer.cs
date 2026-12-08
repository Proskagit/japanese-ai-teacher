using System.Text;

namespace JapaneseCompanion.Core.Japanese;

/// <summary>Кана → romaji для подсказки под репликой. Частицы は и へ узнаются по концу слова, поэтому нужен текст с пробелами.</summary>
public static class KanaRomanizer
{
    static readonly Dictionary<string, string> Table = Build();

    static Dictionary<string, string> Build()
    {
        var t = new Dictionary<string, string>();
        void Row(string kana, string romaji) { var r = romaji.Split(' '); for (int i = 0; i < r.Length; i++) t[kana[i].ToString()] = r[i]; }
        Row("あいうえお", "a i u e o"); Row("かきくけこ", "ka ki ku ke ko"); Row("さしすせそ", "sa shi su se so"); Row("たちつてと", "ta chi tsu te to");
        Row("なにぬねの", "na ni nu ne no"); Row("はひふへほ", "ha hi fu he ho"); Row("まみむめも", "ma mi mu me mo"); Row("やゆよわをん", "ya yu yo wa o n");
        Row("らりるれろ", "ra ri ru re ro"); Row("がぎぐげご", "ga gi gu ge go"); Row("ざじずぜぞ", "za ji zu ze zo"); Row("だぢづでど", "da ji zu de do");
        Row("ばびぶべぼ", "ba bi bu be bo"); Row("ぱぴぷぺぽ", "pa pi pu pe po"); Row("ぁぃぅぇぉゃゅょゔ", "a i u e o ya yu yo vu");
        foreach (var (k, r) in new[] { ('き', "ky"), ('し', "sh"), ('ち', "ch"), ('に', "ny"), ('ひ', "hy"), ('み', "my"), ('り', "ry"), ('ぎ', "gy"), ('じ', "j"), ('び', "by"), ('ぴ', "py") })
        { t[k + "ゃ"] = r + "a"; t[k + "ゅ"] = r + "u"; t[k + "ょ"] = r + "o"; }
        t["てぃ"] = "ti"; t["でぃ"] = "di"; t["しぇ"] = "she"; t["ちぇ"] = "che"; t["じぇ"] = "je";
        t["ふぁ"] = "fa"; t["ふぃ"] = "fi"; t["ふぇ"] = "fe"; t["ふぉ"] = "fo"; t["うぃ"] = "wi"; t["うぇ"] = "we";
        return t;
    }

    public static string Convert(string kana) =>
        string.Join(' ', kana.Split([' ', '　'], StringSplitOptions.RemoveEmptyEntries).Select(Word));

    static string Word(string word)
    {
        word = KanaText.ToHiragana(word);
        var body = word.TrimEnd('。', '、', '？', '！', '?', '!');
        if (body is "は" or "へ") return (body == "は" ? "wa" : "e") + Convert(word[1..]);
        // はは — «мама», а не は с частицей.
        var particle = body.Length > 1 && body != "はは" && body[^1] is 'は' or 'へ' ? body[^1] : '\0';
        if (particle != '\0') body = body[..^1];
        var sb = new StringBuilder();
        bool twice = false;
        for (int i = 0; i < body.Length;)
        {
            if (body[i] == 'っ') { twice = true; i++; continue; }
            if (body[i] == 'ー') { if (sb.Length > 0) sb.Append(sb[^1]); i++; continue; }
            int len = i + 1 < body.Length && Table.ContainsKey(body.Substring(i, 2)) ? 2 : 1;
            var r = Table.GetValueOrDefault(body.Substring(i, len)) ?? body.Substring(i, len) switch { "。" => ". ", "、" => ", ", "？" => "? ", "！" => "! ", var s => s };
            if (twice) { sb.Append(r.StartsWith("ch") ? 't' : r[0]); twice = false; }
            else if (i > 0 && body[i - 1] == 'ん' && r[0] is 'a' or 'i' or 'u' or 'e' or 'o' or 'y') sb.Append('\'');
            sb.Append(r); i += len;
        }
        if (particle != '\0') sb.Append(particle == 'は' ? " wa" : " e");
        foreach (var c in word[(body.Length + (particle != '\0' ? 1 : 0))..]) sb.Append(c switch { '。' => '.', '、' => ',', '？' => '?', '！' => '!', _ => c });
        return sb.ToString();
    }
}
