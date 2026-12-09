using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace JapaneseCompanion.Desktop.Setup;

/// <summary>Сколько сделано в части: байты, если известны, и что сейчас происходит.</summary>
public record SetupStep(long Done, long Total, string? Status = null);

/// <summary>Что нужно части для работы: папка движков, временная папка внутри неё, загрузчик и отчёт о ходе.</summary>
public record SetupContext(string Engines, Downloader Downloader, IProgress<SetupStep> Progress)
{
    public string Temp => Path.Combine(Engines, "tmp");
}

/// <summary>Одна часть движков: распознавание, озвучка, преподаватель, чтение учебника.</summary>
public abstract class SetupPart(string title, long size, double unpack = 1.1)
{
    public string Title => title;
    /// <summary>Примерный размер загрузки.</summary>
    public long Size => size;
    /// <summary>Сколько места нужно на время установки: архив и распакованное лежат рядом.</summary>
    public long Disk => (long)(size * unpack);
    public abstract bool IsDone(string engines);
    public abstract Task InstallAsync(SetupContext c, CancellationToken ct);

    protected static string Exe => OperatingSystem.IsWindows() ? ".exe" : "";

    protected static async Task RunAsync(string exe, IEnumerable<string> args, IReadOnlyDictionary<string, string>? env, string failure, CancellationToken ct)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        foreach (var (k, v) in env ?? new Dictionary<string, string>()) info.Environment[k] = v;
        using var p = Process.Start(info) ?? throw new SetupException(failure);
        var output = p.StandardOutput.ReadToEndAsync(ct); var error = p.StandardError.ReadToEndAsync(ct);
        try { await p.WaitForExitAsync(ct); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch (InvalidOperationException) { } throw; }
        var text = (await error).Trim(); if (text.Length == 0) text = (await output).Trim();
        if (p.ExitCode != 0) throw new SetupException(failure + (text.Length > 0 ? " " + text.Split('\n')[^1].Trim() : ""));
    }

    /// <summary>tar есть и в Windows 10 1809+, и в macOS; он же читает zip и 7z.</summary>
    protected static Task UnpackAsync(string archive, string dir, CancellationToken ct)
    {
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        var tar = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "tar.exe") : "/usr/bin/tar";
        return RunAsync(tar, ["-xf", archive, "-C", dir], null, $"Не удалось распаковать {Path.GetFileName(archive)}.", ct);
    }

    protected static void Replace(string from, string to)
    {
        if (Directory.Exists(to)) Directory.Delete(to, true);
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        Directory.Move(from, to);
    }
}

/// <summary>Отдельные файлы: модели распознавания.</summary>
public class FilesPart(string title, long size, params (string Url, string Path, string Sha)[] files) : SetupPart(title, size)
{
    public IReadOnlyList<(string Url, string Path, string Sha)> Files => files;
    public override bool IsDone(string engines) => files.All(f => File.Exists(Path.Combine(engines, f.Path)));

    public override async Task InstallAsync(SetupContext c, CancellationToken ct)
    {
        long before = 0;
        foreach (var f in files)
        {
            var file = Path.Combine(c.Engines, f.Path);
            long got = 0; await c.Downloader.GetAsync(f.Url, file, f.Sha, (done, _) => { got = done; c.Progress.Report(new(before + done, Size)); }, ct);
            before += File.Exists(file) ? new FileInfo(file).Length : got;
        }
    }
}

/// <summary>Архив с движком: скачать, распаковать, положить в свою папку.</summary>
public class ArchivePart(string title, long size, string url, string sha, string folder, string marker, bool takeMarkerFolder) : SetupPart(title, size, 2.5)
{
    public string Url => url;
    public override bool IsDone(string engines) => File.Exists(Path.Combine(engines, folder, marker));

    public override async Task InstallAsync(SetupContext c, CancellationToken ct)
    {
        var archive = Path.Combine(c.Temp, folder + ".archive"); var dir = Path.Combine(c.Temp, folder);
        await c.Downloader.GetAsync(url, archive, sha, (done, total) => c.Progress.Report(new(done, total)), ct);
        c.Progress.Report(new(0, 0, "Распаковываю…"));
        await UnpackAsync(archive, dir, ct);
        var root = dir;
        if (takeMarkerFolder)
        {
            var found = Directory.EnumerateFiles(dir, Path.GetFileName(marker), SearchOption.AllDirectories).FirstOrDefault() ?? throw new SetupException($"В архиве {Title} нет нужного файла. Нажмите «Повторить».");
            root = Path.GetDirectoryName(found)!;
        }
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(Path.Combine(root, marker), (UnixFileMode)0b111_101_101);
        Replace(root, Path.Combine(c.Engines, folder));
        File.Delete(archive);
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }
}

