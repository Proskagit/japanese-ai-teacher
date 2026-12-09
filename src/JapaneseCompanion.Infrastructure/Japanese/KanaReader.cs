using System.Text;
using System.Text.RegularExpressions;
using JapaneseCompanion.Core.Japanese;
using JapaneseCompanion.Core.Speech;
using NMeCab.Specialized;

namespace JapaneseCompanion.Infrastructure.Japanese;

/// Кандзи → хирагана. Числа со счётчиками и частые слова — правилами, остальное — MeCab/IPADIC.
/// Берётся чтение, а не произношение, поэтому частицы остаются は/へ/を.
public class KanaReader : IKanaReader
{
    readonly MeCabIpaDicTagger tagger = MeCabIpaDicTagger.Create();
    const string N = "[0-9,〇一二三四五六七八九十百千万]+";
    static readonly Dictionary<string, string> Words = new()
    {
        ["昨日"] = "きのう", ["今日"] = "きょう", ["明日"] = "あした", ["日本語"] = "にほんご", ["日本人"] = "にほんじん", ["日本"] = "にほん", ["私"] = "わたし", ["一人"] = "ひとり", ["二人"] = "ふたり",
        ["一つ"] = "ひとつ", ["二つ"] = "ふたつ", ["三つ"] = "みっつ", ["四つ"] = "よっつ", ["五つ"] = "いつつ", ["六つ"] = "むっつ", ["七つ"] = "ななつ", ["八つ"] = "やっつ", ["九つ"] = "ここのつ"
    };
    static readonly string[] D = ["", "いち", "に", "さん", "よん", "ご", "ろく", "なな", "はち", "きゅう"];
    static readonly string[] Days = ["", "ついたち", "ふつか", "みっか", "よっか", "いつか", "むいか", "なのか", "ようか", "ここのか", "とおか"];
    static readonly Regex Rules = new(
        $"(?<m>{N})月(?<d>{N})日|(?<w>{string.Join("|", Words.Keys)})(?![0-9])|(?<n>{N})(?<c>時|分|円|人|月|枚|番線|階)|(?<q>何)(?=[でのに]?(?:す|番|時|分|人|月|日|枚|階|曜|行|の|円))|(?<a>[0-9][0-9,]*)");

    /// Слова, услышанные катаканой, остаются катаканой.
    public string Read(string text)
    {
        text = text.Normalize(NormalizationForm.FormKC); var sb = new StringBuilder(); int at = 0;
        foreach (Match m in Rules.Matches(text))
        {
            sb.Append(Parse(text[at..m.Index])); at = m.Index + m.Length;
            if (m.Groups["m"].Success) sb.Append(Count(Value(m.Groups["m"].Value), "月")).Append(Day(Value(m.Groups["d"].Value)));
            else if (m.Groups["w"].Success) sb.Append(Words[m.Value]);
            else if (m.Groups["n"].Success) sb.Append(Count(Value(m.Groups["n"].Value), m.Groups["c"].Value));
            else if (m.Groups["q"].Success)
            {
                sb.Append("なん");
                foreach (var (k, v) in new[] { ("時", "じ"), ("人", "にん"), ("月", "がつ"), ("日", "にち"), ("分", "ぷん"), ("階", "がい") })
                    if (text.AsSpan(at).StartsWith(k)) { sb.Append(v); at++; break; }
            }
            else sb.Append(Number(Value(m.Value)));
            if (at > m.Index + m.Length) return sb + Read(text[at..]);
        }
        return sb.Append(Parse(text[at..])).ToString();
    }

    /// <summary>Есть ли такое слово (или слова) катаканой в словаре: エレベーター да, アジアハ нет.</summary>
    public bool IsWord(string katakana)
    {
        lock (tagger) return tagger.Parse(katakana).All(n => n.Stat == NMeCab.MeCabNodeStat.Nor && n.OriginalForm is { Length: > 0 } f && f != "*");
    }

    string Parse(string s)
    {
        if (s.Length == 0) return "";
        // Анализатор хранит состояние разбора, поэтому обращаемся к нему по одному.
        lock (tagger) return string.Concat(tagger.Parse(s).Select(n => string.IsNullOrEmpty(n.Reading) || n.Reading == "*" || n.Surface.All(KanaText.IsKana) ? n.Surface : KanaText.ToHiragana(n.Reading)));
    }

    static int Value(string s)
    {
        s = s.Replace(",", ""); if (int.TryParse(s, out var v)) return v;
        int total = 0, part = 0, digit = 0;
        foreach (var c in s)
        {
            int i = "〇一二三四五六七八九".IndexOf(c);
            if (i >= 0) digit = digit * 10 + i; else if (char.IsDigit(c)) digit = digit * 10 + c - '0';
            else if (c == '万') { total += Math.Max(part + digit, 1) * 10000; part = digit = 0; }
            else { part += Math.Max(digit, 1) * (c == '十' ? 10 : c == '百' ? 100 : 1000); digit = 0; }
        }
        return total + part + digit;
    }

    static string Number(int n)
    {
        if (n == 0) return "ゼロ"; var s = n >= 10000 ? Number(n / 10000) + "まん" : ""; n %= 10000;
        s += (n / 1000) switch { 0 => "", 1 => "せん", 3 => "さんぜん", 8 => "はっせん", var k => D[k] + "せん" }; n %= 1000;
        s += (n / 100) switch { 0 => "", 1 => "ひゃく", 3 => "さんびゃく", 6 => "ろっぴゃく", 8 => "はっぴゃく", var k => D[k] + "ひゃく" }; n %= 100;
        return s + (n / 10) switch { 0 => "", 1 => "じゅう", var k => D[k] + "じゅう" } + D[n % 10];
    }

    static string Count(int n, string c)
    {
        int u = n % 10; var head = n - u > 0 ? Number(n - u) : ""; if (n == 0) return Number(0) + Suffix(c);
        string Sokuon(string one, string six, string eight, string ten, string k, string p) => u switch
        { 1 => head + one + p, 3 when c == "分" => head + "さん" + p, 4 when c == "分" => head + "よん" + p, 6 => head + six + p, 8 => head + eight + p, 0 when n % 100 != 0 => head[..^1] + ten + p, _ => head + D[u] + k };
        return c switch
        {
            "時" => head + u switch { 4 => "よ", 7 => "しち", 9 => "く", _ => D[u] } + "じ",
            "月" => head + u switch { 4 => "し", 7 => "しち", 9 => "く", _ => D[u] } + "がつ",
            "人" => n == 1 ? "ひとり" : n == 2 ? "ふたり" : head + (u == 4 ? "よ" : D[u]) + "にん",
            "円" => head + (u == 4 ? "よ" : D[u]) + "えん",
            "分" => Sokuon("いっ", "ろっ", "はっ", "っ", "ふん", "ぷん"),
            "階" => u == 3 ? head + "さんがい" : Sokuon("いっ", "ろっ", "はっ", "っ", "かい", "かい"),
            _ => head + D[u] + Suffix(c)
        };
    }
    static string Suffix(string c) => c switch { "枚" => "まい", "番線" => "ばんせん", "時" => "じ", "円" => "えん", "分" => "ふん", "人" => "にん", "月" => "がつ", _ => "かい" };
    static string Day(int d) => d is > 0 and <= 10 ? Days[d] : d == 20 ? "はつか" : d % 10 == 4 ? Number(d - 4) + "よっか" : Number(d - d % 10) + (d % 10) switch { 7 => "しち", 9 => "く", var u => D[u] } + "にち";
}
