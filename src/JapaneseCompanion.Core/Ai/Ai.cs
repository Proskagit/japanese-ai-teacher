namespace JapaneseCompanion.Core.Ai;

/// <param name="Schema">JSON Schema ответа. Провайдер обязан вернуть JSON по ней.</param>
/// <param name="Blocks">Блоки памяти в запросе, для журнала.</param>
public record AiRequest(string Name, string Instructions, string Input, string Schema, string? Blocks = null);
public record AiResponse(string Json, string Model, int InputTokens, int OutputTokens);

public enum AiError { Unavailable, SignInRequired, NotAllowed, Limit, BadResponse }

/// <summary>Message показывается ученику, поэтому в нём нет токенов, адресов и тела ответа.</summary>
public class AiException(AiError kind, string message, Exception? inner = null) : Exception(message, inner)
{
    public AiError Kind { get; } = kind;
}

public interface IAiProvider
{
    string Id { get; }
    string Title { get; }
    /// <summary>Облачные запросы ограничены дневным лимитом и ведут свободный диалог.</summary>
    bool IsCloud { get; }
    /// <summary>Заранее открыть связь, чтобы первый ответ пришёл быстрее. Ошибки не важны.</summary>
    Task WarmUpAsync(CancellationToken ct) => Task.CompletedTask;
    Task<AiResponse> CompleteAsync(AiRequest request, CancellationToken ct);
}
