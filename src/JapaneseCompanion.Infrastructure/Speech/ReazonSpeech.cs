using JapaneseCompanion.Core.Speech;
using SherpaOnnx;

namespace JapaneseCompanion.Infrastructure.Speech;

/// <summary>ReazonSpeech k2 v2 (Apache-2.0), работает на процессоре. Модель загружается один раз.</summary>
public class ReazonSpeech(string dir) : ISpeechToText, IDisposable
{
    readonly Lock gate = new();
    OfflineRecognizer? recognizer;

    OfflineRecognizer Load()
    {
        if (recognizer is not null) return recognizer;
        string F(string name) => Path.Combine(dir, name) is var f && File.Exists(f) ? f : throw new SpeechException($"Нет модели распознавания: {f}");
        var c = new OfflineRecognizerConfig();
        c.FeatConfig.SampleRate = 16000; c.FeatConfig.FeatureDim = 80; c.ModelConfig.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
        c.ModelConfig.Transducer.Encoder = F("encoder-epoch-99-avg-1.int8.onnx"); c.ModelConfig.Transducer.Decoder = F("decoder-epoch-99-avg-1.onnx"); c.ModelConfig.Transducer.Joiner = F("joiner-epoch-99-avg-1.int8.onnx");
        c.ModelConfig.Tokens = F("tokens.txt");
        return recognizer = new(c);
    }

    public Task WarmUpAsync() => TranscribeAsync(new(new byte[32000], 16000), default);

    public Task<string> TranscribeAsync(AudioClip audio, CancellationToken ct) => Task.Run(() =>
    {
        lock (gate)
        {
            var samples = new float[audio.Pcm.Length / 2];
            for (int i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(audio.Pcm, i * 2) / 32768f;
            var r = Load(); using var s = r.CreateStream();
            s.AcceptWaveform(audio.SampleRate, samples); r.Decode(s);
            return s.Result.Text;
        }
    }, ct);

    public void Dispose() { recognizer?.Dispose(); GC.SuppressFinalize(this); }
}
