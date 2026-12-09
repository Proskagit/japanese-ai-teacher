using JapaneseCompanion.Core.Ai;
using JapaneseCompanion.Core.Speech;
using JapaneseCompanion.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace JapaneseCompanion.Platform;

/// <summary>Всё, что зависит от macOS. Desktop берёт этот класс из Platform.Windows или Platform.Mac, смотря где идёт сборка.</summary>
public static class PlatformSetup
{
    public static IServiceCollection AddPlatform(this IServiceCollection services, string data) => services
        .AddSingleton<ISecretStore>(new Mac.KeychainSecretStore()).AddSingleton<EngineHost, Mac.MacEngineHost>()
        .AddSingleton<IAudioRecorder, Mac.MacMicrophone>().AddSingleton<IAudioPlayer, Mac.MacSpeaker>();
}
