using System.Text.RegularExpressions;
using JapaneseCompanion.Core.Speech;
using SherpaOnnx;

namespace JapaneseCompanion.Infrastructure.Speech;

/// <summary>
/// ReazonSpeech k2 v2 (Apache-2.0) для японского и Vosk small ru (Apache-2.0) для русского, на процессоре. Модели загружаются один раз.
/// Язык выбирает ученик кнопкой. Раньше русские вставки искались в японской фразе автоматически, но это портило японский.
/// </summary>
public partial class ReazonSpeech(string dir, string? russianDir = null) : ISpeechToText, IDisposable
{
    const int Rate = 16000;
    readonly Lock gate = new();
    readonly Transducer ja = new(dir, "encoder-epoch-99-avg-1.int8.onnx", "decoder-epoch-99-avg-1.onnx", "joiner-epoch-99-avg-1.int8.onnx");
    readonly Transducer? ru = russianDir is null ? null : new(russianDir, "encoder.int8.onnx", "decoder.int8.onnx", "joiner.int8.onnx");

    public Task WarmUpAsync() => TranscribeAsync(new(new byte[32000], Rate), SpeechLanguage.Japanese, default);

    public Task<string> TranscribeAsync(AudioClip audio, SpeechLanguage language, CancellationToken ct) => Task.Run(() =>
    {
        var x = new float[audio.Pcm.Length / 2];
        for (int i = 0; i < x.Length; i++) x[i] = BitConverter.ToInt16(audio.Pcm, i * 2) / 32768f;
        if (audio.SampleRate != Rate) x = Resample(x, audio.SampleRate);
        if (language == SpeechLanguage.Russian && ru?.Exists != true) throw new SpeechException("Нет модели русской речи. Перезапустите программу: она докачает её на экране «Подготовка».");
        lock (gate) return (language == SpeechLanguage.Russian ? ru! : ja).Run(Pad(x)).Text;
    }, ct);

    /// <summary>Без тишины в начале модель теряет первые слоги.</summary>
    static float[] Pad(float[] x, double before = 0.4, double after = 0.3)
    {
        var r = new float[(int)(Rate * before) + x.Length + (int)(Rate * after)];
        x.CopyTo(r, (int)(Rate * before)); return r;
    }
    static float[] Resample(float[] x, int from)
    {
        var r = new float[(int)((long)x.Length * Rate / from)];
        for (int i = 0; i < r.Length; i++) { double p = (double)i * from / Rate; int k = (int)p; float f = (float)(p - k); r[i] = k + 1 < x.Length ? x[k] * (1 - f) + x[k + 1] * f : x[^1]; }
        return r;
    }

    static int Threads => Math.Clamp(Environment.ProcessorCount / 2, 1, 8);

    public void Dispose() { ja.Dispose(); ru?.Dispose(); GC.SuppressFinalize(this); }

    record Heard(string Text, string[] Tokens, float[] Times)
    {
        /// <summary>Слова русской модели и когда началось каждое.</summary>
        public List<(string Text, double At)> Words()
        {
            var r = new List<(string Text, double At)>();
            for (int i = 0; i < Tokens.Length; i++)
                if (Tokens[i].StartsWith(' ') || r.Count == 0) r.Add((Tokens[i].Trim(), Times[i])); else r[^1] = (r[^1].Text + Tokens[i], r[^1].At);
            return [.. r.Where(w => w.Text.Length > 0)];
        }
    }

    sealed class Transducer(string dir, string encoder, string decoder, string joiner) : IDisposable
    {
        OfflineRecognizer? recognizer;
        public bool Exists => new[] { encoder, decoder, joiner, "tokens.txt" }.All(f => File.Exists(Path.Combine(dir, f)));

        public Heard Run(float[] x)
        {
            if (recognizer is null)
            {
                string F(string name) => Path.Combine(dir, name) is var f && File.Exists(f) ? f : throw new SpeechException($"Нет модели распознавания: {f}");
                var c = new OfflineRecognizerConfig();
                c.FeatConfig.SampleRate = Rate; c.FeatConfig.FeatureDim = 80; c.ModelConfig.NumThreads = Threads;
                c.ModelConfig.Transducer.Encoder = F(encoder); c.ModelConfig.Transducer.Decoder = F(decoder); c.ModelConfig.Transducer.Joiner = F(joiner);
                c.ModelConfig.Tokens = F("tokens.txt");
                recognizer = new(c);
            }
            using var s = recognizer.CreateStream();
            s.AcceptWaveform(Rate, x); recognizer.Decode(s);
            var r = s.Result; return new(r.Text, r.Tokens, r.Timestamps);
        }

        public void Dispose() => recognizer?.Dispose();
    }
}
