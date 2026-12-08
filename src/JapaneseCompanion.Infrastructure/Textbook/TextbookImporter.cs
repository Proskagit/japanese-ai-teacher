using System.Security.Cryptography;
using System.Text.RegularExpressions;
using JapaneseCompanion.Core.Japanese;
using JapaneseCompanion.Core.Speech;
using JapaneseCompanion.Core.Textbook;

namespace JapaneseCompanion.Infrastructure.Textbook;

public class TextbookImporter(ITextbookStore store, IPageOcr ocr, IKanaReader kana, TimeProvider time)
{
    /// <returns>false, если этот файл уже импортирован.</returns>
    public Task<bool> ImportAsync(string path, IProgress<string> progress, CancellationToken ct) => Task.Run(async () =>
    {
        progress.Report("Открываю PDF…");
        string hash; try { await using var s = File.OpenRead(path); hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(s, ct)); } catch (IOException e) { throw new TextbookException("Не удалось прочитать файл.", e); }
        if (await store.CurrentAsync() is { } old && old.Hash == hash) { if (old.Path != path) await store.MoveAsync(old, path); return false; }

        var temp = Directory.CreateTempSubdirectory("jc-textbook").FullName;
        try
        {
            var pages = new List<OcrPage>(); int scans = 0, total;
            using (var pdf = PdfFile.Open(path))
            {
                total = pdf.NumberOfPages;
                foreach (var page in pdf.GetPages())
                {
                    ct.ThrowIfCancellationRequested();
                    if (PdfFile.Text(page) is { } text) pages.Add(text);
                    else if (PdfFile.Image(page) is { } image) { await File.WriteAllBytesAsync(Path.Combine(temp, $"{page.Number:0000}{image.Extension}"), image.Bytes, ct); scans++; }
                    if (page.Number % 20 == 0) progress.Report($"Читаю страницы: {page.Number} из {total}");
                }
            }
            if (scans > 0) pages.AddRange(await ocr.ReadAsync(temp, new Counter(n => progress.Report($"Распознаю скан: {n} из {scans}")), ct));
            progress.Report("Разбираю уроки…");
            var book = TextbookParser.Parse(pages, PageNumbers.For(hash));
            if (book.Fragments.Count == 0) throw new TextbookException("Уроки не найдены. Сейчас поддерживается основной том Minna no Nihongo.");
            foreach (var f in book.Fragments) f.Key = SearchKey(f.Text, kana);
            await store.ReplaceAsync(new() { Title = Path.GetFileNameWithoutExtension(path), Path = path, Hash = hash, Pages = total, ImportedAt = time.GetUtcNow().UtcDateTime }, book);
            return true;
        }
        finally { try { Directory.Delete(temp, true); } catch (IOException) { } }
    }, ct);

    /// <summary>Номер пункта убираем: рядом с числом кандзи получают другое чтение.</summary>
    public static string SearchKey(string text, IKanaReader kana) => KanaText.Key(text) + "|" + string.Concat(text.Split('\n').Select(l => KanaText.Key(kana.Read(Regex.Replace(l, @"^\s*\d{1,2}\s*[.．)）]", "")))));

    class Counter(Action<int> act) : IProgress<int> { public void Report(int value) => act(value); }
}
