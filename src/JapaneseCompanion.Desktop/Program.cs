using System.Diagnostics;
using Avalonia;

namespace JapaneseCompanion.Desktop;

static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Две копии спорили бы за микрофон, движки и базу.
        using (new Mutex(true, "JapaneseCompanion", out bool first)) if (first) AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
        if (App.Restart) Process.Start(Environment.ProcessPath!);
    }
}
