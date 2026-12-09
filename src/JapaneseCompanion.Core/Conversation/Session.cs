namespace JapaneseCompanion.Core.Conversation;

public enum SessionStatus { Active, Finished, Abandoned }
public enum TurnRole { Partner, Learner }
/// <summary>Pending — реплика ученика сохранена, ответа ещё нет.</summary>
public enum TurnStatus { Done, Pending }

public class Session
{
    public long Id { get; set; }
    public required string SceneId { get; set; }
    public required string ProviderId { get; set; }
    /// <summary>Текущая реплика подготовленной сцены.</summary>
    public required string LineId { get; set; }
    /// <summary>Шаги занятия по курсу через «|»; LineId тогда — номер шага. null у сцен.</summary>
    public string? Plan { get; set; }
    public SessionStatus Status { get; set; }
    /// <summary>Голос собеседника в этом занятии. null — выбранный в настройках.</summary>
    public int? Voice { get; set; }
    public Speech.Gender? Gender { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public List<Turn> Turns { get; set; } = [];
}

public class Turn
{
    public long Id { get; set; }
    public long SessionId { get; set; }
    public TurnRole Role { get; set; }
    public TurnStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
    public required string Kana { get; set; }
    /// <summary>Запись с кандзи для озвучки; у ученика — то же, что Kana.</summary>
    public required string Ja { get; set; }
    public string? Ru { get; set; }
    /// <summary>Шаг курса, см. CoursePlan.</summary>
    public string? Step { get; set; }

    // Реплика собеседника
    public string? HintKana { get; set; }
    public string? HintRu { get; set; }
    public string? Note { get; set; }
    /// <summary>Объяснение или задание. Видно всегда.</summary>
    public string? Task { get; set; }
    /// <summary>По какому месту учебника составлен вопрос.</summary>
    public string? Source { get; set; }
    public int? SourcePage { get; set; }

    // Реплика ученика
    /// <summary>Что услышало распознавание до правки. Несовпадение не считается ошибкой ученика.</summary>
    public string? RawAsr { get; set; }
    public string? Verdict { get; set; }
    public string? Recommended { get; set; }
    public string? Explanation { get; set; }
    /// <summary>Перед ответом ученик открыл подсказку.</summary>
    public bool HintUsed { get; set; }
    /// <summary>Реплика сцены, на которую отвечает ученик: сюда возвращает «Ответить заново».</summary>
    public string? LineId { get; set; }
    /// <summary>Ученик ответил на тот же вопрос заново. В разговоре с AI эта попытка не участвует.</summary>
    public bool Retried { get; set; }
    /// <summary>Ученик не согласен с оценкой AI: в прогресс она не идёт.</summary>
    public bool Disputed { get; set; }
}

public class AiCall
{
    public long Id { get; set; }
    public long SessionId { get; set; }
    public required string ProviderId { get; set; }
    public bool IsCloud { get; set; }
    public string? Model { get; set; }
    public required string Operation { get; set; }
    /// <summary>Какие блоки памяти ушли в запрос.</summary>
    public string? Blocks { get; set; }
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    public long Milliseconds { get; set; }
    public string? Error { get; set; }
    public DateTime CreatedAt { get; set; }
}

public interface IDialogueStore
{
    Task AddSessionAsync(Session session);
    Task<Session?> FindActiveAsync();
    Task<Session?> GetAsync(long id);
    Task<IReadOnlyList<Session>> RecentAsync(int count);
    Task AddTurnAsync(Turn turn);
    Task DeleteTurnAsync(Turn turn);
    /// <summary>Одной транзакцией: оценка реплики ученика, ответ собеседника и состояние сцены.</summary>
    Task SaveReplyAsync(Session session, Turn learner, Turn reply);
    /// <summary>Одной транзакцией: убрать ответ собеседника и вернуть сцену к прежнему вопросу.</summary>
    Task RewindAsync(Session session, Turn learner, Turn reply);
    /// <summary>Одной транзакцией: следующая реплика собеседника без ответа ученика.</summary>
    Task AdvanceAsync(Session session, Turn reply);
    Task UpdateSessionAsync(Session session);
    Task AddCallAsync(AiCall call);
    Task<int> CountCloudCallsAsync(DateTime sinceUtc);
}
