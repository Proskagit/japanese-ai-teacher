using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Core.Japanese;
using JapaneseCompanion.Core.Speech;

namespace JapaneseCompanion.Core.Learning;

public enum SkillStatus { Unseen, Learning, Weak, Mastered }

/// <param name="Hinted">Ученик открывал подсказку: успех не доказывает навык.</param>
public record Attempt(string Skill, bool Ok, bool Hinted, DateOnly Day, string Scene, string Said, string? Better);

/// <param name="Successes">Без подсказки.</param>
public record SkillState(Skill Skill, SkillStatus Status, int Successes, int Errors, Attempt? LastError);

/// <summary>Слово, перевод которого смотрел ученик.</summary>
public class SavedWord
{
    public long Id { get; set; }
    /// <summary>Уникален: одно слово записывается один раз, катакана равна хирагане.</summary>
    public required string Key { get; set; }
    public required string Word { get; set; }
    public required string Ru { get; set; }
    public bool FromAi { get; set; }
    public int Lookups { get; set; }
    public DateTime AddedAt { get; set; }
    public DateTime LastLookupAt { get; set; }
}

/// <param name="Uses">В скольких верных фразах ученик сказал это слово.</param>
public record WordState(SavedWord Word, int Uses);
public record MemorySnapshot(IReadOnlyList<SkillState> Skills, IReadOnlyList<WordState> Words, int Days, int Phrases);

public interface IMemoryStore
{
    /// <summary>Все оценённые реплики ученика по порядку, с кодом сцены.</summary>
    Task<IReadOnlyList<(string Scene, Turn Turn)>> LearnerTurnsAsync();
    Task SetDisputedAsync(Turn turn, bool disputed);
    /// <summary>Добавляет слово или обновляет уже записанное.</summary>
    Task SaveWordAsync(string word, string ru, bool fromAi, DateTime now);
    Task<IReadOnlyList<SavedWord>> WordsAsync();
    Task DeleteWordAsync(long id);
}

/// <summary>
/// Память об ученике. Навыки каждый раз вычисляются из сохранённых реплик, поэтому прогресс не может разойтись с историей или задвоиться,
/// а оспоренная оценка сразу перестаёт учитываться.
/// </summary>
public class LearningMemory(IMemoryStore store, IKanaReader kana, TimeProvider time)
{
    public async Task<MemorySnapshot> LoadAsync()
    {
        var turns = await store.LearnerTurnsAsync(); var attempts = turns.SelectMany(t => Attempts(t.Scene, t.Turn)).ToLookup(a => a.Skill);
        var used = turns.Where(t => IsGood(t.Turn)).SelectMany(t => Glossary.Split(kana.Read(t.Turn.Kana)).Select(w => KanaText.Key(w.Lemma)).Distinct()).CountBy(k => k).ToDictionary();
        return new([.. Skills.All.Select(s => Judge(s, [.. attempts[s.Code]]))], [.. (await store.WordsAsync()).Select(w => new WordState(w, used.GetValueOrDefault(w.Key)))],
            turns.Select(t => Day(t.Turn)).Distinct().Count(), turns.Count);
    }

    static bool IsGood(Turn t) => !t.Disputed && t.Verdict is "correct" or "natural_variant";
    DateOnly Day(Turn t) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(t.CreatedAt, time.LocalTimeZone));

    /// <summary>Верная фраза подтверждает все свои навыки. В ошибочной виноваты только навыки, которые появились в исправлении. Остальные оценки на прогресс не влияют.</summary>
    public IEnumerable<Attempt> Attempts(string scene, Turn t)
    {
        bool good = IsGood(t);
        if (t.Disputed || (!good && (t.Verdict != "minor_error" || t.Recommended is null))) return [];
        var codes = Skills.In(kana.Read(t.Kana));
        if (!good) { var better = Skills.In(kana.Read(t.Recommended!)); better.ExceptWith(codes); codes = better; }
        return codes.Select(c => new Attempt(c, good, t.HintUsed, Day(t), scene, t.Kana, t.Recommended));
    }

    /// <summary>Освоено: 5 успехов без подсказки, 3 разных дня, 2 сцены, 80% из последних 10. Слабое место: 2 ошибки из последних 10, пока после них нет 3 успехов подряд.</summary>
    public static SkillState Judge(Skill skill, IReadOnlyList<Attempt> all)
    {
        var counted = all.Where(a => !a.Ok || !a.Hinted).ToList(); var ok = counted.Where(a => a.Ok).ToList(); var last = counted.TakeLast(10).ToList();
        int errors = last.Count(a => !a.Ok), streak = counted.AsEnumerable().Reverse().TakeWhile(a => a.Ok).Count();
        var status = all.Count == 0 ? SkillStatus.Unseen
            : errors >= 2 && streak < 3 ? SkillStatus.Weak
            : ok.Count >= 5 && ok.Select(a => a.Day).Distinct().Count() >= 3 && ok.Select(a => a.Scene).Distinct().Count() >= 2 && errors <= last.Count * 0.2 ? SkillStatus.Mastered
            : SkillStatus.Learning;
        return new(skill, status, ok.Count, counted.Count - ok.Count, counted.LastOrDefault(a => !a.Ok));
    }

    /// <summary>Итог одного занятия.</summary>
    public (IReadOnlyList<Skill> Good, IReadOnlyList<Skill> Repeat) Summary(Session s)
    {
        var all = s.Turns.Where(t => t.Role == TurnRole.Learner).SelectMany(t => Attempts(s.SceneId, t)).ToList(); var bad = all.Where(a => !a.Ok).Select(a => a.Skill).ToHashSet();
        return ([.. Skills.All.Where(k => !bad.Contains(k.Code) && all.Any(a => a.Skill == k.Code))], [.. Skills.All.Where(k => bad.Contains(k.Code))]);
    }

    public Task SetDisputedAsync(Turn t, bool disputed) => store.SetDisputedAsync(t, disputed);
    public Task DeleteWordAsync(SavedWord w) => store.DeleteWordAsync(w.Id);
    public Task RememberAsync(WordMeaning m) => m.Learnable ? store.SaveWordAsync(m.Lemma, m.LemmaRu, m.FromAi, time.GetUtcNow().UtcDateTime) : Task.CompletedTask;
}
