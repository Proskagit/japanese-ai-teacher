using System.Collections.Concurrent;
using System.Diagnostics;
using JapaneseCompanion.Core.Ai;
using JapaneseCompanion.Core.Speech;
using JapaneseCompanion.Infrastructure;

namespace JapaneseCompanion.Platform.Mac;

// ЗАГОТОВКИ. С ними окно открывается и работает ввод текстом. Звука и постоянного входа в ChatGPT на Mac ещё нет: см. docs/mac.md.

/// <summary>Заготовка: записи нет.</summary>
public class NoMicrophone : IAudioRecorder
{
    public IReadOnlyList<string> Microphones => [];
    public void Start(string? microphone) => throw new SpeechException("Запись голоса на Mac ещё не сделана. Напечатайте фразу.");
    public Task<AudioClip> StopAsync() => throw new InvalidOperationException("Запись не идёт");
}

/// <summary>Заготовка: звука нет.</summary>
public class NoSpeaker : IAudioPlayer { public Task PlayAsync(AudioClip clip, CancellationToken ct) => throw new SpeechException("Воспроизведение на Mac ещё не сделано."); }

/// <summary>Заготовка: секреты живут до закрытия программы и на диск не пишутся. Нужна Связка ключей (Keychain).</summary>
public class SessionSecretStore : ISecretStore
{
    readonly ConcurrentDictionary<string, string> values = [];
    public string? Load(string name) => values.GetValueOrDefault(name);
    public void Save(string name, string value) => values[name] = value;
    public void Delete(string name) => values.TryRemove(name, out _);
}

/// <summary>Закрывает движки при обычном выходе. После сбоя программы они остаются работать: это нужно доделать.</summary>
public sealed class MacEngineHost : EngineHost
{
    readonly ConcurrentBag<Process> running = [];
    protected override void Own(Process process) => running.Add(process);
    public override void Dispose() { foreach (var p in running) { try { p.Kill(true); } catch (InvalidOperationException) { } p.Dispose(); } running.Clear(); }
}
