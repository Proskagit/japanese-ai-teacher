using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using JapaneseCompanion.Core.Japanese;
using JapaneseCompanion.Core.Speech;
using JapaneseCompanion.Core.Textbook;

namespace JapaneseCompanion.Infrastructure.Textbook;

/// <param name="cache">Папка для распознанных строк. С ней повторный импорт той же книги только разбирает её заново, без долгого распознавания.</param>
public class TextbookImporter(ITextbookStore store, IPageOcr ocr, IKanaReader kana, TimeProvider time, string? cache = null)
{
    /// <returns>false, если эта книга уже была импортирована и разобрана заново по сохранённым строкам.</returns>
    public Task<bool> ImportAsync(string path, IProgress<string> progress, CancellationToken ct) => Task.Run(async () =>
    {
        progress.Report("Открываю PDF…");
        string hash; try { await using var s = File.OpenRead(path); hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(s, ct)); } catch (IOException e) { throw new TextbookException("Не удалось прочитать файл.", e); }
        var saved = cache is null ? null : Path.Combine(cache, $"ocr-{hash}.json");
        if (await store.CurrentAsync() is { } old && old.Hash == hash)
        {
            if (old.Path != path) await store.MoveAsync(old, path);
            // Разбор улучшился: строки распознавания те же, правки ученика переносятся.
            if (saved is not null && File.Exists(saved))
            {
                progress.Report("Разбираю уроки заново…");
                var pages = JsonSerializer.Deserialize<List<OcrPage>>(await File.ReadAllTextAsync(saved, ct)) ?? [];
                await SaveAsync(pages, path, hash, old.Pages);
                return false;
            }
        }

        var temp = Directory.CreateTempSubdirectory("jc-textbook").FullName;
        try
        {
            var pages = new List<OcrPage>(); int total; var front = Directory.CreateDirectory(Path.Combine(temp, "front")).FullName; var rest = Directory.CreateDirectory(Path.Combine(temp, "rest")).FullName;
            using (var pdf = PdfFile.Open(path))
            {
                total = pdf.NumberOfPages;
                foreach (var page in pdf.GetPages())
                {
                    ct.ThrowIfCancellationRequested();
                    if (PdfFile.Text(page) is { } text) pages.Add(text);
                    else if (PdfFile.Image(page) is { } image) await File.WriteAllBytesAsync(Path.Combine(page.Number <= TextbookEdition.FrontPages ? front : rest, $"{page.Number:0000}{image.Extension}"), image.Bytes, ct);
                    if (page.Number % 20 == 0) progress.Report($"Читаю страницы: {page.Number} из {total}");
                }
            }
            int first = Directory.GetFiles(front).Length, scans = first + Directory.GetFiles(rest).Length;
            // Титульный лист сверяем до долгого распознавания всей книги.
            if (first > 0) { progress.Report("Проверяю титульный лист…"); pages.AddRange(await ocr.ReadAsync(front, new Counter(_ => { }), ct)); }
            var title = TextbookEdition.Title(pages);
            if (title.Title == false) throw new TextbookException($"{title.Reason} Подходит только {TextbookEdition.Book}.");
            if (scans > first) pages.AddRange(await ocr.ReadAsync(rest, new Counter(n => progress.Report($"Распознаю скан: {first + n} из {scans}")), ct));
            if (title.Title == null && TextbookEdition.Lessons(pages) is { Title: false } lessons)
                throw new TextbookException($"Титульного листа в файле нет, а по урокам книга не подходит. {lessons.Reason} Подходит только {TextbookEdition.Book}.");
            progress.Report("Разбираю уроки…");
            await SaveAsync(pages, path, hash, total);
            if (saved is not null)
            {
                // Строки распознавания — копия текста книги ученика, они остаются на его компьютере рядом с прогрессом.
                Directory.CreateDirectory(cache!);
                foreach (var other in Directory.GetFiles(cache!, "ocr-*.json")) File.Delete(other);
                await File.WriteAllTextAsync(saved, JsonSerializer.Serialize(pages), ct);
            }
            return true;
        }
        finally { try { Directory.Delete(temp, true); } catch (IOException) { } }
    }, ct);

    async Task SaveAsync(IReadOnlyList<OcrPage> pages, string path, string hash, int total)
    {
        var book = TextbookParser.Parse(pages, PageNumbers.For(hash));
        if (book.Fragments.Count == 0) throw new TextbookException($"Уроки не найдены. Подходит только {TextbookEdition.Book}.");
        foreach (var f in book.Fragments) f.Key = SearchKey(f.Text, kana);
        await store.ReplaceAsync(new() { Title = Path.GetFileNameWithoutExtension(path), Path = path, Hash = hash, Pages = total, ImportedAt = time.GetUtcNow().UtcDateTime }, book);
    }

    /// <summary>Номер пункта убираем: рядом с числом кандзи получают другое чтение.</summary>
    public static string SearchKey(string text, IKanaReader kana) => KanaText.Key(text) + "|" + string.Concat(text.Split('\n').Select(l => KanaText.Key(kana.Read(Regex.Replace(l, @"^\s*\d{1,2}\s*[.．)）]", "")))));

    class Counter(Action<int> act) : IProgress<int> { public void Report(int value) => act(value); }
}
