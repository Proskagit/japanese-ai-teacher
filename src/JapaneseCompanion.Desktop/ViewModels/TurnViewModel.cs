using CommunityToolkit.Mvvm.ComponentModel;
using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Core.Japanese;
using JapaneseCompanion.Core.Learning;

namespace JapaneseCompanion.Desktop.ViewModels;

public partial class TurnViewModel(Turn turn, MainViewModel owner, bool live) : ObservableObject
{
    public Turn Turn => turn;
    public MainViewModel Owner => owner;
    public bool IsPartner => turn.Role == TurnRole.Partner;
    public bool IsLearner => !IsPartner;
    public string Kana => turn.Kana;
    public string? Ru => turn.Ru;
    /// <summary>Русская строка задания: её видно и при выключенном переводе.</summary>
    public string? Cue => IsPartner && turn.Kana.Length == 0 && !string.IsNullOrEmpty(turn.Ru) ? turn.Ru : null;
    public bool HasJapanese => turn.Kana.Length > 0;
    public string? TaskTitle => turn.Task is { } t ? Readable(t.Split('\n', 2)[0]) : null;
    /// <summary>У заданий курса здесь был бы только пример, его показывает отдельный блок.</summary>
    public string? TaskText => point is null && turn.Task?.Split('\n', 2) is [_, var rest] ? Readable(owner.ShowRu ? rest : WithoutTranslation(rest)) : null;

    /// <summary>Без перевода: строки «Перевод AI» и перевод примеров в обзоре урока («   かな — перевод»).</summary>
    public static string WithoutTranslation(string text) => string.Join('\n', text.Split('\n').Where(l => !l.StartsWith(LessonPractice.Translation)).Select(l => ExampleLine().Replace(l, "$1")));
    [System.Text.RegularExpressions.GeneratedRegex(@"^(   [^а-яА-ЯёЁ]+?) — .*$")] private static partial System.Text.RegularExpressions.Regex ExampleLine();
    string Readable(string s) => owner.ShowRomaji ? PhraseDiff.WithRomaji(s) : s;

    readonly CoursePoint? point = turn.Role == TurnRole.Partner && turn.Step?[0] == 'x' ? Course.Point(CoursePlan.PointId(turn.Step)) : null;
    public bool HasSample => point is not null;
    (IReadOnlyList<TextPart> Wrong, IReadOnlyList<TextPart> Right) Sample => point is null ? ([], []) : point.IsFix ? PhraseDiff.Compare(point.Sample.Cue, point.Sample.Answers[0]) : ([new(point.Sample.Cue, false)], [new(point.Sample.Answers[0], false)]);
    public IReadOnlyList<TextPart> SampleCue => Sample.Wrong;
    public IReadOnlyList<TextPart> SampleAnswer => Sample.Right;
    public string? SampleRomaji => point is null ? null : (point.Sample.Ru.Length > 0 ? PhraseDiff.Romaji(point.Sample.Cue) + " → " : "") + PhraseDiff.Romaji(point.Sample.Answers[0]);
    public string? SampleRu => point?.Sample.Ru;
    public bool ShowSampleRu => owner.ShowRu && !string.IsNullOrEmpty(SampleRu);
    public bool CanContinue => live && owner.CanContinue(turn);
    public bool CanGiveUp => live && owner.CanGiveUp(turn);
    public string? Note => turn.Note;
    /// <summary>Только для реплик собеседника: в них есть пробелы, по которым узнаются частицы.</summary>
    public string? Romaji => IsPartner ? PhraseDiff.Romaji(turn.Kana) : null;
    public bool CanRetry => live && turn.Status == TurnStatus.Pending && !owner.IsBusy;
    public bool CanRedo => live && owner.CanRedo(turn);
    public bool IsRetried => turn.Retried;
    public string? Source => turn.Source is { } s ? turn.Step is null ? $"Вопрос AI по учебнику: {s}" : $"Учебник: {s} · объяснение и задания составлены для приложения" : null;
    /// <summary>Кнопка страницы: «Стр. 48», если печатный номер известен.</summary>
    public string PageText => turn.Source is { } s && System.Text.RegularExpressions.Regex.Match(s, @"с\. (\d+)") is { Success: true } m ? $"Стр. {m.Groups[1].Value}" : "Страница";
    public string PlayText => owner.PlayingText is { } p && p == turn.Ja ? "Стоп" : "Слушать";
    public void PlayingChanged() => OnPropertyChanged(nameof(PlayText));
    public string? HintKana => turn.HintKana;
    public string? HintRomaji => turn.HintKana is { } h ? PhraseDiff.Romaji(h) : null;
    public string HintRu => $"— {turn.HintRu}";
    public bool HasHint => live && turn.HintKana is not null;
    [ObservableProperty] public partial bool ShowHint { get; set; }
    partial void OnShowHintChanged(bool value) => HintSeen = true;
    public bool HintSeen { get; private set; }

