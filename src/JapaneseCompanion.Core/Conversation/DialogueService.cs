using System.Diagnostics;
using System.Text.RegularExpressions;
using JapaneseCompanion.Core.Ai;
using JapaneseCompanion.Core.Japanese;
using JapaneseCompanion.Core.Learning;
using JapaneseCompanion.Core.Speech;
using JapaneseCompanion.Core.Textbook;

namespace JapaneseCompanion.Core.Conversation;

/// <summary>
/// Ход занятия. Локальная модель оценивает ответ и выбирает путь на развилках, реплики подготовлены заранее; облачная ведёт свободный диалог.
/// Реплика ученика записывается в базу до обращения к AI.
/// </summary>
public class DialogueService(IDialogueStore store, IEnumerable<IAiProvider> providers, IKanaReader kana, TimeProvider time, LearningMemory? memory = null, ITextbookStore? textbook = null, CourseRunner? course = null)
{
    static readonly HashSet<string> Verdicts = ["correct", "natural_variant", "minor_error", "understandable_unnatural", "off_topic", "uncertain"];

    /// <summary>Сколько запросов в день можно отправить в облако.</summary>
    public int CloudDailyLimit { get; set; } = 60;

    DateTime Now => time.GetUtcNow().UtcDateTime;
    public IAiProvider Provider(string id) => providers.First(p => p.Id == id);

    public async Task<Session> StartAsync(string sceneId, string providerId, Voice? voice = null)
    {
        _ = Provider(providerId).WarmUpAsync(default);
        if (course is not null && await course.PlanAsync(sceneId) is { } plan)
        {
            var s = new Session { SceneId = sceneId, ProviderId = Provider(providerId).Id, LineId = "0", Plan = plan, StartedAt = Now, Voice = voice?.Id, Gender = voice?.Gender }; s.Turns.Add(await course.ShowAsync(s, 0));
            if (await store.FindActiveAsync() is { } before) await EndAsync(before, SessionStatus.Abandoned);
            await store.AddSessionAsync(s); return s;
        }
        if (LessonPractice.Lesson(sceneId) is not null || Scenes.Find(sceneId).IsFree) return await StartLessonAsync(sceneId, providerId, voice);
        if (await store.FindActiveAsync() is { } old) await EndAsync(old, SessionStatus.Abandoned);
        var first = Scenes.Find(sceneId).First;
        var session = new Session { SceneId = sceneId, ProviderId = Provider(providerId).Id, LineId = first.Id, StartedAt = Now, Voice = voice?.Id, Gender = voice?.Gender };
        session.Turns.Add(Partner(first.Full, first));
        await store.AddSessionAsync(session);
        return session;
    }

    /// <summary>«Дальше» после объяснения.</summary>
    public async Task<Turn> ContinueAsync(Session session)
    {
        if (session.Status != SessionStatus.Active || !CourseRunner.IsIntro(CourseRunner.Step(session))) throw new InvalidOperationException("Здесь нужен ответ");
        int next = int.Parse(session.LineId) + 1; var reply = await course!.ShowAsync(session, next); reply.SessionId = session.Id;
        var old = session.LineId; session.LineId = $"{next}";
        try { await store.AdvanceAsync(session, reply); } catch { session.LineId = old; throw; }
        session.Turns.Add(reply); return reply;
    }

    async Task<(Assessment, Turn, string Line, bool Finished)> CourseAsync(IAiProvider provider, Session session, Turn learner, CancellationToken ct)
    {
        int next = int.Parse(session.LineId) + 1;
        var check = await course!.CheckAsync(session, learner.Step!, learner, async r => Known(Prompts.Parse<Assessment>(await AskAsync(provider, session, r, ct))), a => Guard(learner.Kana, a));
        ct.ThrowIfCancellationRequested(); session.Plan = CourseRunner.NextPlan(session, learner.Step!, check);
        return (check, await course.ShowAsync(session, next), $"{next}", next >= CourseRunner.Steps(session).Length);
    }