/// <summary>
/// Модель для Ollama. Качает сама Ollama, но с VPN в режиме fake-ip она отказывается идти по адресу вида 198.18.x.x
/// за служебными файлами модели. Такие файлы программа скачивает сама и просит Ollama продолжить.
/// </summary>
public partial class ModelPart(string title, long size, string model, Func<CancellationToken, Task<Uri>> startOllama) : SetupPart(title, size)
{
    public const string Registry = "https://registry.ollama.ai";
    string Name => model.Split(':')[0];
    string Tag => model.Split(':') is [_, var t] ? t : "latest";

    public override bool IsDone(string engines)
    {
        var models = Path.Combine(engines, "models", "ollama");
        return File.Exists(Path.Combine(models, "manifests-v2", "ollama.com", "library", Name, Tag)) || File.Exists(Path.Combine(models, "manifests", "registry.ollama.ai", "library", Name, Tag));
    }

    [GeneratedRegex(@"blobs/sha256/[0-9a-f]{2}/([0-9a-f]{64})")] private static partial Regex Blob();

    /// <summary>Файл, за которым Ollama не пошла из-за адреса. null — ошибка другая.</summary>
    public static string? BlockedBlob(string error) =>
        error.Contains("redirect target not allowed") || error.Contains("non-public") ? Blob().Match(error) is { Success: true } m ? m.Groups[1].Value : null : null;

    public override async Task InstallAsync(SetupContext c, CancellationToken ct)
    {
        c.Progress.Report(new(0, 0, "Запускаю Ollama…"));
        var address = await startOllama(ct);
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = address, Timeout = Timeout.InfiniteTimeSpan };
        var fetched = new HashSet<string>();
        while (true)
        {
            var error = await PullAsync(http, c, ct);
            if (error is null) return;
            if (BlockedBlob(error) is not { } blob || !fetched.Add(blob)) throw new SetupException($"Ollama не смогла скачать модель: {error}");
            var file = Path.Combine(c.Engines, "models", "ollama", "blobs", "sha256-" + blob);
            c.Progress.Report(new(0, 0, "Обхожу ограничение VPN…"));
            await c.Downloader.GetAsync($"{Registry}/v2/library/{Name}/blobs/sha256:{blob}", file, blob, (_, _) => { }, ct);
        }
    }

    async Task<string?> PullAsync(HttpClient http, SetupContext c, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/pull") { Content = new StringContent(JsonSerializer.Serialize(new { model, stream = true }), Encoding.UTF8, "application/json") };
        using var r = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        using var reader = new StreamReader(await r.Content.ReadAsStreamAsync(ct));
        var parts = new Dictionary<string, (long Done, long Total)>();
        string? last = null;
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (line.Length == 0) continue;
            using var doc = JsonDocument.Parse(line); var e = doc.RootElement;
            if (e.TryGetProperty("error", out var err)) return err.GetString() ?? "ошибка без текста";
            last = e.TryGetProperty("status", out var s) ? s.GetString() : last;
            if (e.TryGetProperty("digest", out var d) && e.TryGetProperty("total", out var t))
                parts[d.GetString()!] = (e.TryGetProperty("completed", out var done) ? done.GetInt64() : 0, t.GetInt64());
            c.Progress.Report(new(parts.Values.Sum(p => p.Done), Math.Max(parts.Values.Sum(p => p.Total), Size)));
        }
        if (!r.IsSuccessStatusCode) return $"код {(int)r.StatusCode}";
        return last == "success" ? null : "загрузка оборвалась";
    }
}

/// <summary>Чтение учебника: Python и NDLOCR-Lite через uv, версии пакетов из файла рядом с программой.</summary>
public class OcrPart(string title, long size, string requirements, string uvUrl, string uvSha) : SetupPart(title, size, 2)
{
    public override bool IsDone(string engines)
    {
        var stamp = Path.Combine(engines, "ndlocr", "installed.txt");
        return File.Exists(stamp) && File.ReadAllText(stamp) == File.ReadAllText(requirements);
    }

