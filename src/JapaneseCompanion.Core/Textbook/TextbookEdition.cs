using System.Text;
using System.Text.RegularExpressions;

namespace JapaneseCompanion.Core.Textbook;

/// <param name="Title">true: титульный лист найден и подходит; false: найдена другая книга; null: титульного листа нет или он не прочитан.</param>
public record EditionCheck(bool? Title, string? Reason = null);

/// <summary>
/// Поддерживается одна книга: «Minna no Nihongo», начальный уровень I, 3-е издание, основной том.
/// Сверяется распознанный текст, а не картинка: сканы бывают разные.
/// </summary>
public static partial class TextbookEdition
{
    public const string Book = "«Minna no Nihongo», начальный уровень I, 3-е издание (みんなの日本語 初級Ⅰ 第3版 本冊)";
    /// <summary>Сколько первых страниц файла смотреть в поисках титульного листа.</summary>
    public const int FrontPages = 8;
    const int MaxTitleLines = 15;

    static readonly (string Mark, string Name)[] Companions =
    [
        ("翻訳", "перевод и грамматический комментарий"), ("文法解説", "перевод и грамматический комментарий"), ("問題集", "сборник заданий"),
        ("練習帳", "рабочая тетрадь"), ("書いて覚える", "рабочая тетрадь"), ("漢字", "книга по кандзи"), ("聴解", "книга по аудированию"),
        ("トピック", "книга для чтения"), ("教え方", "книга для преподавателя"), ("手引き", "книга для преподавателя"), ("会話イラスト", "книга с картинками"), ("ローマ字", "версия латиницей (ローマ字版)"),
    ];

    [GeneratedRegex("初級(II|2|I|1)(?![0-9I])")] private static partial Regex Level();
    [GeneratedRegex("第([0-9])版")] private static partial Regex Edition();
    [GeneratedRegex(@"^第([0-9]{1,2})課$")] private static partial Regex LessonHeading();

    /// <summary>Ⅰ и I, полноширинные цифры, пробелы внутри строки: OCR и шрифты пишут по-разному.</summary>
    public static string Normalize(string text)
    {
        var s = Regex.Replace(text.Normalize(NormalizationForm.FormKC), @"\s+", "").ToUpperInvariant();
        // После «初級» OCR путает I с l, | и Ｉ.
        return Regex.Replace(s, "(?<=初級)[L|!]{1,2}", m => new string('I', m.Length));
    }

    public static EditionCheck Title(IEnumerable<OcrPage> front)
    {
        // Титульный лист короткий. В предисловии тоже есть «みんなの日本語» и названия других книг серии.
        var titles = front.OrderBy(p => p.Number).Take(FrontPages).Where(p => p.Lines.Count <= MaxTitleLines).Select(p => Normalize(string.Concat(p.Lines.Select(l => l.Text))))
            .Where(t => t.Contains("みんなの日本語") || t.Contains("MINNANONIHONGO")).ToList();
        if (titles.Count == 0) return new(null);
        // Обложка и титульный лист: берём страницу, где больше всего сведений.
        var t = titles.MaxBy(t => (Level().IsMatch(t) ? 1 : 0) + (Edition().IsMatch(t) ? 1 : 0))!;
        if (t.Contains("中級")) return new(false, "Это книга среднего уровня (中級), а нужна начального.");
        if (Companions.FirstOrDefault(c => t.Contains(c.Mark)) is { Mark: not null } c) return new(false, $"Это не основной том, а {c.Name} к нему.");
        if (Level().Match(t) is { Success: true } level && level.Groups[1].Value is "II" or "2") return new(false, "Это вторая часть (初級Ⅱ, уроки 26–50), а нужна первая.");
        if (Edition().Match(t) is { Success: true } edition && edition.Groups[1].Value != "3") return new(false, $"Это {edition.Groups[1].Value}-е издание, а нужно 3-е: в нём другие страницы и задания.");
        // Название есть, но уровень или издание не прочитаны: решают заголовки уроков.
        return Level().IsMatch(t) && Edition().IsMatch(t) ? new(true) : new(null);
    }

    /// <summary>Для файла без титульного листа: заголовки первых уроков.</summary>
    public static EditionCheck Lessons(IEnumerable<OcrPage> pages)
    {
        var found = pages.SelectMany(p => p.Lines).Select(l => LessonHeading().Match(Normalize(l.Text))).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value)).ToHashSet();
        if (found.Any(n => n is >= 26 and <= 50) && !found.Overlaps([1, 2, 3])) return new(false, "Это вторая часть (初級Ⅱ, уроки 26–50), а нужна первая.");
        // Один заголовок OCR может потерять, поэтому хватает любого из первых трёх.
        return found.Overlaps([1, 2, 3]) ? new(true) : new(false, "Не найдены заголовки первых уроков (第1課, 第2課).");
    }
}
