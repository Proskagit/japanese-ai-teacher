using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JapaneseCompanion.Infrastructure.Persistence;
using JapaneseCompanion.Infrastructure.Sync;
using Microsoft.Extensions.Logging;

namespace JapaneseCompanion.Desktop.ViewModels;

public partial class SyncViewModel(YandexDisk disk, ILogger<SyncViewModel> log) : ObservableObject
{
    public Action<string> OpenPage { get; set; } = url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    public bool IsAvailable => disk.IsAvailable;
    public bool IsConnected => disk.IsConnected;
    public bool CanConnect => !IsConnected && !IsWaiting;
    /// <summary>Страница Яндекса открыта, ждём код.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanConnect))] public partial bool IsWaiting { get; set; }
    [ObservableProperty] public partial string Code { get; set; } = "";
    [ObservableProperty] public partial string? Message { get; set; }
    /// <summary>Синхронизация прошла: могли прийти занятия и свои сцены.</summary>
    public event Action? Received;

    void Changed() { OnPropertyChanged(nameof(IsConnected)); OnPropertyChanged(nameof(CanConnect)); }

    [RelayCommand] void Connect() { Code = ""; Message = null; OpenPage(disk.BeginSignIn()); IsWaiting = true; }
    [RelayCommand] void Cancel() => IsWaiting = false;

    [RelayCommand]
    async Task ConfirmAsync()
    {
        if (string.IsNullOrWhiteSpace(Code)) return;
        try { await disk.SignInAsync(Code, default); } catch (BackupException e) { log.LogWarning(e, "Вход в Яндекс Диск"); Message = e.Message; return; }
        IsWaiting = false; Code = ""; Changed(); await SyncAsync();
    }

    [RelayCommand] void Disconnect() { disk.SignOut(); Changed(); Message = "Яндекс Диск отключён на этом компьютере. Файлы на Диске остались."; }

    [RelayCommand]
    async Task SyncAsync() { Message = "Синхронизация…"; if (await AutoAsync() is { } error) Message = error; }

    /// <summary>При запуске, после занятия и по кнопке.</summary>
    /// <returns>Текст ошибки.</returns>
    public async Task<string?> AutoAsync()
    {
        if (!IsAvailable || !IsConnected) return null;
        try
        {
            var r = await disk.SyncAsync(default); Received?.Invoke();
            Message = $"Синхронизировано в {DateTime.Now:HH:mm}." + (r.Sessions > 0 ? $" Занятий с других устройств: {r.Sessions}." : "") + (r.Problem is null ? "" : "\n" + r.Problem); return r.Problem;
        }
        catch (BackupException e) { log.LogWarning(e, "Синхронизация"); Changed(); return Message = e.Message; }
    }
}