    public override async Task InstallAsync(SetupContext c, CancellationToken ct)
    {
        var archive = Path.Combine(c.Temp, "uv.archive"); var dir = Path.Combine(c.Temp, "uv");
        await c.Downloader.GetAsync(uvUrl, archive, uvSha, (done, total) => c.Progress.Report(new(done, total)), ct);
        await UnpackAsync(archive, dir, ct);
        var uv = Directory.EnumerateFiles(dir, "uv" + Exe, SearchOption.AllDirectories).First();
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(uv, (UnixFileMode)0b111_101_101);
        var ocr = Path.Combine(c.Engines, "ndlocr");
        var python = OperatingSystem.IsWindows() ? Path.Combine(ocr, "Scripts", "python.exe") : Path.Combine(ocr, "bin", "python");
        // Python тоже кладём к движкам: при удалении он уйдёт вместе с ними.
        var env = new Dictionary<string, string> { ["UV_PYTHON_INSTALL_DIR"] = Path.Combine(c.Engines, "python"), ["UV_CACHE_DIR"] = Path.Combine(c.Temp, "uv-cache"), ["UV_NO_CONFIG"] = "1" };
        if (Directory.Exists(ocr)) Directory.Delete(ocr, true);
        c.Progress.Report(new(0, 0, "Ставлю Python…"));
        await RunAsync(uv, ["venv", "--quiet", "--python", "3.12", ocr], env, "Не удалось поставить Python.", ct);
        c.Progress.Report(new(0, 0, "Ставлю NDLOCR-Lite, это несколько минут…"));
        await RunAsync(uv, ["pip", "install", "--quiet", "--python", python, "-r", requirements], env, "Не удалось поставить NDLOCR-Lite.", ct);
        File.Copy(requirements, Path.Combine(ocr, "installed.txt"), true);
        Directory.Delete(dir, true); File.Delete(archive);
    }
}

/// <summary>Всё, что программа скачивает при первом запуске. Адреса и SHA-256 закреплены, как раньше в скриптах установки.</summary>
public class EngineSetup(string engines, IReadOnlyList<SetupPart> parts, Downloader downloader)
{
    const long MB = 1L << 20, GB = 1L << 30;
    public string Engines => engines;
    public IReadOnlyList<SetupPart> Parts => parts;
    public IReadOnlyList<SetupPart> Missing() => [.. parts.Where(p => !p.IsDone(engines))];
    public Downloader Downloader => downloader;

