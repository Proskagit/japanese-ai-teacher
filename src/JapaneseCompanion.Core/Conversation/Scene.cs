namespace JapaneseCompanion.Core.Conversation;

/// <param name="Ja">Обычная запись с кандзи: для озвучки.</param>
/// <param name="Kana">Кана с пробелами между словами: для экрана.</param>
public record Phrase(string Ja, string Kana, string Ru)
{
    public static Phrase operator +(Phrase a, Phrase b) => new(a.Ja + b.Ja, $"{a.Kana} {b.Kana}", $"{a.Ru} {b.Ru}");
}

/// <param name="When">Для модели: в каком случае собеседник говорит эту реплику.</param>
/// <param name="Question">На что отвечает ученик. У последней реплики — прощание.</param>
/// <param name="Hint">Пример ответа ученика.</param>
/// <param name="Note">Пояснение выражений вне уроков 1–6.</param>
/// <param name="Next">Возможные продолжения. Пусто — конец сцены.</param>
public record Line(string Id, string When, Phrase? Lead, Phrase Question, Phrase? Hint, string? Note, params string[] Next)
{
    public Phrase Full => Lead is null ? Question : Lead + Question;
}

/// <summary>Ответ на встречный вопрос ученика. После него собеседник повторяет свой вопрос.</summary>
/// <param name="Cue">Регулярное выражение по фразе ученика хираганой, без пробелов и знаков.</param>
public record Aside(string Id, string Cue, Phrase Answer);

/// <param name="Asides">Проверяются по порядку.</param>
public record Scene(string Id, string Title, string Goal, string Partner, Line[] Lines, Aside[] Asides)
{
    public Line First => Lines[0];
    /// <summary>Своя сцена ученика: без подготовленных реплик, разговор свободный.</summary>
    public bool IsFree => Id == Scenes.FreeId || Id.StartsWith(CustomScene.Prefix);
    public Line Find(string id) => Lines.First(l => l.Id == id);
}
