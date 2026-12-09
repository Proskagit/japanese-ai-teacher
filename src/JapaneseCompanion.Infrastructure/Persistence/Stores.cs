using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Core.Japanese;
using JapaneseCompanion.Core.Learning;
using Microsoft.EntityFrameworkCore;

namespace JapaneseCompanion.Infrastructure.Persistence;

public class DialogueStore(AppDbFactory factory) : IDialogueStore
{
    static IQueryable<Session> Full(AppDb db) => db.Sessions.AsNoTracking().Include(s => s.Turns.OrderBy(t => t.Id));

    async Task Write(Action<AppDb> change) { await using var db = factory.CreateDbContext(); change(db); await db.SaveChangesAsync(); }

    // Сам объект занятия не отслеживаем: иначе EF добавит реплики в его список второй раз.
    static void Copy(AppDb db, Session session) => db.Entry(db.Sessions.Single(s => s.Id == session.Id)).CurrentValues.SetValues(session);

    public Task AddSessionAsync(Session session) => Write(db => db.Add(session));
    public Task AddTurnAsync(Turn turn) => Write(db => db.Add(turn));
    public Task AddCallAsync(AiCall call) => Write(db => db.Add(call));
    public Task DeleteTurnAsync(Turn turn) => Write(db => db.Entry(turn).State = EntityState.Deleted);
    public Task UpdateSessionAsync(Session session) => Write(db => Copy(db, session));
    public Task AdvanceAsync(Session session, Turn reply) => Write(db => { Copy(db, session); db.Entry(reply).State = EntityState.Added; });
    public Task SaveReplyAsync(Session session, Turn learner, Turn reply) => Write(db =>
    {
        Copy(db, session); db.Entry(learner).State = EntityState.Modified; db.Entry(reply).State = EntityState.Added;
    });

    public Task RewindAsync(Session session, Turn learner, Turn reply) => Write(db => { Copy(db, session); db.Entry(learner).State = EntityState.Modified; db.Entry(reply).State = EntityState.Deleted; });

    public async Task<Session?> FindActiveAsync() { await using var db = factory.CreateDbContext(); return await Full(db).OrderByDescending(s => s.Id).FirstOrDefaultAsync(s => s.Status == SessionStatus.Active); }
    public async Task<Session?> GetAsync(long id) { await using var db = factory.CreateDbContext(); return await Full(db).FirstOrDefaultAsync(s => s.Id == id); }
    /// <summary>Занятия, где ученик сказал хотя бы одну фразу.</summary>
    public async Task<IReadOnlyList<Session>> RecentAsync(int count) { await using var db = factory.CreateDbContext(); return await Full(db).Where(s => s.Turns.Any(t => t.Role == TurnRole.Learner)).OrderByDescending(s => s.StartedAt).Take(count).ToListAsync(); }
    public async Task<int> CountCloudCallsAsync(DateTime sinceUtc) { await using var db = factory.CreateDbContext(); return await db.AiCalls.CountAsync(c => c.IsCloud && c.CreatedAt >= sinceUtc); }
}

public class MemoryStore(AppDbFactory factory) : IMemoryStore
{
    public async Task<IReadOnlyList<(string Scene, Turn Turn)>> LearnerTurnsAsync()
    {
        await using var db = factory.CreateDbContext();
        var rows = await db.Sessions.AsNoTracking().SelectMany(s => s.Turns.Where(t => t.Role == TurnRole.Learner && t.Status == TurnStatus.Done), (s, t) => new { s.SceneId, Turn = t }).OrderBy(x => x.Turn.CreatedAt).ThenBy(x => x.Turn.Id).ToListAsync();
        return [.. rows.Select(r => (r.SceneId, r.Turn))];
    }

    public async Task SetDisputedAsync(Turn turn, bool disputed)
    {
        await using var db = factory.CreateDbContext(); await using var all = await db.Database.BeginTransactionAsync();
        await db.Turns.Where(t => t.Id == turn.Id).ExecuteUpdateAsync(s => s.SetProperty(t => t.Disputed, disputed));
        SyncMark.Put(db, SyncMark.Turn(turn.CreatedAt), disputed, DateTime.UtcNow); await db.SaveChangesAsync(); await all.CommitAsync();
        turn.Disputed = disputed;
    }

