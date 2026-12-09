using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using JapaneseCompanion.Desktop.Setup;
using JapaneseCompanion.Desktop.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Отдаёт файлы по адресу, понимает Range и умеет оборвать первую загрузку на середине.</summary>
class FakeFiles : HttpMessageHandler
{
    public Dictionary<string, byte[]> Files = [];
    public int BreakAfter = -1; public List<string> Requests = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
    {
        var url = r.RequestUri!.ToString(); Requests.Add(url + (r.Headers.Range is { } range ? " " + range : ""));
        if (!Files.TryGetValue(url, out var data)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        long from = r.Headers.Range?.Ranges.First().From ?? 0;
        if (from >= data.Length) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable));
        Stream body = new MemoryStream(data, (int)from, data.Length - (int)from);
        if (BreakAfter >= 0) { body = new Broken(body, BreakAfter); BreakAfter = -1; }
        var answer = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new StreamContent(body) };
        answer.Content.Headers.ContentLength = data.Length - from;
        return Task.FromResult(answer);
    }

    class Broken(Stream inner, int limit) : MemoryStream
    {
        int given;
        public override int Read(byte[] buffer, int offset, int count) => Take(inner.Read(buffer, offset, Math.Min(count, Math.Max(1, limit - given))));
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => Take(await inner.ReadAsync(buffer[..Math.Min(buffer.Length, Math.Max(1, limit - given))], ct));
        int Take(int n) { if (given >= limit) throw new IOException("Связь оборвалась"); given += n; return n; }
    }
}

class FakePart(string title, long size) : SetupPart(title, size)
{
    public bool Done, Fail;
    public override bool IsDone(string engines) => Done;
    public override Task InstallAsync(SetupContext c, CancellationToken ct)
    {
        if (Fail) { Fail = false; throw new SetupException("Нет связи с huggingface.co."); }
        c.Progress.Report(new(Size, Size)); Done = true; return Task.CompletedTask;
    }
}