    /// <summary>Первый вопрос урока или первую реплику своей сцены составляет AI. Если он не ответил, прежнее занятие остаётся открытым.</summary>
    async Task<Session> StartLessonAsync(string sceneId, string providerId, Voice? voice)
    {
        var provider = Provider(providerId); var session = new Session { SceneId = sceneId, ProviderId = provider.Id, LineId = "1", Status = SessionStatus.Abandoned, StartedAt = Now, Voice = voice?.Id, Gender = voice?.Gender };
        await store.AddSessionAsync(session);
        var question = Scenes.Find(sceneId).IsFree ? await OpenAsync(provider, session, default) : await QuestionAsync(provider, session, 1, default); question.SessionId = session.Id;
        if (await store.FindActiveAsync() is { } old) await EndAsync(old, SessionStatus.Abandoned);
        await store.AddTurnAsync(question); session.Turns.Add(question);
        session.Status = SessionStatus.Active; await store.UpdateSessionAsync(session);
        return session;
    }

    async Task<Turn> OpenAsync(IAiProvider provider, Session session, CancellationToken ct)
    {
        var r = Prompts.Parse<Opening>(await AskAsync(provider, session, Prompts.Open(Scenes.Find(session.SceneId), session.Gender), ct));
        if (string.IsNullOrWhiteSpace(r.ReplyJa) || string.IsNullOrWhiteSpace(r.ReplyKana)) throw new AiException(AiError.BadResponse, "AI прислал пустую реплику. Попробуйте ещё раз.");
        return new() { Role = TurnRole.Partner, Ja = Plain(r.ReplyJa), Kana = Reading(r.ReplyJa, r.ReplyKana), Ru = r.ReplyRu, HintKana = Empty(r.HintKana), HintRu = Empty(r.HintRu), CreatedAt = Now };
    }

    // Убираем пробелы и чтение в скобках: 生活（せいかつ）.
    static string Plain(string s) => Regex.Replace(s, @"\s|(?<=[一-龯])[(（][ぁ-ゖー]+[)）]", "");
    /// <summary>Модель ошибается в чтении (昼ごはん → ちゅうごはん). При расхождении верим словарю, а от модели берём только пробелы между словами.</summary>
    string Reading(string ja, string model) { var read = kana.Read(Plain(ja)); return KanaText.Key(read) == KanaText.Key(model) ? model : read; }

    async Task<Turn> QuestionAsync(IAiProvider provider, Session session, int number, CancellationToken ct)
    {
        int lesson = LessonPractice.Lesson(session.SceneId)!.Value;
        var f = textbook is null ? null : LessonPractice.Pick(await textbook.FragmentsAsync(lesson, null), session.Id, number);
        if (f is null) throw new AiException(AiError.NotAllowed, $"В учебнике не найден проверенный материал урока {lesson}. Откройте «Учебник» и проверьте фрагменты.");
        var words = (await textbook!.WordsAsync(lesson)).Select(w => w.Kana).Take(40).ToList();
        var q = Prompts.Parse<LessonQuestion>(await AskAsync(provider, session, Prompts.Question(f, words, [.. session.Turns.Where(t => t.Role == TurnRole.Partner).Select(t => t.Kana)]), ct));
        if (string.IsNullOrWhiteSpace(q.QuestionJa) || string.IsNullOrWhiteSpace(q.QuestionKana)) throw new AiException(AiError.BadResponse, "AI прислал пустой вопрос. Попробуйте ещё раз.");
        var sample = Regex.Replace(f.Text.Replace('\n', ' '), @"^\s*\d{1,2}\s*[.．)）]\s*", "");
        return new() { Role = TurnRole.Partner, Ja = Plain(q.QuestionJa), Kana = Reading(q.QuestionJa, q.QuestionKana), Ru = q.QuestionRu, HintKana = Empty(Reading(q.HintJa, q.HintKana)), HintRu = q.HintRu, Source = f.Reference, SourcePage = f.PdfPage,
            Task = $"Ответьте о себе полной фразой, с той же грамматикой, что в образце.\nОбразец из учебника: {sample}\nЧтение: {Reading(sample, q.SampleKana)}\n{LessonPractice.Translation}{q.SampleRu.ReplaceLineEndings(" ")}", CreatedAt = Now };
    }

