using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using JapaneseCompanion.Core.Ai;
using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Core.Learning;
using JapaneseCompanion.Core.Textbook;
using JapaneseCompanion.Core.Speech;
using JapaneseCompanion.Desktop.Setup;
using JapaneseCompanion.Desktop.ViewModels;
using JapaneseCompanion.Desktop.Views;
using JapaneseCompanion.Infrastructure.Ai;
using JapaneseCompanion.Infrastructure.Japanese;
using JapaneseCompanion.Infrastructure.Persistence;
using JapaneseCompanion.Infrastructure.Speech;
using JapaneseCompanion.Infrastructure.Sync;
using JapaneseCompanion.Infrastructure.Textbook;
using JapaneseCompanion.Platform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;

namespace JapaneseCompanion.Desktop;

public class App : Application
{
    /// <summary>JC_MODEL — для проверки установки на сервере, где Gemma 12B не помещается.</summary>
    public static string Model => Environment.GetEnvironmentVariable("JC_MODEL") is { Length: > 0 } m ? m : "gemma4:12b";
    /// <summary>ClientID приложения на oauth.yandex.ru, это не секрет. Пока пусто, раздел Яндекс Диска скрыт.</summary>
    public const string YandexClient = "406a0345c6444605a02d584f0bf02036";
    /// <summary>После закрытия окна запустить программу снова: восстанавливается копия.</summary>
    public static bool Restart { get; set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this); Name = "Japanese AI Teacher";
        // Hiragino рисует кириллицу слишком широко: русские буквы берём из системного шрифта.
        if (OperatingSystem.IsMacOS()) Resources["JapaneseFont"] = new Avalonia.Media.FontFamily("Helvetica Neue, Hiragino Sans");
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var paths = AppPaths.Find();
            Log.Logger = new LoggerConfiguration().WriteTo.File(Path.Combine(paths.Data, "logs", "app-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14).CreateLogger();
            AppDomain.CurrentDomain.UnhandledException += (_, e) => { Log.Fatal(e.ExceptionObject as Exception, "Необработанная ошибка"); Log.CloseAndFlush(); };
            TaskScheduler.UnobservedTaskException += (_, e) => Log.Error(e.Exception, "Ошибка фоновой задачи");
            var services = Services(paths);
            desktop.MainWindow = new MainWindow { DataContext = services.GetRequiredService<MainViewModel>() };
            desktop.Exit += (_, _) => { services.Dispose(); Log.CloseAndFlush(); };
        }
        base.OnFrameworkInitializationCompleted();
    }

    public static ServiceProvider Services(AppPaths paths)
    {
        // Для движков на этом же ПК системный прокси не нужен.
        static HttpClient Local(int port) => new(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = new($"http://127.0.0.1:{port}/"), Timeout = TimeSpan.FromSeconds(60) };
        var db = new AppDbFactory(Path.Combine(paths.Data, "companion.db")); db.Initialize();
        return new ServiceCollection()
            // Журнал HTTP-клиентов не подключён: адреса входа и заголовки в файл не попадают.
            .AddLogging(b => b.AddSerilog())
            .AddSingleton(paths).AddSingleton(db).AddSingleton(TimeProvider.System).AddSingleton(new LocalHttp(Local(11500), Local(50021)))
            .AddSingleton<SettingStore>().AddSingleton<AppSettings>().AddSingleton<IDialogueStore, DialogueStore>().AddSingleton<IMemoryStore, MemoryStore>().AddSingleton<LearningMemory>()
            .AddPlatform(paths.Data)
            .AddSingleton(s => new OllamaProvider(s.GetRequiredService<LocalHttp>().Ollama, Model)).AddSingleton<IAiProvider>(s => s.GetRequiredService<OllamaProvider>())
            .AddSingleton(s => new ChatGptProvider(new HttpClient { Timeout = TimeSpan.FromSeconds(60) }, s.GetRequiredService<ISecretStore>())).AddSingleton<IAiProvider>(s => s.GetRequiredService<ChatGptProvider>())
            .AddSingleton(s => new ReazonSpeech(Path.Combine(paths.Engines, "models", "asr", "reazon"), Path.Combine(paths.Engines, "models", "asr", "ru"), Path.Combine(paths.Engines, "models", "asr", "lang"), ((KanaReader)s.GetRequiredService<IKanaReader>()).IsWord)).AddSingleton<ISpeechToText>(s => s.GetRequiredService<ReazonSpeech>())
            .AddSingleton<ITextToSpeech>(s => new VoicevoxSpeech(s.GetRequiredService<LocalHttp>().Voicevox))
            .AddSingleton<IKanaReader, KanaReader>()
            .AddSingleton<ITextbookStore, TextbookStore>().AddSingleton<IPageOcr>(new NdlOcr(Path.Combine(paths.Engines, "ndlocr"))).AddSingleton(s => new TextbookImporter(s.GetRequiredService<ITextbookStore>(), s.GetRequiredService<IPageOcr>(), s.GetRequiredService<IKanaReader>(), TimeProvider.System, Path.Combine(paths.Data, "textbook"))).AddSingleton<TextbookViewModel>()
            .AddSingleton<IReviewStore, ReviewStore>().AddSingleton<ICustomSceneStore, CustomSceneStore>().AddSingleton<CourseRunner>().AddSingleton<VoiceInput>().AddSingleton<WordLookup>().AddSingleton<DialogueService>().AddSingleton<LocalEngines>().AddSingleton<IEngines>(s => s.GetRequiredService<LocalEngines>()).AddSingleton(s => EngineSetup.Create(paths, Model, s.GetRequiredService<LocalEngines>().StartOllamaAsync)).AddSingleton<SetupViewModel>()
            .AddSingleton<ProgressBackup>().AddSingleton<BackupViewModel>().AddSingleton<ProgressSync>().AddSingleton(s => new YandexDisk(new HttpClient { Timeout = TimeSpan.FromSeconds(100) }, s.GetRequiredService<ISecretStore>(), s.GetRequiredService<ProgressSync>(), YandexClient)).AddSingleton<SyncViewModel>().AddSingleton<SettingsViewModel>().AddSingleton<MainViewModel>()
            .BuildServiceProvider();
    }
}
