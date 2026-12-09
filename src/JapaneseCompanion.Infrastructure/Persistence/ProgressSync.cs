using System.IO.Compression;
using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Core.Learning;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace JapaneseCompanion.Infrastructure.Persistence;

/// <summary>Изменение, которое иначе потерялось бы при объединении: слово удалено или оценка оспорена.</summary>
public class SyncMark
{
    public required string Key { get; set; }
    public bool On { get; set; }
    public DateTime At { get; set; }

    const string WordPrefix = "word:", TurnPrefix = "turn:", ScenePrefix = "scene:";
    public static string Scene(string id) => ScenePrefix + id;
    public string? SceneId => Key.StartsWith(ScenePrefix, StringComparison.Ordinal) ? Key[ScenePrefix.Length..] : null;
    public static string Word(string key) => WordPrefix + key;
    /// <summary>Номера реплик на устройствах разные, время ответа одно.</summary>
    public static string Turn(DateTime createdAt) => TurnPrefix + createdAt.Ticks;
    public string? WordKey => Key.StartsWith(WordPrefix, StringComparison.Ordinal) ? Key[WordPrefix.Length..] : null;
    public DateTime? TurnTime => Key.StartsWith(TurnPrefix, StringComparison.Ordinal) ? new DateTime(long.Parse(Key[TurnPrefix.Length..]), DateTimeKind.Utc) : null;

    public static void Put(AppDb db, string key, bool on, DateTime at) { if (db.Marks.Find(key) is { } m) (m.On, m.At) = (on, at); else db.Add(new SyncMark { Key = key, On = on, At = at }); }
}

/// <summary>Объединяет прогресс нескольких устройств. Занятия складываются, карточки и слова берутся самые свежие.</summary>
public class ProgressSync(AppDbFactory factory)
{
    readonly Lock gate = new();

    /// <summary>Прогресс одним сжатым файлом, без учебника, настроек и журнала запросов.</summary>
    /// <returns>null, если сохранять ещё нечего.</returns>
    public byte[]? Pack() => Temp(".pack", file =>
    {
        factory.CopyTo(file); if (ProgressBackup.Inspect(file).Answers == 0) return null;
        using (var db = new SqliteConnection($"Data Source={file};Pooling=False"))
        {
            db.Open(); using var c = db.CreateCommand();
            c.CommandText = "delete from fragment; delete from textbook_word; delete from textbook; delete from ai_call; delete from setting; vacuum"; c.ExecuteNonQuery();
        }
        using var to = new MemoryStream(); using (var zip = new GZipStream(to, CompressionLevel.Optimal)) using (var from = File.OpenRead(file)) from.CopyTo(zip);
        return to.ToArray();
    });

    /// <returns>Сколько занятий добавлено или продолжено.</returns>
    public int Merge(byte[] packed) => Temp(".merge", file =>
    {
        try { using var zip = new GZipStream(new MemoryStream(packed), CompressionMode.Decompress); using var to = File.Create(file); zip.CopyTo(to); }
        catch (InvalidDataException e) { throw new BackupException("Файл повреждён.", e); }
        ProgressBackup.Inspect(file); ProgressBackup.CheckVersion(factory, file);
        using var other = new AppDbFactory(file).CreateDbContext();
        try { other.Database.Migrate(); using var db = factory.CreateDbContext(); using var all = db.Database.BeginTransaction(); int n = Merge(other, db); all.Commit(); return n; }
        finally { SqliteConnection.ClearPool((SqliteConnection)other.Database.GetDbConnection()); }
    });

