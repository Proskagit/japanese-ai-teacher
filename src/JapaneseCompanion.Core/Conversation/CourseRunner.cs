using System.Text.RegularExpressions;
using JapaneseCompanion.Core.Ai;
using JapaneseCompanion.Core.Japanese;
using JapaneseCompanion.Core.Learning;
using JapaneseCompanion.Core.Speech;
using JapaneseCompanion.Core.Textbook;

namespace JapaneseCompanion.Core.Conversation;

/// <summary>Составляет занятие по плану, показывает шаги и проверяет ответы. AI нужен, только если ответ не совпал с известными вариантами.</summary>
public partial class CourseRunner(IMemoryStore memory, IReviewStore reviews, IKanaReader kana, TimeProvider time, ITextbookStore? textbook = null)
{
    /// <summary>Отправляет кнопка «Не знаю».</summary>
    public const string GiveUp = "わかりません";
    [GeneratedRegex(@"\[.*?\]|～|。")] private static partial Regex IndexMarks();
    [GeneratedRegex("（.*?）")] private static partial Regex Brackets();
    DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <returns>null, если для этого занятия нет готового курса.</returns>
    public async Task<string?> PlanAsync(string scene)
    {
        IEnumerable<string>? steps = null;
        if (scene == CoursePlan.Daily) steps = await DailyAsync();
        else if (scene == CoursePlan.Diagnostic) steps = CoursePlan.Check(1, 6);
        else if (scene.StartsWith(CoursePlan.Test)) { int n = int.Parse(scene[CoursePlan.Test.Length..]); steps = CoursePlan.Check(n, n); }
        else if (LessonPractice.Lesson(scene) is { } k && Course.Lesson(k) is { } lesson) steps = CoursePlan.Lesson(lesson);
        return steps is null ? null : string.Join('|', steps);
    }

    async Task<IEnumerable<string>> DailyAsync()
    {
        var states = await StatesAsync(); int lesson = CoursePlan.NextNew(states)?.Lesson ?? Course.Lessons[^1].Number;
        // Срок считаем до конца местного дня: слово, показанное вчера вечером, попадёт и в утреннее занятие.
        var due = (await reviews.DueAsync(time.GetLocalNow().Date.AddDays(1).ToUniversalTime())).ToList(); int room = CoursePlan.MaxNewWords - due.Count(c => c.Reps == 0);
        if (room > 0)
        {
            var have = await reviews.KeysAsync(); var fresh = (await memory.WordsAsync()).Select(w => (w.Word, w.Ru)).ToList();
            if (textbook is not null) fresh.AddRange((await textbook.WordsAsync(lesson)).Select(w => Glossary.Lookup(IndexMarks().Replace(w.Kana, ""))).OfType<(string, string)>());
            foreach (var (word, ru) in fresh.Where(w => have.Add(KanaText.Key(w.Word))).Take(room))
            {
                var card = new ReviewCard { Key = KanaText.Key(word), Word = word, Ru = ru, Due = Now };
                await reviews.SaveAsync(card); due.Add(card);
            }
        }
        // Новым словам оставляем место, даже если старых накопилось много.
        var added = due.Where(c => c.Reps == 0).Take(CoursePlan.MaxNewWords).ToList();
        return CoursePlan.ForDay(states, due.Where(c => c.Reps > 0).Take(CoursePlan.MaxWords - added.Count).Concat(added).Select(c => c.Key));
    }

    public async Task<IReadOnlyList<PointState>> StatesAsync() => CoursePlan.States((await memory.LearnerTurnsAsync()).Select(t => t.Turn));

    public static string[] Steps(Session s) => s.Plan!.Split('|');
    public static string? Step(Session s) => s.Plan is not null && Steps(s) is var all && int.Parse(s.LineId) is var i && i < all.Length ? all[i] : null;
    /// <summary>Объяснение: отвечать не нужно, только нажать «Дальше».</summary>
    public static bool IsIntro(string? step) => step?[0] is 'o' or 'n' or 'i';
    /// <summary>Карточка темы с примером: его можно повторить вслух, программа сверит. «Дальше» тоже работает.</summary>
    public static bool IsRepeat(string? step) => step?[0] is 'n' or 'i';

