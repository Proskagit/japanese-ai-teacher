using System.Text;

namespace JapaneseCompanion.Core.Japanese;

public enum KanaMode { Hiragana, Katakana, Off }

/// <summary>
/// Romaji → кана по мере ввода. Функция без состояния: получает весь текст поля, уже введённая кана не меняется.
/// Заглавные буквы дают катакану. Отдельные слова wa, o, e после пробела считаются частицами は, を, へ.
/// </summary>
public static class RomajiConverter
{
    const string Vowels = "aiueo";
    static readonly Dictionary<string, string> Table = Build();

    static Dictionary<string, string> Build()
    {
        var t = new Dictionary<string, string>();
        void Row(string consonant, string kana)
        {
            var parts = kana.Split(' ');
            for (int i = 0; i < 5; i++) if (parts[i] != "_") t[consonant + Vowels[i]] = parts[i];
        }
        Row("", "あ い う え お"); Row("k", "か き く け こ"); Row("s", "さ し す せ そ"); Row("t", "た ち つ て と");
        Row("n", "な に ぬ ね の"); Row("h", "は ひ ふ へ ほ"); Row("m", "ま み む め も"); Row("r", "ら り る れ ろ"); Row("l", "ら り る れ ろ");
        Row("g", "が ぎ ぐ げ ご"); Row("z", "ざ じ ず ぜ ぞ"); Row("d", "だ ぢ づ で ど"); Row("b", "ば び ぶ べ ぼ"); Row("p", "ぱ ぴ ぷ ぺ ぽ");
        Row("y", "や _ ゆ いぇ よ"); Row("w", "わ うぃ _ うぇ を"); Row("f", "ふぁ ふぃ ふ ふぇ ふぉ"); Row("v", "ゔぁ ゔぃ ゔ ゔぇ ゔぉ");
        Row("j", "じゃ じ じゅ じぇ じょ"); Row("sh", "しゃ し しゅ しぇ しょ"); Row("ch", "ちゃ ち ちゅ ちぇ ちょ");
        Row("ts", "つぁ つぃ つ つぇ つぉ"); Row("dz", "_ ぢ づ _ _"); Row("th", "_ てぃ _ _ _"); Row("dh", "_ でぃ _ _ _");
        Row("x", "ぁ ぃ ぅ ぇ ぉ"); Row("xy", "ゃ _ ゅ _ ょ");
        foreach (var (c, k) in new[] { ("k", 'き'), ("s", 'し'), ("t", 'ち'), ("c", 'ち'), ("n", 'に'), ("h", 'ひ'), ("m", 'み'), ("r", 'り'), ("l", 'り'), ("g", 'ぎ'), ("z", 'じ'), ("j", 'じ'), ("d", 'ぢ'), ("b", 'び'), ("p", 'ぴ') })
        { t[c + "ya"] = k + "ゃ"; t[c + "yu"] = k + "ゅ"; t[c + "yo"] = k + "ょ"; }
        t["xtu"] = t["xtsu"] = "っ"; t["twu"] = "とぅ"; t["dwu"] = "どぅ";
        return t;
    }

    /// <param name="final">true — ввод закончен: последняя n становится ん, частицы дописываются, пробелы убираются.</param>
    public static string Convert(string text, KanaMode mode, bool final = false)
    {
        if (mode != KanaMode.Off) text = Particles(Letters(text, mode, final), final);
        return final ? Join(text) : text;
    }

    static string Letters(string text, KanaMode mode, bool final)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < text.Length;)
        {
            char raw = text[i], c = char.ToLowerInvariant(raw), next = i + 1 < text.Length ? char.ToLowerInvariant(text[i + 1]) : '\0';
            bool kata = mode == KanaMode.Katakana || raw is >= 'A' and <= 'Z';
            void Put(string kana) => sb.Append(kata ? KanaText.ToKatakana(kana) : kana);

            if (c is not (>= 'a' and <= 'z'))
            {
                bool afterKana = sb.Length > 0 && !char.IsAscii(sb[^1]);
                sb.Append(!afterKana ? raw : raw switch { '-' => 'ー', '.' => '。', ',' => '、', '?' => '？', '!' => '！', _ => raw });
                i++; continue;
            }
            if (c == 'n' && !Vowels.Contains(next) && next != 'y')
            {
                if (next == '\'') { Put("ん"); i += 2; continue; }
                bool typing = next == '\0' || KanaText.IsKana(next);
                if (typing && !final) sb.Append(raw);
                // «honn» + пробел: вторая n уже превратилась в ん, третьей не нужно.
                else if (next is >= 'a' and <= 'z' || sb.Length == 0 || sb[^1] is not ('ん' or 'ン')) Put("ん");
                i++; continue;
            }
            if (c == 'm' && next is 'b' or 'p' or 'm') { Put("ん"); i++; continue; }
            if (!Vowels.Contains(c) && (c == next || (c == 't' && next == 'c'))) { Put("っ"); i++; continue; }

            int len = Math.Min(4, text.Length - i);
            for (; len > 0; len--) if (Table.TryGetValue(text.Substring(i, len).ToLowerInvariant(), out var kana)) { Put(kana); break; }
            if (len == 0) { sb.Append(raw); len = 1; }
            i += len;
        }
        return sb.ToString();
    }

    static string Particles(string text, bool final)
    {
        var words = text.Split(' ');
        for (int i = 0; i < words.Length; i++)
        {
            var body = words[i].TrimEnd('。', '、', '？', '！');
            // Последнее слово ещё печатается, пока после него нет пробела или знака.
            if (i == words.Length - 1 && !final && body.Length == words[i].Length) continue;
            var fixedWord = body switch
            {
                "わ" when i > 0 => "は", "お" when i > 0 => "を", "え" when i > 0 => "へ",
                "こんにちわ" => "こんにちは", "こんばんわ" => "こんばんは", "でわ" => "では", "それでわ" => "それでは",
                _ => body.Replace("でわありま", "ではありま")
            };
            words[i] = fixedWord + words[i][body.Length..];
        }
        return string.Join(' ', words);
    }

    /// <summary>В японском пробелы не нужны. Рядом с русскими словами (ученик не знал японского) пробел остаётся.</summary>
    static string Join(string text)
    {
        text = text.Trim(); if (!text.Any(KanaText.IsKana)) return text;
        return System.Text.RegularExpressions.Regex.Replace(text, "[ 　]+", m => Cyrillic(text, m.Index - 1) || Cyrillic(text, m.Index + m.Length) ? " " : "");
    }
    static bool Cyrillic(string s, int i) => i >= 0 && i < s.Length && s[i] is >= 'А' and <= 'я' or 'ё' or 'Ё';
}
