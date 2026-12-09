using System.Globalization;
using JapaneseCompanion.Core.Japanese;
using JapaneseCompanion.Core.Speech;
using JapaneseCompanion.Infrastructure.Ai;
using JapaneseCompanion.Infrastructure.Persistence;

namespace JapaneseCompanion.Desktop;

/// <summary>Настройки лежат в базе и записываются сразу при изменении.</summary>
public class AppSettings(SettingStore store)
{
    readonly Dictionary<string, string> values = store.Load();

    string? Get(string key) => values.GetValueOrDefault(key);
    void Set(string key, string value) { if (Get(key) == value) return; values[key] = value; store.Save(key, value); }
    bool Flag(string key, bool initial) => Get(key) is { } v ? v == "1" : initial;
    double Number(string key, double initial) => double.TryParse(Get(key), CultureInfo.InvariantCulture, out var v) ? v : initial;
    static string Text(double v) => v.ToString(CultureInfo.InvariantCulture);

    public string Provider { get => Get("provider") ?? OllamaProvider.ProviderId; set => Set("provider", value); }
    public string? Microphone { get => Get("microphone"); set => Set("microphone", value ?? ""); }
    /// <summary>Голос VOICEVOX или <see cref="PartnerVoices.Rotate"/>: разные от занятия к занятию.</summary>
    public int Voice { get => (int)Number("partner-voice", PartnerVoices.Rotate); set => Set("partner-voice", Text(value)); }
    public double Speed { get => Number("speed", 0.9); set => Set("speed", Text(Math.Round(value, 2))); }
    public bool AutoPlay { get => Flag("autoplay", true); set => Set("autoplay", value ? "1" : "0"); }
    public bool ShowRu { get => Flag("show-ru", true); set => Set("show-ru", value ? "1" : "0"); }
    public bool ShowRomaji { get => Flag("show-romaji", false); set => Set("show-romaji", value ? "1" : "0"); }
    public bool ShowKeyboard { get => Flag("show-keyboard", false); set => Set("show-keyboard", value ? "1" : "0"); }
    public int CloudLimit { get => (int)Number("cloud-limit", 60); set => Set("cloud-limit", Text(value)); }
    public string? BackupFolder { get => Get(AppDbFactory.FolderSetting) is { Length: > 0 } f ? f : null; set => Set(AppDbFactory.FolderSetting, value ?? ""); }
    public KanaMode KanaMode { get => (KanaMode)(int)Number("kana-mode", 0); set => Set("kana-mode", Text((int)value)); }
}