    /// <summary>Что показать на этом шаге. После последнего шага — прощание.</summary>
    public async Task<Turn> ShowAsync(Session s, int index)
    {
        var all = Steps(s); if (index >= all.Length) return Make(LessonPractice.Finish, null, null);
        var step = all[index]; var id = step[2..];
        switch (step[0])
        {
            case 'o':
            {
                var lesson = Course.Lesson(int.Parse(id))!; var points = lesson.Points.Select(p => $"• {p.Title}\n   {p.Example.Kana} — {p.Example.Ru}");
                return await SourceAsync(Make(new("", "", ""), $"Урок {id}. {lesson.Title}\n{lesson.Goal}\n\nВ этом уроке:\n{string.Join('\n', points)}", step), lesson.Number);
            }
            case 'n' or 'i':
            {
                var p = Course.Point(id);
                return await SourceAsync(Make(p.Example, $"{(step[0] == 'n' ? "Новая тема" : "Повторение")}. {p.Title}\n{p.Text}\n\nОбратите внимание: {p.Watch}\n\nПослушайте пример и повторите вслух:", step), p.Lesson);
            }
            case 'x':
            {
                var (p, item) = Item(step); bool test = CoursePlan.IsTest(s.SceneId);
                var number = test ? $"{all.Take(index + 1).Count(x => x[0] == 'x')} из {all.Count(x => x[0] == 'x')}" : $"{int.Parse(id[(id.LastIndexOf('.') + 1)..]) + 1} из {p.Items.Count}";
                var say = item.Cue.Any(KanaText.IsKana) ? new Phrase(Brackets().Replace(item.Cue, "").Replace(" ", ""), item.Cue, item.Ru) : new("", "", item.Cue);
                var t = Make(say, $"Задание {number}. {p.Instruction}.\nПример: {p.Sample.Cue} → {p.Sample.Answers[0]}", step);
                if (!test) (t.HintKana, t.HintRu) = (item.Answers[0], "образец ответа");
                return t;
            }
            case 't':
            {
                var talk = Talk(step); var t = Make(talk.Question, "Разговор. Ответьте о себе полной фразой.", step);
                (t.HintKana, t.HintRu) = (talk.Hint.Kana, talk.Hint.Ru); return t;
            }
            default:
            {
                // Карточку могли удалить вместе со словом посреди занятия.
                var card = await reviews.FindAsync(id) ?? new() { Key = id, Word = id, Ru = Glossary.Lookup(id)?.Ru ?? "слово, которое вы убрали из списка" };
                if (card.Reps == 0) return Make(new(card.Word, card.Word, ""), $"Новое слово: {card.Ru}\nПослушайте и повторите вслух.", step);
                var t = Make(new("", "", card.Ru), "Повторение слов. Скажите по-японски:", step); (t.HintKana, t.HintRu) = (card.Word, card.Ru); return t;
            }
        }
    }

    Turn Make(Phrase p, string? task, string? step) => new() { Role = TurnRole.Partner, Ja = p.Ja, Kana = p.Kana, Ru = p.Ru, Task = task, Step = step, CreatedAt = Now };

    async Task<Turn> SourceAsync(Turn t, int lesson)
    {
        if (textbook is not null && (await textbook.FragmentsAsync(lesson, null)).FirstOrDefault(f => f.Section == TextbookParser.Patterns) is { } f) (t.Source, t.SourcePage) = (f.Reference, f.PdfPage);
        return t;
    }

