using JapaneseCompanion.Core.Ai;
using JapaneseCompanion.Core.Speech;
using JapaneseCompanion.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace JapaneseCompanion.Platform;

/// <summary>Всё, что зависит от Windows. Desktop берёт этот класс из Platform.Windows или Platform.Mac, смотря где идёт сборка.</summary>
public static class PlatformSetup
{
    public static IServiceCollection AddPlatform(this IServiceCollection services, string data) => services
        .AddSingleton<ISecretStore>(new Windows.DpapiSecretStore(Path.Combine(data, "secrets"))).AddSingleton<EngineHost, Windows.WindowsEngineHost>()
        .AddSingleton<IAudioRecorder, Windows.MicrophoneRecorder>().AddSingleton<IAudioPlayer, Windows.SpeakerPlayer>();
}
