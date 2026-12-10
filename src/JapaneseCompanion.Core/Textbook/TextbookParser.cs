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
    [GeneratedRegex(@"^(文型|例文|文例|会話|練習\s*[ABC]|問題|復習\s*[A-Z]|総復習|副詞・接続詞・会話表現のまとめ.{0,3})$")] private static partial Regex Heading();
    [GeneratedRegex("^(動詞のフォーム|学習項目一覧)$")] private static partial Regex Appendix();
    [GeneratedRegex(@"^第.{0,3}[課節]?$|^.{0,3}課(\s*\|?\s*第)?$|^\d{1,3}$|^(ぶんけい|れいぶん|かいわ|れんしゅう|もんだい|ふくしゅう)$")] private static partial Regex Furniture();
    /// <summary>Номер пункта: «5.». Точку OCR иногда читает как запятую, а значок диска перед номером — как скобки или подпункт: «()2,1)», «(3.1)», «4)2.1)».</summary>
    [GeneratedRegex(@"^(?:[(（]?\d\)(?=\d{1,2}\s*[.．](?:\d\)|例))|\(\)|[(（])?(?<n>\d{1,2})\s*(?:[.．]|,(?=\d\)))")] private static partial Regex Item();
    /// <summary>Начало пункта внутри 文型 и 例文, которые хранятся одним фрагментом.</summary>
    [GeneratedRegex(@"^\d{1,2}\s*[.．]", RegexOptions.Multiline)] private static partial Regex Sentence();
    [GeneratedRegex(@"^[()（）\d\s.,]+$")] private static partial Regex Noise();
    [GeneratedRegex(@"^(?<k>[^()（）]*[ぁ-ゖァ-ヶー][^()（）]*?)(?:[(（](?<w>.+?)[)）])?\s*(?<l>\d{1,2})(?:[.,、・]\d{1,2})*$")] private static partial Regex IndexWord();

    /// <summary>Задание 問題 на слух: в книге у него только пустые строки для ответа, текст звучит с диска.</summary>
    public const string Listening = "聴解";
    /// <summary>Поправка на неровную строку: номер пункта бывает чуть ниже первой строки текста рядом.</summary>
    const double Slack = 0.01;

    /// <summary>Разделы с пронумерованными упражнениями: у них картинки под текстом и продолжение на следующей странице.</summary>
    static bool Exercises(string section) => section.StartsWith("練習") || section == "問題" || section == Listening || section == Review;

    /// <summary>Разделы, которые целиком одно задание: 文型 и 例文 в начале урока, 会話.</summary>
    static bool Whole(string section) => section is Patterns or Examples or Dialogue;

    /// <summary>Пронумерованные предложения 文型 или 例文 по отдельности, для устных вопросов.</summary>
    public static IEnumerable<string> Sentences(string text)
    {
        var starts = Sentence().Matches(text).Select(m => m.Index).ToList();
        if (starts.Count == 0) { yield return text.Trim(); yield break; }
        for (int i = 0; i < starts.Count; i++) yield return text[starts[i]..(i + 1 < starts.Count ? starts[i + 1] : text.Length)].Trim();
    }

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
            section = Read(page, lesson, section, fragments, numbers);
        }
        return new(fragments, words);
    }

    /// <summary>
    /// Одна страница. Номер пункта у левого края открывает полосу до следующего номера: всё в этой полосе, и колонка справа тоже, относится к пункту.
    /// Строки ниже заголовка раздела относятся к нему. Возвращает раздел, которым страница закончилась.
    /// </summary>
    static string Read(OcrPage page, int lesson, string section, List<Fragment> fragments, PageNumbers? numbers)
    {
        var lines = Clean(page.Lines);
        var headings = lines.Where(l => Heading().IsMatch(l.Text.Trim())).OrderBy(l => l.Y).ToList();
        string SectionAt(double y) => headings.LastOrDefault(h => h.Y <= y + Slack) is { } h ? (h.Text.Trim() is var t && (t.Contains(Review) || t.StartsWith("副詞")) ? Review : Name(h).Replace(" ", "")) : section;
        OcrLine? HeadingAt(double y) => headings.LastOrDefault(h => h.Y <= y + Slack);
        var anchors = lines.Where(l => !headings.Contains(l) && Item().IsMatch(l.Text.Trim()) && l.X < 0.3 && !Whole(SectionAt(l.Y))).OrderBy(l => l.Y).ToList();

        var groups = new List<(string Section, OcrLine? Anchor, OcrLine? Heading, List<OcrLine> Lines)>();
        foreach (var line in lines.Where(l => !headings.Contains(l)))
        {
            var sec = SectionAt(line.Y); var heading = HeadingAt(line.Y);
            // Номер пункта ищем только ниже заголовка своего раздела. Подписи картинок между заголовком и первым пунктом относятся к первому пункту.
            bool Under(OcrLine a) => heading is null || a.Y >= heading.Y - Slack;
            var anchor = Whole(sec) ? null : anchors.LastOrDefault(a => a.Y <= line.Y + Slack && Under(a))
                ?? (heading is not null && Exercises(sec) && anchors.FirstOrDefault(a => a.Y > line.Y && Under(a) && HeadingAt(a.Y) == heading) is { } first && Item().Match(first.Text.Trim()).Groups["n"].Value == "1" ? first : null);
            var g = groups.FirstOrDefault(g => g.Section == sec && g.Anchor == anchor && g.Heading == heading);
            if (g.Lines is null) groups.Add(g = (sec, anchor, heading, []));
            if (line == anchor) g.Lines.Insert(0, line); else g.Lines.Add(line);
        }

        var made = new List<(Fragment Fragment, bool Item)>();
        foreach (var g in groups.OrderBy(g => g.Lines.Min(l => l.Y)))
        {
            var text = string.Join('\n', g.Lines.Select(l => l.Text.Trim()));
            double sure = g.Lines.Sum(l => l.Confidence * l.Text.Length) / Math.Max(1, g.Lines.Sum(l => l.Text.Length));
            var review = sure < 0.85 || g.Lines.Any(l => l.Confidence < 0.65);
            // Начало страницы до первого номера — хвост упражнения с прошлой страницы.
            if (g.Anchor is null && g.Heading is null && Exercises(g.Section) && fragments.LastOrDefault() is { } last && last.Lesson == lesson && Exercises(last.Section) && last.PdfPage != page.Number)
            {
                last.Original += "\n" + text; last.Text = last.Original;
                if (review) last.Status = FragmentStatus.Review;
                continue;
            }
            double x = g.Lines.Min(l => l.X), y = Math.Min(g.Lines.Min(l => l.Y), g.Heading is { } h && g.Anchor is not null && g.Lines[0] == g.Anchor && g.Lines.Any(l => l.Y < g.Anchor.Y - Slack) ? h.Y + h.H + Slack : 1);
            var name = g.Section == "問題" && g.Anchor is not null && Japanese(text) < 8 ? Listening : g.Section;
            var f = new Fragment
            {
                Lesson = lesson, Section = name, PdfPage = page.Number, PrintedPage = numbers?.Printed(page.Number), Original = text, Text = text, Confidence = sure,
                X = x, Y = y, W = g.Lines.Max(l => l.X + l.W) - x, H = g.Lines.Max(l => l.Y + l.H) - y, Status = review ? FragmentStatus.Review : FragmentStatus.Auto
            };
            fragments.Add(f); made.Add((f, g.Anchor is not null && Exercises(g.Section)));
        }

        // Картинки к упражнению OCR не читает: рамка пункта тянется до следующего пункта или до низа страницы и на всю ширину текста.
        double right = Math.Min(0.97, Math.Max(page.Lines.Select(l => l.X + l.W).DefaultIfEmpty(0.9).Max(), 1.02 - page.Lines.Select(l => l.X).DefaultIfEmpty(0.1).Min()));
        double bottom = Math.Max(0.94, page.Lines.Select(l => l.Y + l.H).DefaultIfEmpty(0).Max());
        for (int i = 0; i < made.Count; i++)
        {
            if (!made[i].Item) continue;
            var f = made[i].Fragment; var below = made.Skip(i + 1).Select(m => m.Fragment.Y).Concat(headings.Select(h => h.Y)).Where(y => y > f.Y + Slack).DefaultIfEmpty(bottom + Slack).Min() - Slack;
            f.H = Math.Max(f.H, below - f.Y); f.W = Math.Max(f.W, right - f.X);
        }
        return headings.Count > 0 ? SectionAt(headings[^1].Y) : section;
    }

    /// <summary>
    /// Шум распознавания: одну строку OCR иногда возвращает дважды, второй раз с ошибками. Из лежащих друг на друге строк оставляем более уверенную.
    /// Колонтитулы и короткие обрывки из скобок и цифр, например рядом со значком диска, убираем.
    /// </summary>
    static List<OcrLine> Clean(IReadOnlyList<OcrLine> all)
    {
        static double Overlap(OcrLine a, OcrLine b)
        {
            double w = Math.Min(a.X + a.W, b.X + b.W) - Math.Max(a.X, b.X), h = Math.Min(a.Y + a.H, b.Y + b.H) - Math.Max(a.Y, b.Y);
            return w <= 0 || h <= 0 ? 0 : w * h / Math.Max(1e-9, Math.Min(a.W * a.H, b.W * b.H));
        }
        var lines = all.Where(l => l.Text.Trim() is var t && t.Length > 0 && !Furniture().IsMatch(t) && !(t.Length <= 5 && Noise().IsMatch(t) && !Item().IsMatch(t))).ToList();
        static string Bare(OcrLine l) => l.Text.Replace(" ", "").Trim();
        static bool Head(OcrLine l) => Heading().IsMatch(Name(l));
        // Кусок строки, прочитанный отдельно, уступает целой строке, затем заголовок раздела — похожему обрывку («仏文» и «例文»), иначе остаётся более уверенная.
        bool Loses(OcrLine a, OcrLine b) => Bare(a) == Bare(b) ? lines.IndexOf(b) < lines.IndexOf(a)
            : Bare(b).Contains(Bare(a)) ? true : Bare(a).Contains(Bare(b)) ? false
            : Head(a) != Head(b) ? Head(b) : b.Confidence > a.Confidence || b.Confidence == a.Confidence && lines.IndexOf(b) < lines.IndexOf(a);
        return [.. lines.Where(a => !lines.Any(b => b != a && Overlap(a, b) >= 0.5 && Loses(a, b)))];
    }

    static int Japanese(string text) => text.Count(c => c is >= '\u3040' and <= '\u30FF' or >= '\u4E00' and <= '\u9FFF');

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
