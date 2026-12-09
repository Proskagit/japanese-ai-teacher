using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Core.Speech;

public class VoiceTests
{
    static readonly Voice[] Voices = [new(2, "Shikoku Metan", "", Gender.Female), new(8, "Kasukabe Tsumugi", "", Gender.Female), new(11, "Kurono Takehiro", "", Gender.Male), new(3, "Zundamon", "")];

    [Fact]
    public void Voices_alternate_between_women_and_men()
    {
        var random = new Random(1); int? last = null; var genders = new List<Gender?>();
        for (int i = 0; i < 10; i++) { var v = PartnerVoices.Next(Voices, last, random)!; Assert.NotEqual(3, v.Id); genders.Add(v.Gender); last = v.Id; }
        for (int i = 1; i < genders.Count; i++) Assert.NotEqual(genders[i - 1], genders[i]);
        Assert.Contains(Enumerable.Range(0, 50).Select(_ => PartnerVoices.Next(Voices, 11, random)!.Id), id => id == 8);
    }

    [Fact]
    public void Odd_lists_still_give_a_voice()
    {
        Assert.Null(PartnerVoices.Next([], null, new()));
        Assert.Equal(3, PartnerVoices.Next([new(3, "Zundamon", "")], null, new())!.Id);
        Assert.Equal(2, PartnerVoices.Next([Voices[0]], 2, new())!.Id);
        Assert.Equal(Gender.Male, PartnerVoices.GenderOf("玄野武宏")); Assert.Null(PartnerVoices.GenderOf("ずんだもん"));
    }

    [Fact]
    public void Free_dialogue_knows_partner_gender()
    {
        Assert.Contains("Ты женщина", Prompts.Free(Scenes.Cafe, [], "はい", null, Gender.Female).Input);
        Assert.DoesNotContain("Ты ", Prompts.Free(Scenes.Cafe, [], "はい").Input.Split('\n')[1]);
    }
}