    async Task<(Assessment, Turn, string Line, bool Finished)> LessonAsync(IAiProvider provider, Session session, Scene scene, Turn learner, CancellationToken ct)
    {
        var asked = session.Turns.Last(t => t.Role == TurnRole.Partner); int number = int.Parse(session.LineId); var said = KanaText.Key(kana.Read(learner.Kana));
        if (Regex.IsMatch(said, Scenes.Repeat.Cue))
            return (new("correct", "", ""), new() { Role = TurnRole.Partner, Ja = asked.Ja, Kana = asked.Kana, Ru = asked.Ru, HintKana = asked.HintKana, HintRu = asked.HintRu, Task = asked.Task, Source = asked.Source, SourcePage = asked.SourcePage, CreatedAt = Now }, session.LineId, false);
        var line = new Line("", "", null, new(asked.Ja, asked.Kana, asked.Ru ?? ""), null, null);
        var check = asked.HintKana is { } hint && said == KanaText.Key(hint) ? new("correct", "", "") : Guard(learner.Kana, Prompts.Parse<Assessment>(await AskAsync(provider, session, Prompts.Assess(scene, line, learner.Kana), ct)));
        if (number >= LessonPractice.Questions) { var end = LessonPractice.Finish; return (check, new() { Role = TurnRole.Partner, Ja = end.Ja, Kana = end.Kana, Ru = end.Ru, CreatedAt = Now }, session.LineId, true); }
        return (check, await QuestionAsync(provider, session, number + 1, ct), $"{number + 1}", false);
    }

    public async Task EndAsync(Session session, SessionStatus status)
    {
        session.Status = status; session.EndedAt = Now;
        await store.UpdateSessionAsync(session);
    }

    public async Task<Turn> AddLearnerTurnAsync(Session session, string text, string? rawAsr, bool hintUsed = false)
    {
        if (session.Status != SessionStatus.Active) throw new InvalidOperationException("Занятие закончено");
        if (session.Turns.Any(t => t.Status == TurnStatus.Pending)) throw new InvalidOperationException("Предыдущая реплика ждёт ответа");
        var turn = new Turn { SessionId = session.Id, Role = TurnRole.Learner, Status = TurnStatus.Pending, Kana = text, Ja = text, RawAsr = rawAsr, LineId = session.LineId, Step = CourseRunner.Step(session),
            // Ответ после правки не доказывает навык: верный вариант ученик уже видел.
            HintUsed = hintUsed || session.Turns[^1].Retried, CreatedAt = Now };
        await store.AddTurnAsync(turn);
        session.Turns.Add(turn);
        return turn;
    }

    /// <summary>Забрать неотвеченную реплику обратно в поле ввода.</summary>
    public async Task WithdrawAsync(Session session, Turn turn)
    {
        if (turn.Status != TurnStatus.Pending) throw new InvalidOperationException("На реплику уже есть ответ");
        await store.DeleteTurnAsync(turn);
        session.Turns.Remove(turn);
    }

    /// <summary>Заново можно ответить только на последний вопрос.</summary>
    public static bool CanRedo(Session s, Turn t) => s.Turns.Count > 1 && s.Turns[^2] == t && t is { Role: TurnRole.Learner, LineId: not null } && s.Turns[^1].Role == TurnRole.Partner;

