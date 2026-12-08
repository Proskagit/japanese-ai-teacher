namespace JapaneseCompanion.Core.Learning;

public enum Grade { Again = 1, Hard, Good, Easy }

/// <summary>Карточка слова для интервального повторения.</summary>
public class ReviewCard
{
    /// <summary>Слово хираганой без знаков.</summary>
    public required string Key { get; set; }
    public required string Word { get; set; }
    public required string Ru { get; set; }
    public double Stability { get; set; }
    public double Difficulty { get; set; }
    public DateTime Due { get; set; }
    public DateTime? LastAt { get; set; }
    /// <summary>0 — слово ещё не показывали.</summary>
    public int Reps { get; set; }
    public int Lapses { get; set; }
}

public interface IReviewStore
{
    /// <summary>Карточки со сроком до указанного времени, сначала самые просроченные.</summary>
    Task<IReadOnlyList<ReviewCard>> DueAsync(DateTime until);
    Task<ReviewCard?> FindAsync(string key);
    Task<HashSet<string>> KeysAsync();
    Task SaveAsync(ReviewCard card);
}

/// <summary>FSRS-5 со стандартными весами. Срок — день, когда вероятность вспомнить падает до 90%.</summary>
public static class Fsrs
{
    static readonly double[] W = [0.40255, 1.18385, 3.173, 15.69105, 7.1949, 0.5345, 1.4604, 0.0046, 1.54575, 0.1192, 1.01925, 1.9395, 0.11, 0.29605, 2.2698, 0.2315, 2.9898, 0.51655, 0.6621];
    const int MaxDays = 365;

    static double FirstDifficulty(Grade g) => Math.Clamp(W[4] - Math.Exp(W[5] * ((int)g - 1)) + 1, 1, 10);

    public static void Apply(ReviewCard c, Grade g, DateTime now)
    {
        if (c.Reps == 0 || c.LastAt is not { } last) (c.Stability, c.Difficulty) = (W[(int)g - 1], FirstDifficulty(g));
        else
        {
            double days = Math.Max((now - last).TotalDays, 0), s = c.Stability, d = c.Difficulty, r = Math.Pow(1 + 19.0 / 81 * days / s, -0.5);
            c.Stability = days < 0.5 ? s * Math.Exp(W[17] * ((int)g - 3 + W[18]))
                : g == Grade.Again ? Math.Min(s, W[11] * Math.Pow(d, -W[12]) * (Math.Pow(s + 1, W[13]) - 1) * Math.Exp(W[14] * (1 - r)))
                : s * (1 + Math.Exp(W[8]) * (11 - d) * Math.Pow(s, -W[9]) * (Math.Exp(W[10] * (1 - r)) - 1) * (g == Grade.Hard ? W[15] : g == Grade.Easy ? W[16] : 1));
            c.Difficulty = Math.Clamp(W[7] * FirstDifficulty(Grade.Easy) + (1 - W[7]) * (d - W[6] * ((int)g - 3) * (10 - d) / 9), 1, 10);
            if (g == Grade.Again) c.Lapses++;
        }
        c.Stability = Math.Max(c.Stability, 0.01); c.Reps++; c.LastAt = now; c.Due = now.AddDays(Math.Clamp(Math.Round(c.Stability), 1, MaxDays));
    }
}
