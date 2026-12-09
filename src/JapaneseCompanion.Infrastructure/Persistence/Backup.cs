using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace JapaneseCompanion.Infrastructure.Persistence;

public class BackupException(string message, Exception? inner = null) : Exception(message, inner);
/// <param name="Answers">Сколько фраз сказал ученик.</param>
/// <param name="Last">Когда была последняя, UTC.</param>
public record ProgressInfo(int Answers, DateTime? Last);
public record LocalCopy(string Path, DateTime Time, string Title);

/// <summary>Копии прогресса: в файл, во вторую папку и обратно. Вход в ChatGPT лежит отдельно и в копии не попадает.</summary>
public class ProgressBackup(AppDbFactory factory)
{
    public const string Extension = ".jcbackup";
    readonly Lock gate = new();

    public string? Notice => factory.Notice;
    public ProgressInfo Current() => Inspect(factory.File);

    public IReadOnlyList<LocalCopy> Local() => !Directory.Exists(factory.BackupDir) ? [] :
        [.. Directory.GetFiles(factory.BackupDir, "companion-*.db").Select(f => new LocalCopy(f, File.GetLastWriteTime(f), Title(f))).OrderByDescending(c => c.Time)];
    static string Title(string file) => $"{File.GetLastWriteTime(file):dd.MM.yyyy HH:mm}" + (file.EndsWith("-migration.db") ? ", перед обновлением программы" : file.EndsWith("-restore.db") ? ", перед восстановлением" : "");

    /// <summary>Сначала готовая копия, затем замена: оборванная запись не испортит прежний файл.</summary>
    public void Export(string target) => Guard(() =>
    {
        if (Path.GetFullPath(target).Equals(Path.GetFullPath(factory.File), StringComparison.OrdinalIgnoreCase)) throw new BackupException("Это рабочий файл программы. Выберите другое имя.");
        string local = factory.File + ".export", part = target + ".part";
        lock (gate)
            try { File.Delete(local); factory.CopyTo(local); File.Copy(local, part, true); File.Move(part, target, true); }
            finally { File.Delete(local); if (File.Exists(part)) File.Delete(part); }
    });

    /// <returns>false, если сохранять ещё нечего: пустой прогресс не должен вытеснять настоящий.</returns>
    public bool CopyToFolder(string folder)
    {
        if (!Directory.Exists(folder)) throw new BackupException($"Папка для второй копии недоступна: {folder}");
        if (Current().Answers == 0) return false;
        var name = $"JapaneseAITeacher-{Environment.MachineName}-"; Export(Path.Combine(folder, $"{name}{DateTime.Now:yyyy-MM-dd}{Extension}"));
        Guard(() => AppDbFactory.Trim(Directory.GetFiles(folder, $"{name}????-??-??{Extension}"), AppDbFactory.KeepDaily)); return true;
    }

    /// <summary>Проверяет копию, не меняя её и текущий прогресс.</summary>
    public ProgressInfo Check(string source) => WithCopy(source, _ => { });

    /// <summary>Готовит восстановление. Базу подменит <see cref="AppDbFactory.Initialize"/> при следующем запуске, когда она никем не занята.</summary>
    public void Stage(string source) => WithCopy(source, copy => File.Move(copy, factory.Staged, true));

    ProgressInfo WithCopy(string source, Action<string> use)
    {
        ProgressInfo? info = null; var copy = factory.File + ".import";
        Guard(() =>
        {
            lock (gate)
                try
                {
                    File.Copy(source, copy, true); info = Inspect(copy); CheckVersion(factory, copy);
                    use(copy);
                }
                finally { File.Delete(copy); }
        });
        return info!;
    }

    internal static void CheckVersion(AppDbFactory factory, string file)
    {
        using var db = factory.CreateDbContext(); var known = db.Database.GetMigrations().ToHashSet();
        if (Rows(file, "select MigrationId from __EFMigrationsHistory").Any(m => !known.Contains(m))) throw new BackupException("Копия сделана более новой версией программы. Обновите программу.");
    }

    static void Guard(Action act)
    {
        try { act(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new BackupException("Не получилось прочитать или записать файл. Проверьте, что диск доступен и на нём есть место.", e); }
        catch (SqliteException e) { throw new BackupException("Не получилось сделать копию: база занята или файл повреждён.", e); }
    }

    static List<string> Rows(string file, string sql)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()); db.Open();
        using var command = db.CreateCommand(); command.CommandText = sql; using var r = command.ExecuteReader();
        var rows = new List<string>(); while (r.Read()) rows.Add(r.IsDBNull(0) ? "" : r.GetString(0)); return rows;
    }

    /// <exception cref="BackupException">Файл повреждён или это не база программы.</exception>
    public static ProgressInfo Inspect(string file)
    {
        try
        {
            if (Rows(file, "PRAGMA quick_check") is not ["ok"]) throw new BackupException("Файл повреждён.");
            if (Rows(file, "select name from sqlite_master where type = 'table' and name in ('session', 'turn', 'setting', '__EFMigrationsHistory')").Count != 4) throw new BackupException("Это не копия прогресса Japanese AI Teacher.");
            var last = Rows(file, "select max(CreatedAt) from turn where Role = 'Learner'")[0];
            return new(int.Parse(Rows(file, "select cast(count(*) as text) from turn where Role = 'Learner'")[0]), last == "" ? null : DateTime.Parse(last, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal));
        }
        // 11 и 26: файл повреждён или это не SQLite. Остальное (занят, нет доступа) повреждением не считаем.
        catch (SqliteException e) when (e.SqliteErrorCode is 11 or 26) { throw new BackupException("Файл повреждён или это не копия прогресса.", e); }
    }
}
