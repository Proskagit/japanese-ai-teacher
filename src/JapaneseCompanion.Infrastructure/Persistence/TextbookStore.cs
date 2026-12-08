using JapaneseCompanion.Core.Japanese;
using JapaneseCompanion.Core.Speech;
using JapaneseCompanion.Core.Textbook;
using JapaneseCompanion.Infrastructure.Textbook;
using Microsoft.EntityFrameworkCore;

namespace JapaneseCompanion.Infrastructure.Persistence;

public class TextbookStore(AppDbFactory factory, IKanaReader kana) : ITextbookStore
{
    public async Task<TextbookFile?> CurrentAsync() { await using var db = factory.CreateDbContext(); return await db.Textbooks.AsNoTracking().OrderByDescending(t => t.Id).FirstOrDefaultAsync(); }

    public async Task ReplaceAsync(TextbookFile file, ParsedBook book)
    {
        await using var db = factory.CreateDbContext(); await using var tx = await db.Database.BeginTransactionAsync();
        var edited = (await db.Fragments.AsNoTracking().Where(f => f.Status == FragmentStatus.Checked).ToListAsync()).GroupBy(f => (f.PrintedPage ?? f.PdfPage, f.Original)).ToDictionary(g => g.Key, g => g.First());
        foreach (var f in book.Fragments) if (edited.TryGetValue((f.PrintedPage ?? f.PdfPage, f.Original), out var e)) (f.Text, f.Key, f.Status) = (e.Text, e.Key, e.Status);
        await db.Fragments.ExecuteDeleteAsync(); await db.TextbookWords.ExecuteDeleteAsync(); await db.Textbooks.ExecuteDeleteAsync();
        db.Add(file); await db.SaveChangesAsync();
        foreach (var f in book.Fragments) f.TextbookId = file.Id;
        foreach (var w in book.Words) w.TextbookId = file.Id;
        db.AddRange(book.Fragments); db.AddRange(book.Words); await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    public async Task MoveAsync(TextbookFile file, string path) { await using var db = factory.CreateDbContext(); await db.Textbooks.Where(t => t.Id == file.Id).ExecuteUpdateAsync(s => s.SetProperty(t => t.Path, path)); }

    /// <summary>На одну книгу хватает обычного поиска подстроки: в ней около двух тысяч фрагментов.</summary>
    public async Task<IReadOnlyList<Fragment>> FragmentsAsync(int? lesson, string? query)
    {
        await using var db = factory.CreateDbContext(); var q = db.Fragments.AsNoTracking();
        if (lesson is { } n) q = q.Where(f => f.Lesson == n);
        if (!string.IsNullOrWhiteSpace(query)) { var key = KanaText.Key(query); if (key.Length == 0) return []; q = q.Where(f => f.Key.Contains(key)); }
        return await q.OrderBy(f => f.Id).Take(300).ToListAsync();
    }

    public async Task<IReadOnlyList<TextbookWord>> WordsAsync(int lesson) { await using var db = factory.CreateDbContext(); return await db.TextbookWords.AsNoTracking().Where(w => w.Lesson == lesson).OrderBy(w => w.Id).ToListAsync(); }

    public async Task SaveTextAsync(Fragment f, string text)
    {
        (f.Text, f.Key, f.Status) = (text, TextbookImporter.SearchKey(text, kana), FragmentStatus.Checked);
        await using var db = factory.CreateDbContext();
        await db.Fragments.Where(x => x.Id == f.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Text, f.Text).SetProperty(x => x.Key, f.Key).SetProperty(x => x.Status, f.Status));
    }
}
