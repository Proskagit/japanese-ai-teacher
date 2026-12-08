using System.Diagnostics;
using System.Text.Json.Nodes;
using JapaneseCompanion.Core.Textbook;

namespace JapaneseCompanion.Infrastructure.Textbook;

public interface IPageOcr
{
    /// <param name="folder">Картинки с именами вида 0064.jpg.</param>
    Task<IReadOnlyList<OcrPage>> ReadAsync(string folder, IProgress<int> done, CancellationToken ct);
}

/// <summary>NDLOCR-Lite (Национальная парламентская библиотека Японии, CC BY 4.0). Нужен только при импорте, работает на процессоре.</summary>
public class NdlOcr(string dir) : IPageOcr
{
    public async Task<IReadOnlyList<OcrPage>> ReadAsync(string folder, IProgress<int> done, CancellationToken ct)
    {
        var python = OperatingSystem.IsWindows() ? Path.Combine(dir, "Scripts", "python.exe") : Path.Combine(dir, "bin", "python");
        if (!File.Exists(python)) throw new TextbookException($"Не найден распознаватель страниц: {python}");
        var output = Directory.CreateDirectory(Path.Combine(folder, "out")).FullName;
        var info = new ProcessStartInfo(python) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "-X", "utf8", "-c", "import cli; cli.main()", "--sourcedir", folder, "--output", output, "--json-only" }) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        var log = p.StandardOutput.ReadToEndAsync(ct); var errors = p.StandardError.ReadToEndAsync(ct);
        try
        {
            var exit = p.WaitForExitAsync(ct);
            while (await Task.WhenAny(exit, Task.Delay(500, ct)) != exit) { ct.ThrowIfCancellationRequested(); done.Report(Directory.GetFiles(output, "*.json").Length); }
            await exit;
        }
        finally { if (!p.HasExited) { p.Kill(true); await p.WaitForExitAsync(CancellationToken.None); } }
        await log;
        if (p.ExitCode != 0) throw new TextbookException("Распознавание страниц остановилось с ошибкой. Подробности в журнале.", new InvalidOperationException(await errors));
        return [.. Directory.GetFiles(output, "*.json").Order().Select(Read)];
    }

    static OcrPage Read(string file)
    {
        var json = JsonNode.Parse(File.ReadAllText(file))!; double w = (double)json["imginfo"]!["img_width"]!, h = (double)json["imginfo"]!["img_height"]!;
        return new(int.Parse(Path.GetFileNameWithoutExtension(file)), [.. json["contents"]!.AsArray().SelectMany(b => b!.AsArray()).Select(l =>
        {
            var box = l!["boundingBox"]!.AsArray().Select(c => ((double)c![0]!, (double)c[1]!)).ToList(); double x = box.Min(c => c.Item1), y = box.Min(c => c.Item2);
            return new OcrLine((string)l["text"]!, x / w, y / h, (box.Max(c => c.Item1) - x) / w, (box.Max(c => c.Item2) - y) / h, (double)l["confidence"]!);
        })]);
    }
}
