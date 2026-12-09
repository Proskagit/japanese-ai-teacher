namespace JapaneseCompanion.Core.Speech;

public enum Gender { Female, Male }

/// <summary>Голоса собеседника. В смену берём только взрослые голоса с обычной речью, остальные можно выбрать вручную.</summary>
public static class PartnerVoices
{
    /// <summary>Не голос, а выбор «разные по очереди».</summary>
    public const int Rotate = -1;

    static readonly Dictionary<string, Gender> Known = new()
    {
        ["四国めたん"] = Gender.Female, ["春日部つむぎ"] = Gender.Female, ["冥鳴ひまり"] = Gender.Female, ["九州そら"] = Gender.Female, ["もち子さん"] = Gender.Female,
        ["玄野武宏"] = Gender.Male, ["青山龍星"] = Gender.Male, ["剣崎雌雄"] = Gender.Male, ["雀松朱司"] = Gender.Male, ["麒ヶ島宗麟"] = Gender.Male
    };

    public static Gender? GenderOf(string speaker) => Known.TryGetValue(speaker, out var g) ? g : null;

    /// <summary>Голос для нового занятия: другого пола, чем в прошлый раз, и не тот же самый.</summary>
    public static Voice? Next(IReadOnlyList<Voice> voices, int? last, Random random)
    {
        var pool = voices.Where(v => v.Gender is not null).ToList(); if (pool.Count == 0) return voices.FirstOrDefault(v => v.Id != Rotate);
        var before = pool.FirstOrDefault(v => v.Id == last);
        var gender = before?.Gender is { } g ? (g == Gender.Female ? Gender.Male : Gender.Female) : random.Next(2) == 0 ? Gender.Female : Gender.Male;
        var choice = pool.Where(v => v.Gender == gender).ToList(); if (choice.Count == 0) choice = [.. pool.Where(v => v.Id != last)]; if (choice.Count == 0) choice = pool;
        return choice[random.Next(choice.Count)];
    }
}
