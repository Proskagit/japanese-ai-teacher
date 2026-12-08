using JapaneseCompanion.Core.Learning;

namespace JapaneseCompanion.Desktop.ViewModels;

public class ProgressViewModel(MemorySnapshot memory, IReadOnlyList<PointState> points)
{
    public string Totals => $"Дней занятий: {memory.Days}, сказано фраз: {memory.Phrases}, освоено навыков: {memory.Skills.Count(s => s.Status == SkillStatus.Mastered)} из {memory.Skills.Count}";
    public IReadOnlyList<SkillItem> Skills { get; } = [.. memory.Skills.Select(s => new SkillItem(s))];
    public IReadOnlyList<SkillItem> Weak { get; } = [.. memory.Skills.Where(s => s.Status == SkillStatus.Weak).Select(s => new SkillItem(s))];
    public IReadOnlyList<PointItem> Points { get; } = [.. points.Select(p => new PointItem(p))];
    public IReadOnlyList<WordItem> Words { get; } = [.. memory.Words.Select(w => new WordItem(w))];
}

public record SkillItem(SkillState State)
{
    public string Title => State.Skill.Title;
    public string Lesson => $"Урок {State.Skill.Lesson}";
    public string Status => State.Status switch { SkillStatus.Unseen => "ещё не встречалось", SkillStatus.Mastered => "освоено", SkillStatus.Weak => "повторить", _ => "в работе" }
        + (State.Status == SkillStatus.Unseen ? "" : $" (верно {State.Successes}, ошибок {State.Errors})");
    public string? Example => State.LastError is { } e ? $"Вы сказали: {e.Said} → {e.Better}" : null;
}

public record PointItem(PointState State)
{
    public string Lesson => $"Урок {State.Point.Lesson}";
    public string Title => State.Point.Title;
    public string Status => State.Status switch { PointStatus.Known => "знаете", PointStatus.Partial => "частично", PointStatus.Repeat => "повторить", _ => "ещё не проверяли" };
}

public record WordItem(WordState State)
{
    public string Word => State.Word.Word;
    public string Ru => State.Word.Ru + (State.Word.FromAi ? " (перевод AI)" : "");
    public string Uses => State.Uses == 0 ? "ещё не говорили" : $"сказали: {State.Uses}";
}
