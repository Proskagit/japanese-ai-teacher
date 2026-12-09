using System.Diagnostics;
using Avalonia;

namespace JapaneseCompanion.Desktop;

static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Подготовка без окна: для проверки установки на сервере GitHub.
        if (args.Contains("--setup")) return Setup.SetupCli.Run();
        // Две копии спорили бы за микрофон, движки и базу.
        using (new Mutex(true, "JapaneseAITeacher", out bool first)) if (first) { AppPaths.RenameOldData(); AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args); }
        if (App.Restart) Process.Start(Environment.ProcessPath!);
        return 0;
    }
}