    /// <summary>Вернуться к вопросу. Прежний ответ и его оценка остаются в истории и в прогрессе.</summary>
    public async Task RedoAsync(Session session, Turn learner)
    {
        if (!CanRedo(session, learner)) throw new InvalidOperationException("На этот вопрос уже нельзя ответить заново");
        var reply = session.Turns[^1]; var old = (session.LineId, session.Status, session.EndedAt);
        (session.LineId, session.Status, session.EndedAt, learner.Retried) = (learner.LineId!, SessionStatus.Active, null, true);
        try { await store.RewindAsync(session, learner, reply); }
        catch { (session.LineId, session.Status, session.EndedAt) = old; learner.Retried = false; throw; }
        session.Turns.Remove(reply);
    }

    /// <summary>Получить ответ на сохранённую реплику. При ошибке реплика остаётся Pending, вызов можно повторить.</summary>
    public async Task<Turn> AnswerAsync(Session session, Turn learner, CancellationToken ct)
    {
        var provider = Provider(session.ProviderId);
        var scene = Scenes.Find(session.SceneId);
        if (HasRussian(learner.Kana)) return await HelpAsync(provider, session, scene, learner, ct);
        var (check, reply, line, finished) = session.Plan is not null ? await CourseAsync(provider, session, learner, ct) : LessonPractice.Lesson(session.SceneId) is not null ? await LessonAsync(provider, session, scene, learner, ct) : provider.IsCloud || scene.IsFree ? await FreeAsync(provider, session, scene, learner, ct) : await GuidedAsync(provider, session, scene, learner, ct);
        ct.ThrowIfCancellationRequested();
        reply.SessionId = session.Id;

        learner.Verdict = check.Verdict; learner.Recommended = Empty(check.Recommended); learner.Explanation = Empty(check.ExplanationRu); learner.Status = TurnStatus.Done;
        var (oldLine, oldStatus, oldEnd) = (session.LineId, session.Status, session.EndedAt);
        session.LineId = line;
        if (finished) { session.Status = SessionStatus.Finished; session.EndedAt = Now; }
        try { await store.SaveReplyAsync(session, learner, reply); }
        catch { learner.Status = TurnStatus.Pending; (session.LineId, session.Status, session.EndedAt) = (oldLine, oldStatus, oldEnd); throw; }
        session.Turns.Add(reply);
        if (session.Plan is not null) await course!.AfterAsync(session, learner.Step!, check, learner);
        return reply;
    }

    public static bool HasRussian(string text) => text.Any(c => c is >= 'а' and <= 'я' or >= 'А' and <= 'Я' or 'ё' or 'Ё');