    /// <summary>Свободное место на диске с движками, байты.</summary>
    public long FreeSpace()
    {
        Directory.CreateDirectory(engines);
        return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(engines))!).AvailableFreeSpace;
    }

    public static EngineSetup Create(AppPaths paths, string model, Func<CancellationToken, Task<Uri>> startOllama)
    {
        bool win = OperatingSystem.IsWindows();
        const string hf = "https://huggingface.co/reazon-research/reazonspeech-k2-v2/resolve/main", ru = "https://huggingface.co/alphacep/vosk-model-small-ru/resolve/main", wh = "https://huggingface.co/csukuangfj/sherpa-onnx-whisper-base/resolve/main";
        static string Asr(params string[] p) => Path.Combine(["models", "asr", .. p]);
        // Русские слова внутри японской фразы: Vosk small ru (Apache-2.0) и определитель языка Whisper base (MIT).
        var list = new List<SetupPart>
        {
            new FilesPart("Распознавание речи", 360 * MB,
                ($"{hf}/encoder-epoch-99-avg-1.int8.onnx", Asr("reazon", "encoder-epoch-99-avg-1.int8.onnx"), "2C7BD08A8A99F9DDD0D9E458456577B1F6279214E51426F114F9ECED44C54E1D"),
                ($"{hf}/decoder-epoch-99-avg-1.onnx", Asr("reazon", "decoder-epoch-99-avg-1.onnx"), "58B18211AE06265466BFA17172DAB574DF94F76C8BCB61A3640C28BA860E4124"),
                ($"{hf}/joiner-epoch-99-avg-1.int8.onnx", Asr("reazon", "joiner-epoch-99-avg-1.int8.onnx"), "49CC7EA1D3D35A40A27442DB5E89996DA64BF0E683A903DCE76E99E57A12E4DE"),
                ($"{hf}/tokens.txt", Asr("reazon", "tokens.txt"), "2C3AC659818A48A0C04010E0593BBC4D7C8A24A054340B01131499C05FD52DEF"),
                ($"{ru}/am/encoder.int8.onnx", Asr("ru", "encoder.int8.onnx"), "75653125BF3621D86A2B140FFD84A1C3B7610FC8CD49F2B6D70CF5786BE0D085"),
                ($"{ru}/am/decoder.int8.onnx", Asr("ru", "decoder.int8.onnx"), "435752764FB93C3E3E8D2537B9D008700114C7E126461E7808DE30EF4AED4696"),
                ($"{ru}/am/joiner.int8.onnx", Asr("ru", "joiner.int8.onnx"), "A93E0AFC2C82E94D366157B4A8B5F4CBA6973DDEA8F36AC94010B430BE7823F1"),
                ($"{ru}/lang/tokens.txt", Asr("ru", "tokens.txt"), "93BBBC0BAE6B78C0BBB743D4AA9FDED3BB5FF3AAC5F0200E3A769A5A05E0FDF6"),
                ($"{wh}/base-encoder.int8.onnx", Asr("lang", "base-encoder.int8.onnx"), "0B8FB1304B6109976038EFFF5ACE81720E00386F3FF6B54EE8C75291CA0A1E11"),
                ($"{wh}/base-decoder.int8.onnx", Asr("lang", "base-decoder.int8.onnx"), "9759D217388A01B3A4C7C15533201067B48AE819C4DAAFC8624E64B9409DC02D")),
            // Файл .vvpp — обычный zip с движком; для Mac движок лежит в 7z.
            win ? new ArchivePart("Озвучка VOICEVOX", 2 * GB, "https://github.com/VOICEVOX/voicevox_engine/releases/download/0.26.2/voicevox_engine-windows-cpu-0.26.2.vvpp", "82B65585A733AFC8BC8FE48AF998F0145AF88936835FF6CE73DC7254CA74A5D2", "voicevox", "run.exe", true)
                : new ArchivePart("Озвучка VOICEVOX", 1900 * MB, "https://github.com/VOICEVOX/voicevox_engine/releases/download/0.26.2/voicevox_engine-macos-arm64-0.26.2.7z.001", "60AA5610682960AA74E4F1ABC17A1D014C67CD569F116A37E65E6ED0BF6EB1FD", "voicevox", "run", true),
            win ? new ArchivePart("Ollama", 1700 * MB, "https://github.com/ollama/ollama/releases/download/v0.40.21/ollama-windows-amd64.zip", "FA72024C5EFEA1161A595D09838E045F2A100FEB8AB0C01F4D5B3C9D92C64130", "ollama", "ollama.exe", false)
                : new ArchivePart("Ollama", 100 * MB, "https://github.com/ollama/ollama/releases/download/v0.40.21/ollama-darwin.tgz", "F6EB3742FAFA6ED9BFE337DDCB8047A4FC369BB75F4EB4097761624E19C012AC", "ollama", "ollama", false),
            new ModelPart($"Преподаватель: модель {model}", 7500 * MB, model, startOllama),
        };
        // Файл версий кладёт сборка программы; при запуске из исходников его нет, и чтение учебника ставится вручную.
        var requirements = new[] { Path.Combine(AppContext.BaseDirectory, "ndlocr-requirements.txt"), Path.Combine(AppContext.BaseDirectory, "..", "Resources", "ndlocr-requirements.txt") }.FirstOrDefault(File.Exists);
        if (requirements is not null)
            list.Add(win ? new OcrPart("Чтение страниц учебника", 500 * MB, requirements, "https://github.com/astral-sh/uv/releases/download/0.13.13/uv-x86_64-pc-windows-msvc.zip", "B656D0FEE47BFAC6D2656743C74131B248AAADCFA7359FA0B0C05B07D8ED576A")
                : new OcrPart("Чтение страниц учебника", 500 * MB, requirements, "https://github.com/astral-sh/uv/releases/download/0.13.13/uv-aarch64-apple-darwin.tar.gz", "9E859AB62A9AD9A37AD8F33BB6982FD1529F1D6CD166355B77EB30FEC703A5E5"));
        return new(paths.Engines, list, new(new HttpClient { Timeout = TimeSpan.FromMinutes(2) }));
    }
}