    public async Task SaveWordAsync(string word, string ru, bool fromAi, DateTime now)
    {
        await using var db = factory.CreateDbContext(); var key = KanaText.Key(word);
        if (await db.Words.SingleOrDefaultAsync(w => w.Key == key) is not { } saved) db.Add(saved = new() { Key = key, Word = word, Ru = ru, FromAi = fromAi, AddedAt = now });
        // Перевод из словарика надёжнее перевода AI.
        else if (saved.FromAi) (saved.Ru, saved.FromAi) = (ru, fromAi);
        saved.Lookups++; saved.LastLookupAt = now;
        await db.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<SavedWord>> WordsAsync() { await using var db = factory.CreateDbContext(); return await db.Words.AsNoTracking().OrderByDescending(w => w.LastLookupAt).ToListAsync(); }
    public async Task DeleteWordAsync(long id)
    {
        await using var db = factory.CreateDbContext(); await using var all = await db.Database.BeginTransactionAsync();
        if (await db.Words.Where(w => w.Id == id).Select(w => w.Key).FirstOrDefaultAsync() is not { } key) return;
        SyncMark.Put(db, SyncMark.Word(key), true, DateTime.UtcNow); await db.SaveChangesAsync();
        await db.Cards.Where(c => db.Words.Any(w => w.Id == id && w.Key == c.Key)).ExecuteDeleteAsync(); await db.Words.Where(w => w.Id == id).ExecuteDeleteAsync(); await all.CommitAsync();
    }
}

public class ReviewStore(AppDbFactory factory) : IReviewStore
{
    public async Task<IReadOnlyList<ReviewCard>> DueAsync(DateTime until) { await using var db = factory.CreateDbContext(); return await db.Cards.AsNoTracking().Where(c => c.Due < until).OrderBy(c => c.Due).ToListAsync(); }
    public async Task<ReviewCard?> FindAsync(string key) { await using var db = factory.CreateDbContext(); return await db.Cards.AsNoTracking().FirstOrDefaultAsync(c => c.Key == key); }
    public async Task<HashSet<string>> KeysAsync() { await using var db = factory.CreateDbContext(); return [.. await db.Cards.Select(c => c.Key).ToListAsync()]; }
    public async Task SaveAsync(ReviewCard card)
    {
        await using var db = factory.CreateDbContext(); bool exists = await db.Cards.AnyAsync(c => c.Key == card.Key);
        db.Entry(card).State = exists ? EntityState.Modified : EntityState.Added; await db.SaveChangesAsync();
    }
}

public class SettingStore(AppDbFactory factory)
{
    public Dictionary<string, string> Load() { using var db = factory.CreateDbContext(); return db.Settings.AsNoTracking().ToDictionary(s => s.Key, s => s.Value); }

    public void Save(string key, string value)
    {
        using var db = factory.CreateDbContext();
        if (db.Settings.Find(key) is { } s) s.Value = value; else db.Add(new Setting { Key = key, Value = value });
        db.SaveChanges();
    }
}

public class CustomSceneStore(AppDbFactory factory, TimeProvider time) : ICustomSceneStore
{
    public async Task<IReadOnlyList<CustomScene>> ListAsync() { await using var db = factory.CreateDbContext(); return await db.CustomScenes.AsNoTracking().OrderBy(s => s.Title).ToListAsync(); }

    public async Task SaveAsync(CustomScene scene)
    {
        await using var db = factory.CreateDbContext(); scene.UpdatedAt = time.GetUtcNow().UtcDateTime;
        db.Entry(scene).State = await db.CustomScenes.AnyAsync(s => s.Id == scene.Id) ? EntityState.Modified : EntityState.Added; await db.SaveChangesAsync();
    }

    /// <summary>Занятия по сцене остаются в истории.</summary>
    public async Task DeleteAsync(string id)
    {
        await using var db = factory.CreateDbContext(); await using var all = await db.Database.BeginTransactionAsync();
        SyncMark.Put(db, SyncMark.Scene(id), true, time.GetUtcNow().UtcDateTime); await db.SaveChangesAsync();
        await db.CustomScenes.Where(s => s.Id == id).ExecuteDeleteAsync(); await all.CommitAsync();
    }
}