    /// <summary>
    /// Реплика с русскими словами не оценивается. Учитель даёт японский вариант, новые слова идут в «Мои слова» и оттуда в карточки,
    /// собеседник повторяет свой вопрос, чтобы ученик сказал фразу целиком. В свободном разговоре просьба сменить тему даёт новую реплику.
    /// </summary>
    async Task<Turn> HelpAsync(IAiProvider provider, Session session, Scene scene, Turn learner, CancellationToken ct)
    {
        bool free = session.Plan is null && LessonPractice.Lesson(session.SceneId) is null && (provider.IsCloud || scene.IsFree);
        var asked = session.Turns.LastOrDefault(t => t.Role == TurnRole.Partner);
        var h = Prompts.Parse<Help>(await AskAsync(provider, session, Prompts.Help(scene, asked, learner.Kana, free, session.Gender), ct));
        ct.ThrowIfCancellationRequested();
        bool steer = free && h.Kind == "steer" && h.ReplyJa.Length > 0 && h.ReplyKana.Length > 0;
        if (!steer && (h.PhraseKana.Trim().Length == 0 || HasRussian(h.PhraseKana))) throw new AiException(AiError.BadResponse, "AI не дал японский вариант. Нажмите «Повторить».");
        var phrase = steer ? null : Tidy(h.PhraseJa.Trim().Length > 0 ? Reading(h.PhraseJa, h.PhraseKana) : h.PhraseKana.Trim());
        var reply = steer
            ? new Turn { SessionId = session.Id, Role = TurnRole.Partner, Ja = Plain(h.ReplyJa), Kana = Reading(h.ReplyJa, h.ReplyKana), Ru = h.ReplyRu, HintKana = Empty(h.HintKana), HintRu = Empty(h.HintRu), CreatedAt = Now }
            : new Turn { SessionId = session.Id, Role = TurnRole.Partner, Ja = asked?.Ja ?? "", Kana = asked?.Kana ?? "", Ru = asked?.Ru, Task = asked?.Task, Source = asked?.Source, SourcePage = asked?.SourcePage, Step = asked?.Step, Note = asked?.Note,
                HintKana = phrase, HintRu = Empty(h.PhraseRu), CreatedAt = Now };
        learner.Verdict = HelpVerdict; learner.Recommended = phrase; learner.Explanation = steer ? null : $"{h.ExplanationRu.Trim()} Скажите фразу целиком по-японски.".Trim(); learner.Status = TurnStatus.Done;
        try { await store.SaveReplyAsync(session, learner, reply); }
        catch { learner.Status = TurnStatus.Pending; learner.Verdict = learner.Recommended = learner.Explanation = null; throw; }
        session.Turns.Add(reply);
        if (memory is not null)
            foreach (var w in h.Words.Where(w => !HasRussian(w.Kana) && KanaText.Key(w.Kana).Length > 0 && w.Ru.Trim().Length > 0))
                await memory.RememberAsync(new(w.Kana.Trim(), w.Ru.Trim(), true, w.Kana.Trim(), w.Ru.Trim(), true));
        return reply;
    }

    /// <summary>Модель иногда отделяет пробелом частицу или союз: いいです が、 → いいですが、</summary>
    public static string Tidy(string kana) => Regex.Replace(kana.Trim(), "[ 　]+(?=(?:が|けど|けれど|ね|よ|か|は|を|に|へ|で|と|も|の|から|まで|より)(?:[ 　、。？！?!]|$))", "");

    /// <summary>Оценка реплики, в которой ученик попросил помощи. На прогресс не влияет.</summary>
    public const string HelpVerdict = "help";

    async Task<(Assessment, Turn, string Line, bool Finished)> GuidedAsync(IAiProvider provider, Session session, Scene scene, Turn learner, CancellationToken ct)
    {
        var line = scene.Find(session.LineId);
        var said = KanaText.Key(kana.Read(learner.Kana));
        // Подготовленный ответ проверять незачем.
        if (line.Hint is { } hint && said == KanaText.Key(hint.Kana)) return Go(new("correct", "", ""), line.Next[0]);

        var check = Guard(learner.Kana, Prompts.Parse<Assessment>(await AskAsync(provider, session, Prompts.Assess(scene, line, learner.Kana), ct)));
        if (scene.Asides.Prepend(Scenes.Repeat).FirstOrDefault(a => Regex.IsMatch(said, a.Cue)) is { } aside)
            // Встречный вопрос не отвечает на реплику собеседника, но это не ошибка. Замечание оставляем только о грамматике.
            return Stay(check.Verdict == "minor_error" ? check : new("correct", "", ""), aside);

        // Переспрашиваем не больше одного раза подряд, чтобы ошибка модели не остановила разговор.
        bool asked = session.Turns.LastOrDefault(t => t.Role == TurnRole.Partner)?.Kana.StartsWith(Scenes.Repeat.Answer.Kana) == true;
        if (check.Verdict == "off_topic" && !asked) return Stay(check, Scenes.Repeat);
        if (line.Next.Length == 1) return Go(check, line.Next[0]);
        var next = Prompts.Parse<Choice>(await AskAsync(provider, session, Prompts.Route(scene, line, learner.Kana), ct)).Next;
        return line.Next.Contains(next) ? Go(check, next) : throw new AiException(AiError.BadResponse, "AI выбрал несуществующую реплику. Нажмите «Повторить».");

        (Assessment, Turn, string, bool) Stay(Assessment a, Aside reply) => (a, Partner(reply.Answer + line.Question, line), line.Id, false);
        (Assessment, Turn, string, bool) Go(Assessment a, string id) { var to = scene.Find(id); return (a, Partner(to.Full, to), to.Id, to.Next.Length == 0); }
    }

