using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JapaneseCompanion.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;

namespace JapaneseCompanion.Desktop.ViewModels;

public partial class BackupViewModel(ProgressBackup backup, AppSettings settings, ILogger<BackupViewModel> log) : ObservableObject
{
    string? chosen;

    public string? Notice => backup.Notice;
    public ObservableCollection<LocalCopy> Copies { get; } = [];
    [ObservableProperty] public partial LocalCopy? Copy { get; set; }
    [ObservableProperty] public partial string? Message { get; set; }
    /// <summary>Что будет при восстановлении. Пока не пусто, ждём подтверждения.</summary>
    [ObservableProperty] public partial string? Question { get; set; }
    public string? Folder => settings.BackupFolder;
    public string FolderText => Folder ?? "не выбрана";
    /// <summary>Копия готова, программу нужно перезапустить.</summary>
    public event Action? RestartNeeded;

    public void Refresh() { Copies.Clear(); foreach (var c in backup.Local()) Copies.Add(c); Copy = Copies.FirstOrDefault(); Question = Message = null; }

    async Task<bool> Try(Action act)
    {
        Message = null;
        try { await Task.Run(act); return true; }
        catch (BackupException e) { log.LogWarning(e, "Копия прогресса"); Message = e.Message; return false; }
    }

    [RelayCommand] async Task ExportAsync(string path) { if (await Try(() => backup.Export(path))) Message = $"Сохранено: {path}"; }

    [RelayCommand]
    async Task SetFolderAsync(string folder)
    {
        bool copied = false; if (!await Try(() => copied = backup.CopyToFolder(folder))) return;
        settings.BackupFolder = folder; OnPropertyChanged(nameof(Folder)); OnPropertyChanged(nameof(FolderText)); Message = copied ? "Первая копия уже в этой папке." : "Копия появится после первого занятия.";
    }

    [RelayCommand] void ClearFolder() { settings.BackupFolder = null; OnPropertyChanged(nameof(Folder)); OnPropertyChanged(nameof(FolderText)); Message = "Вторая копия отключена. Прежние файлы остались в папке."; }

    /// <summary>При запуске и после занятия.</summary>
    /// <returns>Текст ошибки.</returns>
    public async Task<string?> AutoAsync()
    {
        if (Folder is not { } folder) return null;
        try { await Task.Run(() => backup.CopyToFolder(folder)); return null; }
        catch (BackupException e) { log.LogWarning(e, "Вторая копия"); return "Вторая копия прогресса не сделана. " + e.Message; }
    }

    [RelayCommand]
    async Task ChooseAsync(string? path)
    {
        Question = null; if (path is null) return;
        ProgressInfo? saved = null, now = null; if (!await Try(() => { saved = backup.Check(path); now = backup.Current(); })) return;
        static string Text(ProgressInfo p) => p.Last is { } d ? $"ваших ответов {p.Answers}, последний {d.ToLocalTime():dd.MM.yyyy HH:mm}" : "ответов пока нет";
        chosen = path; Question = $"В копии: {Text(saved!)}.\nСейчас: {Text(now!)}.\nКопия заменит текущий прогресс, а не добавится к нему. Текущий останется в списке копий «перед восстановлением».";
    }

    [RelayCommand] void Cancel() => Question = null;
    [RelayCommand] async Task RestoreAsync() { if (Question is null || chosen is not { } path) return; Question = null; if (await Try(() => backup.Stage(path))) RestartNeeded?.Invoke(); }
}
