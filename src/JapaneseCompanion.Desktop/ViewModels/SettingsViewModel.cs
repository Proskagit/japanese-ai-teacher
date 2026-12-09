using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JapaneseCompanion.Core.Ai;
using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Core.Speech;
using JapaneseCompanion.Infrastructure.Ai;
using Microsoft.Extensions.Logging;

namespace JapaneseCompanion.Desktop.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    static readonly string[] Virtual = ["krisp", "broadcast", "steam", "oculus", "virtual"];
    readonly AppSettings settings; readonly DialogueService dialogue; readonly ITextToSpeech tts; readonly ChatGptProvider chatGpt; readonly IAudioRecorder recorder; readonly ILogger<SettingsViewModel> log;

    public SettingsViewModel(AppSettings settings, DialogueService dialogue, ITextToSpeech tts, ChatGptProvider chatGpt, IAudioRecorder recorder, BackupViewModel backup, SyncViewModel sync, ILogger<SettingsViewModel> log)
    {
        (Backup, Sync) = (backup, sync);
        (this.settings, this.dialogue, this.tts, this.chatGpt, this.recorder, this.log) = (settings, dialogue, tts, chatGpt, recorder, log);
        dialogue.CloudDailyLimit = settings.CloudLimit;
        RefreshMicrophones();
    }

    public BackupViewModel Backup { get; }
    public SyncViewModel Sync { get; }
    public ObservableCollection<string> Microphones { get; } = [];
    public ObservableCollection<Voice> Voices { get; } = [];

    public void RefreshMicrophones()
    {
        var names = recorder.Microphones; var wanted = settings.Microphone;
        Microphones.Clear(); foreach (var n in names) Microphones.Add(n);
        // Виртуальные микрофоны шумодавов по умолчанию не берём.
        Microphone = names.FirstOrDefault(n => n == wanted) ?? names.FirstOrDefault(n => !Virtual.Any(v => n.Contains(v, StringComparison.OrdinalIgnoreCase))) ?? names.FirstOrDefault();
    }

    public async Task LoadVoicesAsync()
    {
        var voices = await tts.GetVoicesAsync(default); int wanted = settings.Voice;
        // Сначала снимаем выбор: иначе при повторной загрузке тот же голос не выделится заново.
        Voice = null; Voices.Clear(); Voices.Add(Rotation); foreach (var v in voices.OrderBy(v => v.Gender is null).ThenBy(v => v.Gender).ThenBy(v => v.Title)) Voices.Add(v);
        Voice = Voices.FirstOrDefault(v => v.Id == wanted) ?? Rotation;
    }

    [ObservableProperty] public partial string? Microphone { get; set; }
    /// <summary>Запоминаем только выбор ученика: отключённый на время микрофон не забывается.</summary>
    partial void OnMicrophoneChanged(string? oldValue, string? newValue) { if (newValue is not null && oldValue is not null && Microphones.Contains(oldValue)) settings.Microphone = newValue; }
    public static readonly Voice Rotation = new(PartnerVoices.Rotate, "Разные: женские и мужские по очереди", "");
    /// <summary>Голоса, которые может выбрать смена.</summary>
    public IReadOnlyList<Voice> Real => [.. Voices.Where(v => v.Id != PartnerVoices.Rotate)];
    [ObservableProperty] public partial Voice? Voice { get; set; }
    partial void OnVoiceChanged(Voice? value) { if (value is not null) settings.Voice = value.Id; }

    public double Speed { get => settings.Speed; set { settings.Speed = value; OnPropertyChanged(); OnPropertyChanged(nameof(SpeedText)); } }
    public string SpeedText => $"Скорость речи: {settings.Speed:0.00}";
    public bool AutoPlay { get => settings.AutoPlay; set { settings.AutoPlay = value; OnPropertyChanged(); } }
    public decimal? CloudLimit { get => settings.CloudLimit; set { if (value is not { } v) return; settings.CloudLimit = dialogue.CloudDailyLimit = (int)v; OnPropertyChanged(); } }
    public bool UseChatGpt
    {
        get => settings.Provider == ChatGptProvider.ProviderId && chatGpt.IsSignedIn;
        set { settings.Provider = value ? ChatGptProvider.ProviderId : OllamaProvider.ProviderId; OnPropertyChanged(); }
    }
    /// <summary>Для новой сцены. Без входа в ChatGPT всегда локальный.</summary>
    public string ProviderId => UseChatGpt ? ChatGptProvider.ProviderId : OllamaProvider.ProviderId;

    [ObservableProperty] public partial string? VoiceMessage { get; set; }

    public bool IsSignedIn => chatGpt.IsSignedIn;
    [ObservableProperty] public partial string? AccountMessage { get; set; }
    void AccountChanged() { OnPropertyChanged(nameof(IsSignedIn)); OnPropertyChanged(nameof(UseChatGpt)); }

    [RelayCommand(IncludeCancelCommand = true)]
    async Task SignInAsync(CancellationToken ct)
    {
        AccountMessage = "Завершите вход в браузере…";
        try { await chatGpt.SignInAsync(Open, ct); UseChatGpt = true; AccountMessage = "Вход выполнен. Новые сцены пойдут через вашу подписку ChatGPT."; }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { AccountMessage = "Вход отменён."; }
        catch (Exception e)
        {
            log.LogWarning(e, "Вход в ChatGPT");
            AccountMessage = e switch
            {
                AiException => e.Message,
                HttpRequestException or IOException or OperationCanceledException => "Не удалось связаться с OpenAI. Проверьте соединение и попробуйте ещё раз.",
                _ => $"Ошибка приложения при входе ({e.GetType().Name}). Подробности в журнале."
            };
        }
        AccountChanged();
    }

    [RelayCommand]
    async Task SignOutAsync()
    {
        UseChatGpt = false;
        AccountMessage = await chatGpt.SignOutAsync(default) ? "Вы вышли, доступ отозван." : "Вы вышли на этом ПК, но OpenAI не подтвердила отзыв. Отключить приложение можно в настройках ChatGPT.";
        AccountChanged();
    }

    [RelayCommand] void ManageUsage() => Open("https://chatgpt.com/settings/usage");
    static void Open(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
}
