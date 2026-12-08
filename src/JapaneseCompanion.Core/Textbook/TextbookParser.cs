using System.Text.RegularExpressions;

namespace JapaneseCompanion.Core.Textbook;

/// <summary>Печатная нумерация конкретного файла: OCR мелкие номера внизу страниц не читает.</summary>
public record PageNumbers(int Offset, int First, IReadOnlyDictionary<int, int> Moved)
{
    /// <summary>«Minna no Nihongo, 3-е издание»: печатная = PDF − 20, страницы 73 и 74 в файле переставлены.</summary>
    static readonly PageNumbers Minna = new(20, 22, new Dictionary<int, int> { [93] = 74, [94] = 73 });
    public static PageNumbers? For(string hash) => hash.Equals("8c26c2585f48d0e949e57bfe2affdf3f93bb0094dfefd1c2522267567476df78", StringComparison.OrdinalIgnoreCase) ? Minna : null;
    public int? Printed(int pdf) => pdf < First ? null : Moved.TryGetValue(pdf, out var p) ? p : pdf - Offset;
}

/// <summary>Распознанные строки → уроки, разделы, фрагменты и слова указателя. Рассчитан на строение Minna no Nihongo.</summary>
public static partial class TextbookParser
{
    public const string Patterns = "文型", Examples = "例文", Dialogue = "会話", Review = "復習";
    [GeneratedRegex(@"^(文型|例文|文例|会話|練習\s*[ABC]|問題|復習\s*[A-Z])$")] private static partial Regex Heading();
    [GeneratedRegex("^(動詞のフォーム|学習項目一覧)$")] private static partial Regex Appendix();
    [GeneratedRegex(@"^第.{1,3}課$|^\d{1,3}$|^(ぶんけい|れいぶん|かいわ|れんしゅう|もんだい|ふくしゅう)$")] private static partial Regex Furniture();
    [GeneratedRegex(@"^\d{1,2}\s*[.．]")] private static partial Regex Item();
    [GeneratedRegex(@"^(?<k>[^()（）]*[ぁ-ゖァ-ヶー][^()（）]*?)(?:[(（](?<w>.+?)[)）])?\s*(?<l>\d{1,2})(?:[.,、・]\d{1,2})*$")] private static partial Regex IndexWord();

    public static ParsedBook Parse(IEnumerable<OcrPage> pages, PageNumbers? numbers)
    {
        var fragments = new List<Fragment>(); var words = new List<TextbookWord>();
        int lesson = 0, start = -1; string section = ""; bool appendix = false; int order = 0;
        foreach (var page in pages.OrderBy(p => numbers?.Printed(p.Number) ?? p.Number - 1000))
        {
            order++;
            bool Has(string name) => page.Lines.Any(l => Name(l) == name && l.X < 0.2);
            if (lesson > 0 && page.Lines.Any(l => Appendix().IsMatch(l.Text.Trim()) && l.X < 0.2)) appendix = true;
            if (appendix) { words.AddRange(Index(page)); continue; }
            // Номер из заголовка бывает прочитан неверно, поэтому уроки считаем по порядку. Один из двух заголовков тоже может потеряться.
            if (Has(Patterns) && Has(Examples) || (Has(Patterns) || Has(Examples)) && order >= start + 3) { lesson++; start = order; section = Patterns; }
            else if (lesson > 0 && order == start + 1) section = Dialogue;
            if (lesson == 0) continue;

            var block = new List<OcrLine>();
            void Flush()
            {
                if (block.Count > 0)
                {
                    double x = block.Min(l => l.X), y = block.Min(l => l.Y); var text = string.Join('\n', block.Select(l => l.Text.Trim()));
                    double sure = block.Sum(l => l.Confidence * l.Text.Length) / block.Sum(l => l.Text.Length);
                    fragments.Add(new()
                    {
                        Lesson = lesson, Section = section, PdfPage = page.Number, PrintedPage = numbers?.Printed(page.Number), Original = text, Text = text, Confidence = sure,
                        X = x, Y = y, W = block.Max(l => l.X + l.W) - x, H = block.Max(l => l.Y + l.H) - y, Status = sure < 0.85 || block.Any(l => l.Confidence < 0.65) ? FragmentStatus.Review : FragmentStatus.Auto
                    });
                }
                block.Clear();
            }
            foreach (var line in page.Lines)
            {
                var text = line.Text.Trim();
                if (text.Length == 0 || Furniture().IsMatch(text)) continue;
                if (Heading().IsMatch(text)) { Flush(); section = text.StartsWith(Review) ? Review : Name(line).Replace(" ", ""); continue; }
                if (section != Dialogue && Item().IsMatch(text)) Flush();
                block.Add(line);
            }
            Flush();
        }
        return new(fragments, words);
    }

    /// <summary>Заголовок 例文 иногда читается задом наперёд.</summary>
    static string Name(OcrLine l) => l.Text.Trim() is var t && t == "文例" ? Examples : t;

    static List<TextbookWord> Index(OcrPage page)
    {
        // Длинная запись продолжается на следующей строке в скобках.
        var rows = new List<string>();
        foreach (var t in page.Lines.Select(l => l.Text.Trim())) if (rows.Count > 0 && t.Length > 0 && t[0] is '(' or '（' && !char.IsDigit(rows[^1][^1])) rows[^1] += t; else if (t.Length > 1) rows.Add(t);
        var found = rows.Select(r => IndexWord().Match(r)).Where(m => m.Success && int.Parse(m.Groups["l"].Value) is >= 1 and <= 50)
            .Select(m => new TextbookWord { Kana = m.Groups["k"].Value.Trim(), Written = m.Groups["w"].Success ? m.Groups["w"].Value : null, Lesson = int.Parse(m.Groups["l"].Value) }).ToList();
        return found.Count >= 10 && found.Count >= rows.Count * 0.6 ? found : [];
    }
}
