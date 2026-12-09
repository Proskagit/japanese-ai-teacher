using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Core.Learning;
using JapaneseCompanion.Core.Textbook;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace JapaneseCompanion.Infrastructure.Persistence;

public class Setting { public required string Key { get; set; } public required string Value { get; set; } }

public class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<Turn> Turns => Set<Turn>();
    public DbSet<AiCall> AiCalls => Set<AiCall>();
    public DbSet<SavedWord> Words => Set<SavedWord>();
    public DbSet<TextbookFile> Textbooks => Set<TextbookFile>();
    public DbSet<Fragment> Fragments => Set<Fragment>();
    public DbSet<TextbookWord> TextbookWords => Set<TextbookWord>();
    public DbSet<ReviewCard> Cards => Set<ReviewCard>();
    public DbSet<CustomScene> CustomScenes => Set<CustomScene>();
    public DbSet<SyncMark> Marks => Set<SyncMark>();
    public DbSet<Setting> Settings => Set<Setting>();

    protected override void ConfigureConventions(ModelConfigurationBuilder c)
    {
        c.Properties<SessionStatus>().HaveConversion<string>();
        c.Properties<TurnRole>().HaveConversion<string>();
        c.Properties<TurnStatus>().HaveConversion<string>();
        c.Properties<FragmentStatus>().HaveConversion<string>();
        c.Properties<Core.Speech.Gender>().HaveConversion<string>();
        c.Properties<DateTime>().HaveConversion<UtcConverter>();
    }

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<Session>(e => { e.ToTable("session"); e.HasMany(s => s.Turns).WithOne().HasForeignKey(t => t.SessionId); e.HasIndex(s => s.Status); });
        m.Entity<Turn>().ToTable("turn");
        m.Entity<AiCall>(e => { e.ToTable("ai_call"); e.HasOne<Session>().WithMany().HasForeignKey(c => c.SessionId); e.HasIndex(c => c.CreatedAt); });
        m.Entity<SavedWord>(e => { e.ToTable("word"); e.HasIndex(w => w.Key).IsUnique(); });
        m.Entity<ReviewCard>(e => { e.ToTable("review_card"); e.HasKey(c => c.Key); e.HasIndex(c => c.Due); });
        m.Entity<TextbookFile>().ToTable("textbook");
        m.Entity<Fragment>(e => { e.ToTable("fragment"); e.HasOne<TextbookFile>().WithMany().HasForeignKey(f => f.TextbookId); e.HasIndex(f => f.Lesson); e.Ignore(f => f.Page); e.Ignore(f => f.Reference); });
        m.Entity<TextbookWord>(e => { e.ToTable("textbook_word"); e.HasOne<TextbookFile>().WithMany().HasForeignKey(w => w.TextbookId); e.HasIndex(w => w.Lesson); });
        m.Entity<CustomScene>(e => { e.ToTable("custom_scene"); e.HasKey(s => s.Id); });
        m.Entity<SyncMark>(e => { e.ToTable("sync_mark"); e.HasKey(s => s.Key); e.Ignore(s => s.WordKey); e.Ignore(s => s.TurnTime); e.Ignore(s => s.SceneId); });
        m.Entity<Setting>(e => { e.ToTable("setting"); e.HasKey(s => s.Key); });
    }

    class UtcConverter() : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime, DateTime>(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}

public class AppDbFactory(string file) : IDbContextFactory<AppDb>
{
    public const int KeepDaily = 14, KeepOther = 6;
    public const string FolderSetting = "backup-folder";
    public string File { get; } = file;
    public string BackupDir => Path.Combine(Path.GetDirectoryName(File)!, "backups");
    /// <summary>Проверенная копия, которая заменит базу при запуске.</summary>
    public string Staged => File + ".restore";
    /// <summary>Что ученику нужно знать о базе после запуска.</summary>
    public string? Notice { get; private set; }

    public AppDb CreateDbContext() => new(new DbContextOptionsBuilder<AppDb>().UseSqlite(new SqliteConnectionStringBuilder { DataSource = File, ForeignKeys = true }.ToString()).Options);

