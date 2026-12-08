using System.Buffers.Binary;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using JapaneseCompanion.Core.Speech;

namespace JapaneseCompanion.Infrastructure.Speech;

public class VoicevoxSpeech(HttpClient http) : ITextToSpeech
{
    public async Task<IReadOnlyList<Voice>> GetVoicesAsync(CancellationToken ct)
    {
        var list = await Try(() => http.GetFromJsonAsync<JsonArray>("speakers", ct), ct);
        return [.. list!.SelectMany(s => s!["styles"]!.AsArray().Where(v => ((string?)v!["type"] ?? "talk").EndsWith("talk")).Select(v => new Voice((int)v!["id"]!, VoiceNames.Title((string)s["name"]!, (string)v["name"]!), $"VOICEVOX:{s["name"]}")))];
    }

    public Task<AudioClip> SynthesizeAsync(string text, int voice, double speed, CancellationToken ct) => Try(async () =>
    {
        using var q = await http.PostAsync($"audio_query?speaker={voice}&text={Uri.EscapeDataString(text)}", null, ct); q.EnsureSuccessStatusCode();
        var query = (await q.Content.ReadFromJsonAsync<JsonNode>(ct))!; query["speedScale"] = speed; query["outputStereo"] = false;
        using var r = await http.PostAsync($"synthesis?speaker={voice}", new StringContent(query.ToJsonString(), Encoding.UTF8, "application/json"), ct); r.EnsureSuccessStatusCode();
        return Wav(await r.Content.ReadAsByteArrayAsync(ct));
    }, ct);

    static async Task<T> Try<T>(Func<Task<T>> call, CancellationToken ct)
    {
        try { return await call(); }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is TaskCanceledException && !ct.IsCancellationRequested)) { throw new SpeechException("Озвучка недоступна: VOICEVOX не отвечает.", e); }
    }

    static AudioClip Wav(byte[] b)
    {
        int rate = 0;
        for (int at = 12; at + 8 <= b.Length;)
        {
            var id = Encoding.ASCII.GetString(b, at, 4); int size = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at + 4));
            if (id == "fmt ") rate = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at + 12));
            if (id == "data") return new(b.AsSpan(at + 8, Math.Min(size, b.Length - at - 8)).ToArray(), rate);
            at += 8 + size + size % 2;
        }
        throw new SpeechException("VOICEVOX прислал повреждённый звук.");
    }
}
