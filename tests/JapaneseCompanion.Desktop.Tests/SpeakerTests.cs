using JapaneseCompanion.Core.Speech;

[Trait("Category", "Real")]
public class SpeakerTests
{
    public static bool Enabled => RealEngineTests.Enabled;

    [Fact(Skip = "Нужно звуковое устройство: JC_REAL=1", SkipUnless = nameof(Enabled))]
    public async Task Speaker_plays_to_the_end_and_stops_on_request()
    {
        var player = new JapaneseCompanion.Platform.Windows.SpeakerPlayer(); var silence = new AudioClip(new byte[24000 * 2 * 3], 24000);
        await player.PlayAsync(new(new byte[24000], 24000), default).WaitAsync(TimeSpan.FromSeconds(3));
        using var cts = new CancellationTokenSource(300); await player.PlayAsync(silence, cts.Token).WaitAsync(TimeSpan.FromSeconds(1.5));
    }
}