    async Task<(Assessment, Turn, string Line, bool Finished)> FreeAsync(IAiProvider provider, Session session, Scene scene, Turn learner, CancellationToken ct)
    {
        var r = Prompts.Parse<FreeReply>(await AskAsync(provider, session, Prompts.Free(scene, session.Turns.Where(t => t != learner && !t.Retried), learner.Kana, memory is null ? null : await memory.LoadAsync(), session.Gender), ct));
        if (r.ReplyJa.Length == 0 || r.ReplyKana.Length == 0) throw new AiException(AiError.BadResponse, "AI прислал пустую реплику. Нажмите «Повторить».");
        var reply = new Turn { SessionId = session.Id, Role = TurnRole.Partner, Ja = Plain(r.ReplyJa), Kana = Reading(r.ReplyJa, r.ReplyKana), Ru = r.ReplyRu, HintKana = r.Finished ? null : Empty(r.HintKana), HintRu = r.Finished ? null : Empty(r.HintRu), CreatedAt = Now };
        return (Guard(learner.Kana, new(r.Verdict, r.Recommended, r.ExplanationRu)), reply, session.LineId, r.Finished);
    }

    /// <summary>Модель назвала ответ ошибкой, но «исправила» на то же самое или только дописала начало (いちまいください → きっぷをいちまいください): ошибки нет.</summary>
    Assessment Guard(string answer, Assessment a)
    {
        Known(a);
        if (a.Verdict is "correct" or "natural_variant") return a with { Recommended = "", ExplanationRu = "" };
        if (a.Verdict is not ("minor_error" or "understandable_unnatural")) return a;
        string said = KanaText.Key(kana.Read(answer)), better = KanaText.Key(kana.Read(a.Recommended));
        return said.Length > 0 && better.EndsWith(said) ? new("correct", "", "") : a;
    }

    static Assessment Known(Assessment a) => Verdicts.Contains(a.Verdict) ? a : throw new AiException(AiError.BadResponse, "AI прислал неизвестную оценку. Нажмите «Повторить».");

    async Task<string> AskAsync(IAiProvider provider, Session session, AiRequest request, CancellationToken ct)
    {
        if (provider.IsCloud && await store.CountCloudCallsAsync(time.GetLocalNow().Date.ToUniversalTime()) >= CloudDailyLimit)
            throw new AiException(AiError.Limit, $"Дневной лимит облачных запросов исчерпан ({CloudDailyLimit}). Его можно изменить в настройках.");
        var call = new AiCall { SessionId = session.Id, ProviderId = provider.Id, IsCloud = provider.IsCloud, Operation = request.Name, Blocks = request.Blocks, CreatedAt = Now };
        var watch = Stopwatch.StartNew();
        try
        {
            var r = await provider.CompleteAsync(request, ct);
            (call.Model, call.InputTokens, call.OutputTokens) = (r.Model, r.InputTokens, r.OutputTokens);
            return r.Json;
        }
        catch (Exception e) { call.Error = e is AiException a ? a.Kind.ToString() : e.GetType().Name; throw; }
        finally { call.Milliseconds = watch.ElapsedMilliseconds; await store.AddCallAsync(call); }
    }

    Turn Partner(Phrase p, Line line) => new() { Role = TurnRole.Partner, Ja = p.Ja, Kana = p.Kana, Ru = p.Ru, HintKana = line.Hint?.Kana, HintRu = line.Hint?.Ru, Note = line.Note, CreatedAt = Now };
    static string? Empty(string s) => string.IsNullOrWhiteSpace(s) ? null : s;
    record Choice(string Next);
}
