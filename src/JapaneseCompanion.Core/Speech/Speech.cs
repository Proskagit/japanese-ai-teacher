using System.Text.RegularExpressions;
using JapaneseCompanion.Core.Japanese;

namespace JapaneseCompanion.Core.Speech;

/// <summary>Моно, 16 бит.</summary>
public record AudioClip(byte[] Pcm, int SampleRate)
{
    public TimeSpan Duration => TimeSpan.FromSeconds(Pcm.Length / 2.0 / SampleRate);
    public double Peak
    {
        get { int max = 0; for (int i = 0; i + 1 < Pcm.Length; i += 2) max = Math.Max(max, Math.Abs((int)BitConverter.ToInt16(Pcm, i))); return max / 32768.0; }
    }
}

/// <param name="Raw">Как услышала модель.</param>
/// <param name="Kana">То же каной, для поля ввода.</param>
public record Transcript(string Raw, string Kana);
public record Voice(int Id, string Title, string Credit, Gender? Gender = null);

public interface ISpeechToText { Task<string> TranscribeAsync(AudioClip audio, CancellationToken ct); }
public interface ITextToSpeech
{
    Task<IReadOnlyList<Voice>> GetVoicesAsync(CancellationToken ct);
    Task<AudioClip> SynthesizeAsync(string text, int voice, double speed, CancellationToken ct);
}
/// <summary>Кандзи → кана.</summary>
public interface IKanaReader { string Read(string text); }
public interface IAudioRecorder
{
    IReadOnlyList<string> Microphones { get; }
    void Start(string? microphone);
    /// <summary>Запись остаётся только в памяти.</summary>
    Task<AudioClip> StopAsync();
}
public interface IAudioPlayer { Task PlayAsync(AudioClip clip, CancellationToken ct); }

public class SpeechException(string message, Exception? inner = null) : Exception(message, inner);

public class VoiceInput(ISpeechToText stt, IKanaReader kana)
{
    public async Task<Transcript> RecognizeAsync(AudioClip clip, CancellationToken ct)
    {
        if (clip.Duration < TimeSpan.FromSeconds(0.6)) throw new SpeechException("Запись слишком короткая. Нажмите, скажите фразу и нажмите ещё раз.");
        if (clip.Peak < 0.02) throw new SpeechException("Почти тишина. Проверьте микрофон в настройках.");
        var raw = (await stt.TranscribeAsync(clip, ct)).Trim(' ', '・');
        if (raw.Length == 0) throw new SpeechException("Речь не распознана. Попробуйте ещё раз.");
        raw = Punctuation.Add(raw);
        // Русские слова (если ученик не знал японского) остаются как есть, через пробел.
        var parts = Regex.Split(raw, @"([А-Яа-яЁё]+(?:[ \-]+[А-Яа-яЁё]+)*)");
        return new(raw, string.Join(' ', parts.Select(p => p.Trim()).Where(p => p.Length > 0).Select(p => Regex.IsMatch(p, "[А-Яа-яЁё]") ? p : kana.Read(p).Replace('?', '？'))));
    }
}