    static (CoursePoint, CourseItem) Item(string step) { var p = Course.Point(CoursePlan.PointId(step)); return (p, p.Items[int.Parse(step[(step.LastIndexOf('.') + 1)..])]); }
    static CourseTalk Talk(string step) { var p = step[2..].Split('.'); return Course.Lesson(int.Parse(p[0]))!.Talks[int.Parse(p[1])]; }

    /// <param name="ask">Запрос к AI, если ответа нет среди известных.</param>
    /// <param name="guard">Проверка оценки свободного ответа, как в сценах.</param>
    public async Task<Assessment> CheckAsync(Session s, string step, Turn learner, Func<AiRequest, Task<Assessment>> ask, Func<Assessment, Assessment> guard)
    {
        Assessment good = new("correct", "", ""); var said = Course.Normal(kana.Read(learner.Kana)); bool gaveUp = said == GiveUp;
        if (IsRepeat(step))
        {
            // Повтор примера сверяем без AI: нужно сказать ту же фразу.
            var example = Course.Point(step[2..]).Example;
            return said == Course.Normal(example.Kana) ? good : new("minor_error", example.Kana, "Повторите пример ещё раз или нажмите «Дальше».");
        }
        if (step[0] == 'w')
        {
            var card = await reviews.FindAsync(step[2..]); var word = card?.Word ?? step[2..];
            // Другое слово с тем же переводом тоже верно: ミルク и ぎゅうにゅう.
            return said == KanaText.Key(word) || (card?.Reps > 0 && Glossary.Lookup(said)?.Ru == card.Ru) ? good : new("minor_error", word, "");
        }
        if (step[0] == 't')
        {
            var talk = Talk(step); if (said == Course.Normal(talk.Hint.Kana)) return good;
            return gaveUp ? new("off_topic", "", $"Можно ответить так: {talk.Hint.Kana}") : guard(await ask(Prompts.Assess(Scenes.Find(s.SceneId), new("", "", null, talk.Question, null, null), learner.Kana)));
        }
        var (point, item) = Item(step);
        if (item.Answers.Any(a => Course.Normal(a) == said)) return good;
        if (gaveUp) return new("minor_error", item.Answers[0], "");
        var r = await ask(Prompts.Task(point, item, learner.Kana));
        if (r.Verdict is "correct" or "natural_variant") return r with { Recommended = "", ExplanationRu = "" };
        // Модель назвала ответ ошибкой, но «исправила» на то же самое: такой оценке не верим.
        if (r.Verdict == "uncertain" || (r.Recommended.Length > 0 && Course.Normal(kana.Read(r.Recommended)) == said)) return new("uncertain", "", $"Образец: {item.Answers[0]}");
        return r with { Verdict = r.Verdict == "off_topic" ? "minor_error" : r.Verdict, Recommended = item.Answers[0] };
    }

    /// <summary>Назначить слову срок повторения.</summary>
    public async Task AfterAsync(Session s, string step, Assessment check, Turn learner)
    {
        // «Ответить заново» срок не меняет: верный ответ уже показан.
        if (step[0] != 'w' || s.Turns.Any(t => t != learner && t.Role == TurnRole.Learner && t.Step == step) || await reviews.FindAsync(step[2..]) is not { } card) return;
        // Новое слово ученик только повторил вслух, поэтому первый раз не выше Hard.
        Fsrs.Apply(card, check.Verdict != "correct" ? Grade.Again : learner.HintUsed || card.Reps == 0 ? Grade.Hard : Grade.Good, Now); await reviews.SaveAsync(card);
    }

    /// <summary>В проверке после ошибки даём второе задание на ту же тему.</summary>
    public static string NextPlan(Session s, string step, Assessment check)
    {
        if (!CoursePlan.IsTest(s.SceneId) || !step.EndsWith(".0") || check.Verdict is "correct" or "natural_variant") return s.Plan!;
        var all = Steps(s).ToList(); var second = $"x:{CoursePlan.PointId(step)}.1"; if (!all.Contains(second)) all.Insert(int.Parse(s.LineId) + 1, second);
        return string.Join('|', all);
    }
}