public class SetupTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jc-setup").FullName;
    readonly FakeFiles files = new();
    public SetupTests() => Downloader.Pause = TimeSpan.Zero;
    public void Dispose() => Directory.Delete(dir, true);

    static string Sha(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    static byte[] Data(int n) => [.. Enumerable.Range(0, n).Select(i => (byte)(i * 7))];

    [Fact]
    public async Task Broken_download_resumes_from_where_it_stopped()
    {
        var data = Data(300_000); files.Files["https://x.test/model.onnx"] = data; files.BreakAfter = 100_000;
        var file = Path.Combine(dir, "asr", "model.onnx"); long last = 0;
        await new Downloader(new(files)).GetAsync("https://x.test/model.onnx", file, Sha(data), (done, _) => last = done, default);
        Assert.Equal(data, File.ReadAllBytes(file)); Assert.False(File.Exists(file + ".part")); Assert.Equal(data.Length, last);
        Assert.Equal(2, files.Requests.Count); Assert.StartsWith("https://x.test/model.onnx bytes=", files.Requests[1]);
    }

    [Fact]
    public async Task Wrong_checksum_keeps_no_file()
    {
        files.Files["https://x.test/a.bin"] = Data(1000);
        var file = Path.Combine(dir, "a.bin");
        var e = await Assert.ThrowsAsync<SetupException>(() => new Downloader(new(files)).GetAsync("https://x.test/a.bin", file, Sha(Data(999)), (_, _) => { }, default));
        Assert.Contains("скачался с ошибкой", e.Message); Assert.False(File.Exists(file)); Assert.False(File.Exists(file + ".part"));
    }

    [Fact]
    public async Task Missing_site_gives_clear_message()
    {
        var e = await Assert.ThrowsAsync<SetupException>(() => new Downloader(new(files)).GetAsync("https://huggingface.co/none", Path.Combine(dir, "n.bin"), null, (_, _) => { }, default));
        Assert.Contains("huggingface.co", e.Message); Assert.Contains("Повторить", e.Message);
    }

    [Fact]
    public async Task Archive_is_unpacked_into_its_folder()
    {
        var zip = Path.Combine(dir, "engine.zip"); var src = Path.Combine(dir, "src", "voicevox_engine", "inner"); Directory.CreateDirectory(src);
        File.WriteAllText(Path.Combine(src, "run.bin"), "run"); File.WriteAllText(Path.Combine(src, "model.txt"), "m");
        ZipFile.CreateFromDirectory(Path.Combine(dir, "src"), zip);
        var data = File.ReadAllBytes(zip); files.Files["https://x.test/engine.vvpp"] = data;
        var engines = Path.Combine(dir, "engines"); var part = new ArchivePart("Озвучка", data.Length, "https://x.test/engine.vvpp", Sha(data), "voicevox", "run.bin", true);
        Assert.False(part.IsDone(engines));
        await part.InstallAsync(new(engines, new(new(files)), new Progress<SetupStep>()), default);
        Assert.True(part.IsDone(engines)); Assert.True(File.Exists(Path.Combine(engines, "voicevox", "model.txt"))); Assert.False(File.Exists(Path.Combine(engines, "tmp", "voicevox.archive")));
    }

    /// <summary>Настоящий текст ошибки Ollama 0.40 за VPN в режиме fake-ip.</summary>
    const string FakeIpError = "max retries exceeded: Get \"https://dd20bb891979d25aebc8bec07b2b3bbc.r2.cloudflarestorage.com/ollama/docker/registry/v2/blobs/sha256/61/6114515d63c17436a7c0417d82820ac65ad643e2806c5a3c89cb62846436ed0b/data?X-Amz-Algorithm=AWS4-HMAC-SHA256\": redirect target not allowed: dd20bb891979d25aebc8bec07b2b3bbc.r2.cloudflarestorage.com resolves to non-public 198.18.0.52";

    [Fact]
    public void Blocked_model_file_is_found_in_ollama_error()
    {
        Assert.Equal("6114515d63c17436a7c0417d82820ac65ad643e2806c5a3c89cb62846436ed0b", ModelPart.BlockedBlob(FakeIpError));
        Assert.Null(ModelPart.BlockedBlob("pull model manifest: file does not exist"));
    }

    [Fact]
    public async Task Model_is_pulled_after_fetching_the_blocked_file()
    {
        var blob = Encoding.UTF8.GetBytes("""{"schemaVersion":2}"""); var hex = Sha(blob).ToLowerInvariant();
        var error = FakeIpError.Replace("6114515d63c17436a7c0417d82820ac65ad643e2806c5a3c89cb62846436ed0b", hex).Replace("/61/", $"/{hex[..2]}/");
        files.Files[$"{ModelPart.Registry}/v2/library/gemma4/blobs/sha256:{hex}"] = blob;
        var engines = Path.Combine(dir, "engines"); var blobFile = Path.Combine(engines, "models", "ollama", "blobs", "sha256-" + hex);
        // Поддельная Ollama: пока служебного файла нет, отвечает ошибкой, потом «скачивает» модель.
        using var ollama = new HttpListener(); var port = Random.Shared.Next(20000, 40000); ollama.Prefixes.Add($"http://localhost:{port}/"); ollama.Start();
        int pulls = 0;
        _ = Task.Run(async () =>
        {
            while (ollama.IsListening)
            {
                var c = await ollama.GetContextAsync(); pulls++;
                var lines = File.Exists(blobFile)
                    ? "{\"status\":\"pulling manifest\"}\n{\"status\":\"pulling bb72\",\"digest\":\"sha256:bb72\",\"total\":100,\"completed\":50}\n{\"status\":\"success\"}\n"
                    : "{\"status\":\"pulling manifest\"}\n" + System.Text.Json.JsonSerializer.Serialize(new { error }) + "\n";
                var bytes = Encoding.UTF8.GetBytes(lines); await c.Response.OutputStream.WriteAsync(bytes); c.Response.Close();
            }
        });
        var steps = new List<SetupStep>();
        var part = new ModelPart("Преподаватель", 100, "gemma4:12b", _ => Task.FromResult(new Uri($"http://localhost:{port}/")));
        await part.InstallAsync(new(engines, new(new(files)), new SyncProgress(steps)), default);
        Assert.Equal(2, pulls); Assert.Equal(blob, File.ReadAllBytes(blobFile)); Assert.Contains(steps, s => s.Done == 50 && s.Total == 100);
    }

    [Fact]
    public async Task Other_ollama_error_is_shown()
    {
        using var ollama = new HttpListener(); var port = Random.Shared.Next(40001, 60000); ollama.Prefixes.Add($"http://localhost:{port}/"); ollama.Start();
        _ = Task.Run(async () => { var c = await ollama.GetContextAsync(); var b = Encoding.UTF8.GetBytes("{\"error\":\"pull model manifest: file does not exist\"}\n"); await c.Response.OutputStream.WriteAsync(b); c.Response.Close(); });
        var part = new ModelPart("Преподаватель", 100, "gemma4:12b", _ => Task.FromResult(new Uri($"http://localhost:{port}/")));
        var e = await Assert.ThrowsAsync<SetupException>(() => part.InstallAsync(new(dir, new(new(files)), new Progress<SetupStep>()), default));
        Assert.Contains("file does not exist", e.Message);
    }

    [Fact]
    public void Installed_model_is_recognized_in_both_layouts()
    {
        var part = new ModelPart("Преподаватель", 100, "gemma4:12b", _ => throw new InvalidOperationException());
        Assert.False(part.IsDone(dir));
        var v2 = Path.Combine(dir, "models", "ollama", "manifests-v2", "ollama.com", "library", "gemma4"); Directory.CreateDirectory(v2); File.WriteAllText(Path.Combine(v2, "12b"), "{}");
        Assert.True(part.IsDone(dir));
    }

    [AvaloniaFact]
    public async Task Setup_screen_waits_for_download_and_retries_after_error()
    {
        var asr = new FakePart("Распознавание речи", 360L << 20) { Fail = true }; var tts = new FakePart("Озвучка VOICEVOX", 2L << 30);
        var vm = new SetupViewModel(new EngineSetup(dir, [asr, tts, new FakePart("Готово", 1) { Done = true }], new(new(files))), NullLogger<SetupViewModel>.Instance);
        var wait = vm.WaitAsync();
        Assert.True(vm.IsVisible); Assert.Equal(2, vm.Parts.Count); Assert.Matches(@"^Скачать, около 2[.,]4 ГБ$", vm.StartText);
        await vm.StartCommand.ExecuteAsync(null); Dispatcher.UIThread.RunJobs();
        Assert.False(wait.IsCompleted); Assert.Equal("Нет связи с huggingface.co.", vm.Error); Assert.Equal("Повторить", vm.StartText); Assert.Equal(SetupState.Failed, vm.Parts[0].State);
        await vm.StartCommand.ExecuteAsync(null); Dispatcher.UIThread.RunJobs();
        Assert.True(wait.IsCompleted); Assert.False(vm.IsVisible); Assert.All(vm.Parts, p => Assert.Equal("готово", p.Text));
        Assert.True(new SetupViewModel(new EngineSetup(dir, [asr], new(new(files))), NullLogger<SetupViewModel>.Instance).WaitAsync().IsCompleted);
    }

    class SyncProgress(List<SetupStep> steps) : IProgress<SetupStep> { public void Report(SetupStep value) { lock (steps) steps.Add(value); } }
}