    public bool IsGood => turn.Verdict is "correct" or "natural_variant";
    public bool IsDoubt => VerdictText is not null && !IsGood;
    public bool HasCorrection => turn.Verdict is "minor_error" or "understandable_unnatural" or DialogueService.HelpVerdict && turn.Recommended is not null;
    public string? Recommended => turn.Recommended;
    public string? RecommendedRomaji => turn.Recommended is { } r ? PhraseDiff.Romaji(r) : null;
    (IReadOnlyList<TextPart> Wrong, IReadOnlyList<TextPart> Right) Correction => HasCorrection && !GaveUp && !turn.Disputed ? PhraseDiff.Compare(turn.Kana, turn.Recommended!) : ([new(turn.Kana, false)], [new(turn.Recommended ?? "", false)]);
    /// <summary>Фраза ученика: ошибочные слова выделены.</summary>
    public IReadOnlyList<TextPart> Said => Correction.Wrong;
    public IReadOnlyList<TextPart> Better => Correction.Right;
    public string? Explanation => IsDoubt ? turn.Explanation : null;
    public string ExplanationSource => GaveUp ? "" : "Объяснение AI, не из учебника";
    bool GaveUp => turn.Step is not null && turn.Kana == CourseRunner.GiveUp;
    public bool CanDispute => (IsDoubt && !GaveUp && turn.Verdict != DialogueService.HelpVerdict) || turn.Disputed;
    public string DisputeText => turn.Disputed ? "Вернуть оценку" : "Это не ошибка";
    public string? VerdictText => turn.Disputed ? "Вы не согласны с оценкой, в прогресс она не идёт" : GaveUp ? "Верный ответ:" : turn.Verdict switch
    {
        "correct" => "Верно", "natural_variant" => "Верно, естественный вариант", "minor_error" => "Есть ошибка", "understandable_unnatural" => "Понятно, но обычно говорят иначе",
        "off_topic" => "Не отвечает на вопрос", DialogueService.HelpVerdict => "По-японски это так:", "uncertain" => "AI не уверен в оценке", _ => null
    };

    public void Refresh() => OnPropertyChanged(string.Empty);
}

public record HistoryItem(Session Session)
{
    public string Title => Scenes.Find(Session.SceneId).Title;
    public string Details => $"{Session.StartedAt.ToLocalTime():dd.MM HH:mm}, фраз: {Session.Turns.Count(t => t.Role == TurnRole.Learner)}";
}

public partial class EngineViewModel(string name) : ObservableObject
{
    public string Name => name;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Text), nameof(IsFailed))] public partial EngineState State { get; set; }
    public string Text => State switch { EngineState.Ready => $"{name}: готово", EngineState.Failed => $"{name}: не запустилось", _ => $"{name}: запускается…" };
    public bool IsFailed => State == EngineState.Failed;
}