    /// <summary>Проверка базы, копия раз в день и перед каждой заменой, затем миграция.</summary>
    public void Initialize()
    {
        Directory.CreateDirectory(BackupDir);
        if (System.IO.File.Exists(File))
        {
            if (!Healthy(File)) Recover();
            else if (System.IO.File.Exists(Staged)) Restore();
            else { bool migrating; using (var db = CreateDbContext()) migrating = db.Database.GetPendingMigrations().Any(); Backup(migrating ? "migration" : null); }
        }
        // Базы нет, но копия подготовлена: замена оборвалась на середине.
        else if (System.IO.File.Exists(Staged)) Replace(Staged);
        using (var db = CreateDbContext()) { db.Database.Migrate(); db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL"); }
    }

    static bool Healthy(string file) { try { ProgressBackup.Inspect(file); return true; } catch (BackupException) { return false; } }

    void Restore()
    {
        string? Folder() { using var db = CreateDbContext(); return db.Settings.Find(FolderSetting)?.Value; }
        Backup("restore"); var folder = Folder(); Replace(Staged);
        using (var db = CreateDbContext()) db.Database.Migrate();
        // Папка второй копии относится к этому ПК, а не к прогрессу.
        if (folder != Folder()) new SettingStore(this).Save(FolderSetting, folder ?? "");
        Notice = "Прогресс восстановлен из копии. Прежний сохранён в списке копий.";
    }

    /// <summary>База повреждена: откладываем её и берём подготовленную копию или самую свежую исправную.</summary>
    void Recover()
    {
        SqliteConnection.ClearAllPools(); var broken = Path.Combine(BackupDir, $"broken-{DateTime.Now:yyyy-MM-dd-HHmmss}.db");
        foreach (var end in new[] { "-wal", "-shm", "" }) if (System.IO.File.Exists(File + end)) System.IO.File.Move(File + end, broken + end, true);
        bool staged = System.IO.File.Exists(Staged); var source = staged ? Staged : Directory.GetFiles(BackupDir, "companion-*.db").OrderByDescending(System.IO.File.GetLastWriteTimeUtc).FirstOrDefault(Healthy);
        if (source is null) { Notice = "Файл с прогрессом повреждён, а исправных копий на этом ПК нет. Если у вас есть сохранённая копия, откройте «Настройки» и восстановите её."; return; }
        var time = System.IO.File.GetLastWriteTime(source); if (!staged) System.IO.File.Copy(source, Staged); Replace(Staged);
        Notice = staged ? "Прогресс восстановлен из копии." : $"Файл с прогрессом был повреждён. Восстановлена копия от {time:dd.MM.yyyy HH:mm}, более поздние занятия могли пропасть.";
    }

    void Replace(string source)
    {
        SqliteConnection.ClearAllPools();
        // Журнал старой базы не должен достаться новой.
        foreach (var end in new[] { "-wal", "-shm" }) System.IO.File.Delete(File + end);
        System.IO.File.Move(source, File, true);
    }

    void Backup(string? reason)
    {
        var target = Path.Combine(BackupDir, reason is null ? $"companion-{DateTime.Now:yyyy-MM-dd}.db" : $"companion-{DateTime.Now:yyyy-MM-dd-HHmmss}-{reason}.db");
        if (System.IO.File.Exists(target)) return;
        var part = Path.Combine(BackupDir, "part.tmp"); System.IO.File.Delete(part); CopyTo(part); System.IO.File.Move(part, target);
        var daily = Directory.GetFiles(BackupDir, "companion-????-??-??.db"); Trim(daily, KeepDaily); Trim(Directory.GetFiles(BackupDir, "companion-*.db").Except(daily), KeepOther);
    }

    /// <summary>Целая копия базы одним файлом, даже пока программа работает.</summary>
    public void CopyTo(string target)
    {
        using var from = new SqliteConnection($"Data Source={File};Pooling=False"); from.Open();
        using var to = new SqliteConnection($"Data Source={target};Pooling=False"); to.Open();
        // У копирования нет ожидания занятой базы: другое соединение могло на миг её заблокировать.
        for (int i = 0; ; i++)
            try { from.BackupDatabase(to); break; }
            catch (SqliteException e) when (e.SqliteErrorCode is 5 or 6 && i < 50) { Thread.Sleep(100); }
        using var command = to.CreateCommand(); command.CommandText = "PRAGMA journal_mode=DELETE"; command.ExecuteNonQuery();
    }

    public static void Trim(IEnumerable<string> files, int keep) { foreach (var old in files.OrderByDescending(System.IO.File.GetLastWriteTimeUtc).Skip(keep)) System.IO.File.Delete(old); }
}

/// <summary>Только для команды dotnet ef migrations.</summary>
public class DesignFactory : IDesignTimeDbContextFactory<AppDb> { public AppDb CreateDbContext(string[] args) => new AppDbFactory("design.db").CreateDbContext(); }
