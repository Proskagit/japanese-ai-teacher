using System.Text;
using JapaneseCompanion.Core.Conversation;

namespace JapaneseCompanion.Core.Learning;

/// <param name="Blocks">Что вошло в запрос, для журнала.</param>
public record DialogueContext(string Text, string Blocks);

/// <summary>Собирает для облачного диалога только нужное: до 3 слабых мест, до 5 слов, последние 8 реплик. Лишнее сокращается: слова, старые реплики, слабые места.</summary>
public static class ContextBuilder
{
    public const int MaxTokens = 3500, MaxTurns = 8, MaxWeak = 3, MaxWords = 5;

    /// <summary>Оценка с запасом: точный счётчик у каждой модели свой.</summary>
    public static int Estimate(string s) => (int)Math.Ceiling(s.Sum(c => c < 128 ? 0.4 : c < 0x3000 ? 0.6 : 1.2));

    public static DialogueContext Build(IEnumerable<Turn> history, MemorySnapshot? memory, int budget)
    {
        var turns = history.TakeLast(MaxTurns).Select(t => (t.Role == TurnRole.Partner ? "Ты: " : "Ученик: ") + t.Kana).ToList();
        var weak = memory?.Skills.Where(s => s.Status == SkillStatus.Weak).OrderByDescending(s => s.LastError!.Day).Take(MaxWeak).Select(s => $"{s.Skill.Title} (сказал «{s.LastError!.Said}», верно «{s.LastError.Better}»)").ToList() ?? [];
        var words = memory?.Words.Where(w => w.Uses < 3).OrderByDescending(w => w.Word.LastLookupAt).Take(MaxWords).Select(w => $"{w.Word.Word} - {w.Word.Ru}").ToList() ?? [];
        while (true)
        {
            var sb = new StringBuilder();
            if (weak.Count > 0) sb.Append("Слабые места ученика: ").AppendJoin("; ", weak).Append('\n');
            if (words.Count > 0) sb.Append("Слова, которые он учит: ").AppendJoin("; ", words).Append('\n');
            sb.Append("\nПоследние реплики:\n"); foreach (var t in turns) sb.Append(t).Append('\n');
            var text = sb.ToString();
            if (Estimate(text) <= budget || turns.Count + weak.Count + words.Count == 0) return new(text, $"turns:{turns.Count} weaknesses:{weak.Count} words:{words.Count}");
            if (words.Count > 0) words.RemoveAt(words.Count - 1); else if (turns.Count > 1) turns.RemoveAt(0); else if (weak.Count > 0) weak.RemoveAt(weak.Count - 1); else turns.Clear();
        }
    }
}
