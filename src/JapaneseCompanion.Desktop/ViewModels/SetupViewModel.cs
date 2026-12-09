using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JapaneseCompanion.Desktop.Setup;
using Microsoft.Extensions.Logging;

namespace JapaneseCompanion.Desktop.ViewModels;

public partial class SetupPartViewModel(SetupPart part) : ObservableObject
{
    public SetupPart Part => part;
    public string Title => part.Title;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Text))] public partial SetupStep? Step { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Text), nameof(IsActive))] public partial SetupState State { get; set; }
    public bool IsActive => State == SetupState.Running;
    public bool IsIndeterminate => Step is not { Total: > 0 };
    public double Percent => Step is { Total: > 0 } s ? Math.Min(100, 100.0 * s.Done / s.Total) : 0;

    public string Text => State switch
    {
        SetupState.Done => "готово",
        SetupState.Running when Step?.Status is { } status => status,
        SetupState.Running when Step is { Total: > 0 } s => $"{SetupViewModel.Size(s.Done)} из {SetupViewModel.Size(s.Total)}",
        SetupState.Running => "начинаю…",
        SetupState.Failed => "не получилось",
        _ => "около " + SetupViewModel.Size(part.Size),
    };

    partial void OnStepChanged(SetupStep? value) { OnPropertyChanged(nameof(IsIndeterminate)); OnPropertyChanged(nameof(Percent)); }
}

public enum SetupState { Waiting, Running, Done, Failed }

/// <summary>Экран «Подготовка»: при первом запуске программа скачивает движки сама. Пока он открыт, остальное окно недоступно.</summary>
public partial class SetupViewModel(EngineSetup setup, ILogger<SetupViewModel> log) : ObservableObject
{
    readonly TaskCompletionSource finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public ObservableCollection<SetupPartViewModel> Parts { get; } = [];
    [ObservableProperty] public partial bool IsVisible { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StartText)), NotifyCanExecuteChangedFor(nameof(StartCommand))] public partial bool IsRunning { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StartText))] public partial string? Error { get; set; }
    public string StartText => Error is null ? $"Скачать, около {Size(Parts.Where(p => p.State != SetupState.Done).Sum(p => p.Part.Size))}" : "Повторить";
    public string Folder => setup.Engines;

    public static string Size(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} ГБ" : $"{Math.Max(1, bytes >> 20)} МБ";

    /// <summary>Ждёт, пока все движки на месте. Если всё уже скачано, возвращается сразу и экран не показывает.</summary>
    public Task WaitAsync()
    {
        var missing = setup.Missing();
        if (missing.Count == 0) return Task.CompletedTask;
        Parts.Clear(); foreach (var p in missing) Parts.Add(new(p));
        OnPropertyChanged(nameof(StartText)); IsVisible = true;
        return finished.Task;
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    async Task StartAsync()
    {
        IsRunning = true; Error = null;
        try
        {
            var need = Parts.Where(p => p.State != SetupState.Done).Sum(p => p.Part.Disk);
            var free = setup.FreeSpace();
            if (free < need) throw new SetupException($"Не хватает места на диске: нужно около {Size(need)}, свободно {Size(free)}. Освободите место и нажмите «Повторить».");
            foreach (var p in Parts.Where(p => p.State != SetupState.Done))
            {
                p.State = SetupState.Running; p.Step = null;
                var progress = new Progress<SetupStep>(s => p.Step = s);
                try { await Task.Run(() => p.Part.InstallAsync(new(setup.Engines, setup.Downloader, progress), default)); }
                catch { p.State = SetupState.Failed; throw; }
                // Последний отчёт о ходе может прийти после конца.
                await Task.Yield(); p.State = SetupState.Done;
            }
            var tmp = Path.Combine(setup.Engines, "tmp");
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch (IOException) { }
            IsVisible = false; finished.TrySetResult();
        }
        catch (SetupException e) { log.LogWarning(e, "Подготовка"); Error = e.Message; }
        catch (Exception e) { log.LogError(e, "Подготовка"); Error = $"Что-то пошло не так: {e.Message} Нажмите «Повторить»: скачанное не пропадёт."; }
        finally { IsRunning = false; }
    }

    bool CanStart() => !IsRunning;
}
