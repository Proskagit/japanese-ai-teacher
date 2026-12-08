using System.Text;
using System.Text.RegularExpressions;

namespace JapaneseCompanion.Core.Japanese;

public record TextPart(string Text, bool Changed);

/// <summary>Чем ошибочная фраза отличается от верной: по словам и частицам. Пробелы и знаки не сравниваются.</summary>
public static partial class PhraseDiff
{
    public static (IReadOnlyList<TextPart> Wrong, IReadOnlyList<TextPart> Right) Compare(string wrong, string right)
    {
        var a = Glossary.Split(wrong); var b = Glossary.Split(right); int n = a.Count, m = b.Count;
        bool Same(int i, int j) => KanaText.Key(a[i].Text) == KanaText.Key(b[j].Text);
        // Самая длинная общая последовательность слов.
        var len = new int[n + 1, m + 1];
        for (int i = n - 1; i >= 0; i--) for (int j = m - 1; j >= 0; j--) len[i, j] = Same(i, j) ? len[i + 1, j + 1] + 1 : Math.Max(len[i + 1, j], len[i, j + 1]);
        var keepA = new HashSet<int>(); var keepB = new HashSet<int>();
        for (int i = 0, j = 0; i < n && j < m;) if (Same(i, j)) { keepA.Add(i++); keepB.Add(j++); } else if (len[i + 1, j] >= len[i, j + 1]) i++; else j++;
        return (Parts(wrong, a, keepA), Parts(right, b, keepB));
    }

    static List<TextPart> Parts(string text, List<FoundWord> words, HashSet<int> keep)
    {
        var parts = new List<TextPart>(); int at = 0;
        for (int i = 0; i < words.Count; i++)
        {
            var w = words[i]; if (w.Start > at) parts.Add(new(text[at..w.Start], false));
            parts.Add(new(w.Text, !keep.Contains(i))); at = w.Start + w.Length;
        }
        if (at < text.Length) parts.Add(new(text[at..], false));
        return parts;
    }

    [GeneratedRegex(@"[ぁ-ゖァ-ヶー][ぁ-ゖァ-ヶー 、。]*[ぁ-ゖァ-ヶー。]|[ぁ-ゖァ-ヶ]")] private static partial Regex Run();

    /// <summary>Romaji фразы. Частицы отделены от слов, даже если в кане пробелов нет.</summary>
    public static string Romaji(string kana)
    {
        kana = kana.Replace("・", " ・ ").Replace("（", " （"); var sb = new StringBuilder(); int at = 0;
        foreach (var w in Glossary.Split(kana)) { sb.Append(kana, at, w.Start - at).Append(' ').Append(w.Text); at = w.Start + w.Length; }
        return KanaRomanizer.Convert(sb.Append(kana, at, kana.Length - at).ToString());
    }

    /// <summary>Дописывает romaji в скобках после японских слов внутри русского текста. Строки с кандзи не трогает.</summary>
    public static string WithRomaji(string text) => string.Join('\n', text.Split('\n').Select(line => line.Any(c => c is >= '一' and <= '龯') ? line
        : Run().Replace(line, m => $"{m.Value} ({Romaji(m.Value).TrimEnd('.', ',', ' ')})")));
}
