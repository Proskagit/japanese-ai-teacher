namespace JapaneseCompanion.Core.Textbook;

public enum FragmentStatus { Auto, Review, Checked }

public class TextbookFile
{
    public long Id { get; set; }
    public required string Title { get; set; }
    /// <summary>PDF остаётся на своём месте, страницы в базу не копируются.</summary>
    public required string Path { get; set; }
    public required string Hash { get; set; }
    public int Pages { get; set; }
    public DateTime ImportedAt { get; set; }
}

/// <summary>Кусок учебника: пункт, пример или диалог. Координаты — доли ширины и высоты страницы.</summary>
public class Fragment
{
    public long Id { get; set; }
    public long TextbookId { get; set; }
    public int Lesson { get; set; }
    public required string Section { get; set; }
    public int PdfPage { get; set; }
    /// <summary>null, если печатная нумерация книги неизвестна.</summary>
    public int? PrintedPage { get; set; }
    /// <summary>Как распознано; правка ученика сюда не попадает.</summary>
    public required string Original { get; set; }
    public required string Text { get; set; }
    /// <summary>Для поиска: текст и его чтение без пробелов и знаков.</summary>
    public string Key { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; }
    public double H { get; set; }
    public double Confidence { get; set; }
    public FragmentStatus Status { get; set; }

    public string Page => PrintedPage is { } p ? $"с. {p}" : $"с. PDF {PdfPage}";
    public string Reference => $"урок {Lesson}, {Page}, {Section}";
}

/// <summary>Слово из указателя в конце книги.</summary>
public class TextbookWord
{
    public long Id { get; set; }
    public long TextbookId { get; set; }
    public required string Kana { get; set; }
    public string? Written { get; set; }
    public int Lesson { get; set; }
}

public record OcrLine(string Text, double X, double Y, double W, double H, double Confidence);
public record OcrPage(int Number, IReadOnlyList<OcrLine> Lines);
public record ParsedBook(IReadOnlyList<Fragment> Fragments, IReadOnlyList<TextbookWord> Words);

public interface ITextbookStore
{
    Task<TextbookFile?> CurrentAsync();
    /// <summary>Заменяет прежний учебник. Правки ученика переносятся, если страница и распознанный текст совпали.</summary>
    Task ReplaceAsync(TextbookFile file, ParsedBook book);
    Task MoveAsync(TextbookFile file, string path);
    Task<IReadOnlyList<Fragment>> FragmentsAsync(int? lesson, string? query);
    Task<IReadOnlyList<TextbookWord>> WordsAsync(int lesson);
    Task SaveTextAsync(Fragment fragment, string text);
}
