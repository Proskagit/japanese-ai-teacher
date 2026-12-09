using System.Text.RegularExpressions;
using JapaneseCompanion.Core.Speech;
using SherpaOnnx;

namespace JapaneseCompanion.Infrastructure.Speech;

/// <summary>
/// ReazonSpeech k2 v2 (Apache-2.0), работает на процессоре. Модели загружаются один раз.
/// Если рядом есть русская модель (Vosk small ru) и определитель языка (Whisper base), слова, сказанные по-русски, остаются в тексте кириллицей:
/// «すみません аптека はどこですか». Правило подобрано на синтезированных фразах: ни одной ложной русской вставки в чисто японских.
/// </summary>
/// <param name="isWord">Известное ли слово катаканой (エレベーター): по-русски его не считаем.</param>
public partial class ReazonSpeech(string dir, string? russianDir = null, string? languageDir = null, Func<string, bool>? isWord = null) : ISpeechToText, IDisposable
{
    const int Rate = 16000;
    readonly Lock gate = new();
    readonly Transducer ja = new(dir, "encoder-epoch-99-avg-1.int8.onnx", "decoder-epoch-99-avg-1.onnx", "joiner-epoch-99-avg-1.int8.onnx");
    readonly Transducer? ru = russianDir is null ? null : new(russianDir, "encoder.int8.onnx", "decoder.int8.onnx", "joiner.int8.onnx");
    SpokenLanguageIdentification? lid;

    /// <summary>Есть ли модели для русских вставок.</summary>
    public bool Mixed => ru is not null && languageDir is not null && ru.Exists && File.Exists(Path.Combine(languageDir, "base-encoder.int8.onnx")) && File.Exists(Path.Combine(languageDir, "base-decoder.int8.onnx"));

    public Task WarmUpAsync() => TranscribeAsync(new(new byte[32000], Rate), default);

    public Task<string> TranscribeAsync(AudioClip audio, CancellationToken ct) => Task.Run(() =>
    {
        var x = new float[audio.Pcm.Length / 2];
        for (int i = 0; i < x.Length; i++) x[i] = BitConverter.ToInt16(audio.Pcm, i * 2) / 32768f;
        if (audio.SampleRate != Rate) x = Resample(x, audio.SampleRate);
        lock (gate) return Mixed ? Recognize(Pad(x)) : ja.Run(Pad(x)).Text;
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
    static float[] Cut(float[] x, double from, double to) { int a = Math.Clamp((int)(from * Rate), 0, x.Length); return x[a..Math.Clamp((int)(to * Rate), a, x.Length)]; }

    string Language(float[] x)
    {
        lid ??= new(new SpokenLanguageIdentificationConfig { NumThreads = Threads, Whisper = new() { Encoder = Path.Combine(languageDir!, "base-encoder.int8.onnx"), Decoder = Path.Combine(languageDir!, "base-decoder.int8.onnx") } });
        using var s = lid.CreateStream(); s.AcceptWaveform(Rate, Pad(x, 0.25, 0.25)); return lid.Compute(s).Lang;
    }

    [GeneratedRegex("^[ァ-ヺー・]+$")] private static partial Regex Katakana();
    [GeneratedRegex("です|ます|ください|下さい|ません")] private static partial Regex Polite();

    string Recognize(float[] x)
    {
        double length = (double)x.Length / Rate;
        var full = ja.Run(x); var words = ru!.Run(x).Words(); string whole = Language(x);
        // Где звучат известные слова катаканой: русская модель слышит в них что-то своё.
        var known = new List<(double From, double To)>(); int start = -1;
        for (int i = 0; i <= full.Tokens.Length; i++)
        {
            if (i < full.Tokens.Length && Katakana().IsMatch(full.Tokens[i])) { if (start < 0) start = i; continue; }
            if (start >= 0 && string.Concat(full.Tokens[start..i]) is { Length: >= 3 } run && isWord?.Invoke(run) == true)
                known.Add((full.Times[start] - 0.05, i < full.Times.Length ? full.Times[i] : length));
            start = -1;
        }
        var spans = new List<(double From, double To)>();
        for (int i = 0; i < words.Count; i++)
        {
            // Короткое слово среди японской речи чаще всего ошибка.
            if (words[i].Text.Length < (whole == "ru" ? 3 : 4)) continue;
            double a = Math.Max(0, words[i].At - 0.06), b = i + 1 < words.Count ? words[i + 1].At - 0.02 : Math.Min(length, words[i].At + 1.2);
            if (whole != "ru" && b - a < 0.35) continue;
            if (Language(Cut(x, a, b)) != "ru") continue;
            if (known.Any(k => Math.Min(b, k.To) - Math.Max(a, k.From) > 0.3 * (b - a))) continue;
            // В этом месте японская модель услышала несколько слогов не катаканой: скорее это японская речь.
            double edge = Math.Min(0.05, (b - a) / 4);
            int inside = Enumerable.Range(0, full.Tokens.Length).Count(j => full.Times[j] >= a + edge && full.Times[j] <= b - edge && !Katakana().IsMatch(full.Tokens[j]));
            if (inside >= (b - a < 0.6 ? 2 : 3)) continue;
            spans.Add((a, b));
        }
        // Целиком по-русски, если без найденных русских кусков не остаётся японской речи. Вежливое окончание — верный признак японской фразы.
        if (whole == "ru" && !Polite().IsMatch(full.Text))
        {
            var rest = new List<float>(); double at = 0;
            foreach (var (a, b) in spans.Append((length, length))) { rest.AddRange(Cut(x, at, a)); at = Math.Max(at, b); }
            if (rest.Count(v => Math.Abs(v) > 0.01) < Rate * 0.3 || Language([.. rest]) != "ja") return ru.Run(x).Text;
        }
        if (spans.Count == 0) return full.Text;

        var merged = new List<(double From, double To)>();
        foreach (var s in spans)
            if (merged.Count > 0 && s.From - merged[^1].To < 0.15) merged[^1] = (merged[^1].From, s.To); else merged.Add(s);
        var parts = new List<string>(); double prev = 0;
        foreach (var (a, b) in merged)
        {
            if (a - prev > 0.25) parts.Add(ja.Run(Pad(Cut(x, prev, a))).Text);
            parts.Add(string.Join(' ', words.Where(w => w.At >= a && w.At < b + 0.01 || w.At + 0.06 >= a && w.At + 0.06 <= b).Select(w => w.Text)));
            prev = b;
        }
        if (length - prev > 0.25) parts.Add(ja.Run(Pad(Cut(x, prev, length))).Text);
        return string.Join(' ', parts.Where(p => p.Length > 0));
    }

    static int Threads => Math.Clamp(Environment.ProcessorCount / 2, 1, 8);

    public void Dispose() { ja.Dispose(); ru?.Dispose(); lid?.Dispose(); GC.SuppressFinalize(this); }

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