    static int Merge(AppDb from, AppDb to)
    {
        int changed = Sessions(from, to); var marks = to.Marks.ToDictionary(m => m.Key); var news = new List<SyncMark>();
        foreach (var m in from.Marks.AsNoTracking().ToList())
        {
            if (!marks.TryGetValue(m.Key, out var mine)) { to.Add(m); marks[m.Key] = m; }
            else if (m.At > mine.At) (mine.On, mine.At) = (m.On, m.At);
            else continue;
            news.Add(m);
        }
        DateTime Deleted(string key) => marks.TryGetValue(SyncMark.Word(key), out var m) ? m.At : DateTime.MinValue;

        var words = to.Words.ToDictionary(w => w.Key);
        foreach (var w in from.Words.AsNoTracking().ToList())
        {
            if (w.LastLookupAt <= Deleted(w.Key)) continue;
            if (!words.TryGetValue(w.Key, out var mine)) { w.Id = 0; to.Add(w); words[w.Key] = w; continue; }
            if (mine.FromAi && !w.FromAi) (mine.Ru, mine.FromAi) = (w.Ru, false);
            mine.Lookups = Math.Max(mine.Lookups, w.Lookups); if (w.AddedAt < mine.AddedAt) mine.AddedAt = w.AddedAt; if (w.LastLookupAt > mine.LastLookupAt) mine.LastLookupAt = w.LastLookupAt;
        }
        var cards = to.Cards.ToDictionary(c => c.Key);
        foreach (var c in from.Cards.AsNoTracking().ToList())
        {
            // Карточку без повторений оставляет только само слово.
            if ((c.LastAt ?? (words.TryGetValue(c.Key, out var w) ? w.LastLookupAt : DateTime.MinValue.AddTicks(1))) <= Deleted(c.Key)) continue;
            if (!cards.TryGetValue(c.Key, out var mine)) { to.Add(c); cards[c.Key] = c; }
            else if (c.LastAt is { } last && (mine.LastAt is null || last > mine.LastAt)) to.Entry(mine).CurrentValues.SetValues(c);
        }
        // Слово удалили на другом устройстве, и здесь после этого его не открывали.
        foreach (var m in news) if (m.WordKey is { } key)
        {
            bool kept = words.TryGetValue(key, out var w) && w.LastLookupAt > m.At; if (w is not null && !kept) to.Remove(w);
            if (!kept && cards.TryGetValue(key, out var c) && (c.LastAt is null || c.LastAt <= m.At)) to.Remove(c);
        }
        // Свои сцены: берём более позднюю правку, удалённая не возвращается.
        var scenes = to.CustomScenes.ToDictionary(s => s.Id);
        foreach (var s in from.CustomScenes.AsNoTracking().ToList())
        {
            if (marks.TryGetValue(SyncMark.Scene(s.Id), out var gone) && gone.At >= s.UpdatedAt) continue;
            if (!scenes.TryGetValue(s.Id, out var mine)) { to.Add(s); scenes[s.Id] = s; } else if (s.UpdatedAt > mine.UpdatedAt) to.Entry(mine).CurrentValues.SetValues(s);
        }
        foreach (var m in news) if (m.SceneId is { } id && scenes.TryGetValue(id, out var s) && s.UpdatedAt <= m.At) to.Remove(s);
        to.SaveChanges();
        foreach (var m in marks.Values) if (m.TurnTime is { } time) to.Turns.Where(t => t.CreatedAt == time && t.Role == TurnRole.Learner && t.Disputed != m.On).ExecuteUpdate(s => s.SetProperty(t => t.Disputed, m.On));
        return changed;
    }

    /// <summary>Занятие узнаём по времени начала. Если его продолжили на другом устройстве, берём более позднее. Идущие занятия не трогаем.</summary>
    static int Sessions(AppDb from, AppDb to)
    {
        static DateTime Last(Session s) => s.Turns.Count == 0 ? s.StartedAt : s.Turns.Max(t => t.CreatedAt);
        int changed = 0; long id = to.Turns.Max(t => (long?)t.Id) ?? 0; var known = to.Sessions.Include(s => s.Turns).ToLookup(s => (s.StartedAt, s.SceneId));
        foreach (var s in from.Sessions.AsNoTracking().Include(s => s.Turns).Where(s => s.Status != SessionStatus.Active).OrderBy(s => s.StartedAt).ToList())
        {
            var mine = known[(s.StartedAt, s.SceneId)].FirstOrDefault(); if (mine is not null && (mine.Status == SessionStatus.Active || Last(s) <= Last(mine))) continue;
            // Номера задаём сами: порядок реплик в программе идёт по ним.
            var turns = s.Turns.OrderBy(t => t.Id).ToList(); foreach (var t in turns) { t.Id = ++id; t.SessionId = mine?.Id ?? 0; }
            if (mine is null) { s.Id = 0; s.Turns = turns; to.Add(s); }
            else { (mine.LineId, mine.Plan, mine.Status, mine.EndedAt) = (s.LineId, s.Plan, s.Status, s.EndedAt); to.RemoveRange(mine.Turns); to.AddRange(turns); }
            changed++;
        }
        return changed;
    }

    T Temp<T>(string end, Func<string, T> use)
    {
        var file = factory.File + end;
        void Clean() { foreach (var f in new[] { file, file + "-wal", file + "-shm", file + "-journal" }) File.Delete(f); }
        lock (gate)
            try { Clean(); try { return use(file); } finally { Clean(); } }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new BackupException("Не получилось прочитать или записать файл. Проверьте, что на диске есть место.", e); }
            catch (Exception e) when (e is SqliteException or DbUpdateException) { throw new BackupException("Не получилось объединить прогресс: база занята или файл повреждён.", e); }
    }
}
