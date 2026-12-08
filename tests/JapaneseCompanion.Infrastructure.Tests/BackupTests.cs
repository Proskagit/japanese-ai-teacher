using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

public class BackupTests : IDisposable
{
    readonly Db db = new(); readonly ProgressBackup backup; readonly string outside = Directory.CreateTempSubdirectory("jc-out").FullName;
    string Copy => Path.Combine(outside, "a.jcbackup");
    public BackupTests() => backup = new(db.Factory);
    public void Dispose() { db.Dispose(); Directory.Delete(outside, true); }

    async Task Answer(string text)
    {
        var s = new Session { SceneId = "cafe", ProviderId = "fake", LineId = "a", StartedAt = DateTime.UtcNow }; await db.Store.AddSessionAsync(s);
        await db.Store.AddTurnAsync(new() { SessionId = s.Id, Role = TurnRole.Learner, Ja = text, Kana = text, CreatedAt = DateTime.UtcNow });
    }
    /// <summary>Новый запуск программы.</summary>
    AppDbFactory Launch() { SqliteConnection.ClearAllPools(); var f = new AppDbFactory(db.Factory.File); f.Initialize(); return f; }
    static List<string> Answers(AppDbFactory f) { using var c = f.CreateDbContext(); return [.. c.Turns.OrderBy(t => t.Id).Select(t => t.Kana)]; }

    [Fact]
    public async Task Export_and_restore_bring_progress_back()
    {
        await Answer("a"); backup.Export(Copy); Assert.Equal([Copy], Directory.GetFiles(outside)); await Answer("b"); new SettingStore(db.Factory).Save(AppDbFactory.FolderSetting, outside);
        var info = backup.Check(Copy); Assert.Equal((1, 2), (info.Answers, backup.Current().Answers)); Assert.InRange(DateTime.UtcNow - info.Last!.Value, TimeSpan.Zero, TimeSpan.FromMinutes(1));
        backup.Stage(Copy); Assert.Equal(["a", "b"], Answers(db.Factory));
        var f = Launch(); Assert.Equal(["a"], Answers(f)); Assert.Contains("восстановлен", f.Notice); Assert.Equal(outside, new SettingStore(f).Load()[AppDbFactory.FolderSetting]);
        // Прежний прогресс можно вернуть, повторный запуск ничего не меняет.
        Assert.Null(Launch().Notice); var before = Assert.Single(backup.Local(), c => c.Title.EndsWith("перед восстановлением")); backup.Stage(before.Path); Assert.Equal(["a", "b"], Answers(Launch()));
    }

    [Fact]
    public async Task Broken_database_is_replaced_by_last_good_copy()
    {
        await Answer("a"); Launch(); await Answer("b"); SqliteConnection.ClearAllPools();
        File.WriteAllText(Path.Combine(db.Factory.BackupDir, "companion-2030-01-01.db"), "испорченная копия"); File.WriteAllText(db.Factory.File, new string('x', 9000));
        var f = Launch(); Assert.Equal(["a"], Answers(f)); Assert.Contains("повреждён", f.Notice); Assert.Single(Directory.GetFiles(db.Factory.BackupDir, "broken-*.db"));
    }

    [Fact]
    public void Broken_database_without_copies_still_opens()
    {
        SqliteConnection.ClearAllPools(); File.WriteAllText(db.Factory.File, new string('x', 9000)); var f = Launch(); Assert.Empty(Answers(f)); Assert.Contains("копий на этом ПК нет", f.Notice);
    }

    [Fact]
    public async Task Interrupted_restore_is_finished()
    {
        await Answer("a"); backup.Export(Copy); await Answer("b"); backup.Stage(Copy); SqliteConnection.ClearAllPools(); foreach (var e in new[] { "", "-wal", "-shm" }) File.Delete(db.Factory.File + e);
        Assert.Equal(["a"], Answers(Launch()));
    }

    [Fact]
    public async Task Bad_files_are_refused()
    {
        await Answer("a"); File.WriteAllText(Copy, "не база"); Assert.Throws<BackupException>(() => backup.Stage(Copy)); Assert.Throws<BackupException>(() => backup.Stage(Copy + "1"));
        File.WriteAllText(Copy, ""); Assert.Throws<BackupException>(() => backup.Stage(Copy));
        File.Delete(Copy); backup.Export(Copy); using (var c = new SqliteConnection($"Data Source={Copy};Pooling=False")) { c.Open(); var q = c.CreateCommand(); q.CommandText = "insert into __EFMigrationsHistory values ('2099_New', '10')"; q.ExecuteNonQuery(); }
        Assert.Contains("новой версией", Assert.Throws<BackupException>(() => backup.Stage(Copy)).Message);
        Assert.Throws<BackupException>(() => backup.Export(db.Factory.File)); Assert.False(File.Exists(db.Factory.Staged)); Assert.Equal(["a"], Answers(Launch()));
    }

    [Fact]
    public async Task Folder_keeps_last_copies_and_ignores_empty_progress()
    {
        Assert.False(backup.CopyToFolder(outside)); Assert.Empty(Directory.GetFiles(outside)); await Answer("a"); File.WriteAllText(Path.Combine(outside, "чужой.txt"), "");
        for (int i = 1; i <= 20; i++) { var f = Path.Combine(outside, $"JapaneseCompanion-{Environment.MachineName}-2020-01-{i:00}.jcbackup"); File.WriteAllText(f, ""); File.SetLastWriteTimeUtc(f, new(2020, 1, i, 0, 0, 0, DateTimeKind.Utc)); }
        Assert.True(backup.CopyToFolder(outside)); Assert.Equal(AppDbFactory.KeepDaily + 1, Directory.GetFiles(outside).Length); Assert.Equal(1, backup.Check(Directory.GetFiles(outside, "*.jcbackup").MaxBy(File.GetLastWriteTimeUtc)!).Answers);
        Assert.Throws<BackupException>(() => backup.CopyToFolder(Path.Combine(outside, "нет")));
    }
}
