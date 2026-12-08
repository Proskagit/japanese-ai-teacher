using JapaneseCompanion.Core.Textbook;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace JapaneseCompanion.Infrastructure.Textbook;

/// <summary>Чтение PDF: текстовый слой, если он есть, иначе картинка скана.</summary>
public static class PdfFile
{
    public static PdfDocument Open(string path)
    {
        try { return PdfDocument.Open(path); }
        catch (Exception e) when (e is not OutOfMemoryException) { throw new TextbookException("Не удалось открыть PDF. Проверьте, что файл на месте, не повреждён и без пароля.", e); }
    }

    /// <returns>null, если на странице мало текста: её нужно распознавать.</returns>
    public static OcrPage? Text(Page page)
    {
        if (page.Letters.Count < 20) return null;
        var lines = new List<List<Letter>>();
        foreach (var l in page.Letters.Where(l => !string.IsNullOrWhiteSpace(l.Value)).OrderByDescending(l => l.StartBaseLine.Y).ThenBy(l => l.StartBaseLine.X))
            if (lines.Count > 0 && Math.Abs(lines[^1][0].StartBaseLine.Y - l.StartBaseLine.Y) < 2) lines[^1].Add(l); else lines.Add([l]);
        return new(page.Number, [.. lines.Select(l =>
        {
            double left = l.Min(c => c.StartBaseLine.X), right = l.Max(c => c.EndBaseLine.X), height = l.Max(c => c.PointSize);
            return new OcrLine(string.Concat(l.OrderBy(c => c.StartBaseLine.X).Select(c => c.Value)), left / page.Width, 1 - (l[0].StartBaseLine.Y + height) / page.Height, (right - left) / page.Width, height / page.Height, 1);
        })]);
    }

    /// <returns>Самая большая картинка страницы: JPEG или PNG.</returns>
    public static (byte[] Bytes, string Extension)? Image(Page page)
    {
        if (page.GetImages().MaxBy(i => (long)i.WidthInSamples * i.HeightInSamples) is not { } image) return null;
        var raw = image.RawBytes.ToArray();
        return raw is [0xFF, 0xD8, ..] ? (raw, ".jpg") : image.TryGetPng(out var png) ? (png, ".png") : null;
    }

    public static Task<byte[]?> PageImageAsync(string path, int number) => Task.Run(() => { using var pdf = Open(path); return number >= 1 && number <= pdf.NumberOfPages ? Image(pdf.GetPage(number))?.Bytes : null; });
}

public class TextbookException(string message, Exception? inner = null) : Exception(message, inner);
