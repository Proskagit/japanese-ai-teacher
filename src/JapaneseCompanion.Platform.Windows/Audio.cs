using JapaneseCompanion.Core.Speech;
using NAudio;
using NAudio.Wave;

namespace JapaneseCompanion.Platform.Windows;

public class MicrophoneRecorder : IAudioRecorder
{
    // Запас по краям, чтобы не терять первый и последний слог.
    static readonly TimeSpan Tail = TimeSpan.FromMilliseconds(350);
    WaveInEvent? mic; MemoryStream? data; TaskCompletionSource<Exception?>? stopped;

    public IReadOnlyList<string> Microphones => [.. Enumerable.Range(0, WaveInEvent.DeviceCount).Select(i => WaveInEvent.GetCapabilities(i).ProductName)];

    public void Start(string? microphone)
    {
        var names = Microphones.ToList();
        if (names.Count == 0) throw new SpeechException("Микрофон не найден.");
        var buffer = new MemoryStream(); var done = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var device = new WaveInEvent { DeviceNumber = Math.Max(0, names.IndexOf(microphone ?? "")), WaveFormat = new WaveFormat(16000, 16, 1), BufferMilliseconds = 50 };
        device.DataAvailable += (_, e) => buffer.Write(e.Buffer, 0, e.BytesRecorded);
        device.RecordingStopped += (_, e) => done.TrySetResult(e.Exception);
        try { device.StartRecording(); } catch (MmException e) { device.Dispose(); throw new SpeechException("Не удалось включить микрофон. Проверьте разрешения Windows.", e); }
        (mic, data, stopped) = (device, buffer, done);
    }

    public async Task<AudioClip> StopAsync()
    {
        if (mic is not { } device) throw new InvalidOperationException("Запись не идёт");
        mic = null;
        await Task.Delay(Tail); device.StopRecording();
        var error = await stopped!.Task; device.Dispose();
        if (error is not null) throw new SpeechException("Микрофон отключился во время записи.", error);
        return new(data!.ToArray(), 16000);
    }
}

public class SpeakerPlayer : IAudioPlayer
{
    public async Task PlayAsync(AudioClip clip, CancellationToken ct)
    {
        using var output = new WaveOutEvent { DesiredLatency = 150 };
        var done = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        output.PlaybackStopped += (_, e) => done.TrySetResult(e.Exception);
        try { output.Init(new RawSourceWaveStream(clip.Pcm, 0, clip.Pcm.Length, new WaveFormat(clip.SampleRate, 16, 1))); output.Play(); }
        catch (MmException e) { throw new SpeechException("Не удалось включить звук.", e); }
        using (ct.Register(output.Stop)) if (await done.Task is { } error) throw new SpeechException("Воспроизведение прервалось.", error);
    }
}
