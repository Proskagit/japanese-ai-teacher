using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Core.Japanese;

namespace JapaneseCompanion.Core.Learning;

/// <param name="Cue">Что сказать: по-русски или японская заготовка.</param>
/// <param name="Answers">Первый ответ показываем как образец, остальные тоже верны.</param>
/// <param name="Ru">Перевод, если строка японская.</param>
public record CourseItem(string Cue, IReadOnlyList<string> Answers, string Ru = "");
public record CoursePoint(string Id, int Lesson, string Title, string Text, string Watch, Phrase Example, string Instruction, CourseItem Sample, IReadOnlyList<CourseItem> Items)
{
    /// <summary>В образце ошибка и её исправление.</summary>
    public bool IsFix { get; init; }
}
public record CourseTalk(Phrase Question, Phrase Hint);
public record CourseLesson(int Number, string Title, string Goal, IReadOnlyList<CoursePoint> Points, IReadOnlyList<CourseTalk> Talks);

/// <summary>Объяснения и задания уроков 1–25. Написаны для приложения и лежат в course.txt: так AI не выдумывает грамматику, а задания открываются сразу.</summary>
public static class Course
{
    public static readonly IReadOnlyList<CourseLesson> Lessons = Load();
    public static readonly IReadOnlyList<CoursePoint> Points = [.. Lessons.SelectMany(l => l.Points)];
    public static CourseLesson? Lesson(int number) => Lessons.FirstOrDefault(l => l.Number == number);
    public static CoursePoint Point(string id) => Points.First(p => p.Id == id);

    static List<CourseLesson> Load()
    {
        using var reader = new StreamReader(typeof(Course).Assembly.GetManifestResourceStream("course.txt")!);
        var lessons = new List<CourseLesson>(); CoursePoint? point = null; List<CoursePoint> points = []; List<CourseItem> items = []; List<CourseTalk> talks = [];
        void Close() { if (point is not null) points.Add(point with { Items = items }); point = null; items = []; }
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line.StartsWith("//")) continue;
            int cut = line.IndexOf(' '); var p = line[(cut + 1)..].Split('|');
            switch (line[..cut])
            {
                case "##": Close(); points = []; talks = []; lessons.Add(new(int.Parse(p[0]), p[1], p[2], points, talks)); break;
                case "#": Close(); point = new($"{lessons[^1].Number}.{points.Count + 1}", lessons[^1].Number, p[0], "", "", new("", "", ""), "", new("", []), []); break;
                case "!": point = point! with { Text = p[0] }; break;
                case "?": point = point! with { Watch = p[0] }; break;
                case "=": point = point! with { Example = Say(p[0], p[1]) }; break;
                case ">" or ">x": point = point! with { Instruction = p[0], Sample = new(p[1], p[2].Split(" / "), p.ElementAtOrDefault(3) ?? ""), IsFix = line[1] == 'x' }; break;
                case "-": items.Add(new(p[0], p[1].Split(" / "), p.ElementAtOrDefault(2) ?? "")); break;
                case "~": Close(); talks.Add(new(Say(p[0], p[1]), Say(p[2], p[3]))); break;
                default: throw new FormatException(line);
            }
        }
        return lessons;
    }

    static Phrase Say(string kana, string ru) => new(kana.Replace(" ", ""), kana, ru);

    /// <summary>わたしは в начале можно говорить и не говорить.</summary>
    public static string Normal(string kana) { var k = KanaText.Key(kana); return k.StartsWith("わたしは") ? k["わたしは".Length..] : k; }
}

public enum PointStatus { New, Known, Partial, Repeat }
public record PointState(CoursePoint Point, PointStatus Status, DateTime? Last);

/// <summary>
/// Из чего состоит занятие. Шаги: o — о чём урок, n — новая тема, i — повторение темы, x — задание, t — разговор, w — слово.
/// План записан в занятии, поэтому его можно продолжить после перезапуска.
/// </summary>
public static class CoursePlan
{
    public const string Daily = "daily", Diagnostic = "diagnostic", Test = "test-";
    /// <summary>Отсюда начинаются новые темы: уроки 1–5 ученик прошёл, их проверяет диагностика.</summary>
    public const int FirstNewLesson = 6;
    public const int MaxWords = 8, MaxNewWords = 4;

    public static Scene? Scene(string id) =>
        id == Daily ? new(id, "Занятие дня", "Слова, повторение, новая тема и разговор: около 15 минут", "преподаватель японского", [], [])
        : id == Diagnostic ? new(id, "Проверка уровня", "По заданию на каждую тему уроков 1–6. После ошибки будет второе", "преподаватель японского", [], [])
        : id.StartsWith(Test) ? new(id, $"Проверка урока {id[Test.Length..]}", "Задания по темам урока без подсказок", "преподаватель японского", [], []) : null;

    public static bool IsTest(string scene) => scene == Diagnostic || scene.StartsWith(Test);

    public static IEnumerable<string> Lesson(CourseLesson l) => [$"o:{l.Number}", .. l.Points.SelectMany(p => Block(p, "n")), .. Talks(l)];
    public static IEnumerable<string> Check(int from, int to) => Course.Points.Where(p => p.Lesson >= from && p.Lesson <= to).Select(p => $"x:{p.Id}.0");
    static IEnumerable<string> Block(CoursePoint p, string intro) => [$"{intro}:{p.Id}", .. p.Items.Select((_, i) => $"x:{p.Id}.{i}")];
    static IEnumerable<string> Talks(CourseLesson l) => l.Talks.Select((_, i) => $"t:{l.Number}.{i}");

    /// <summary>Слова, одна тема на повторение, одна новая, два вопроса для разговора. Когда новые темы кончились, повторяем две давние.</summary>
    public static IEnumerable<string> ForDay(IReadOnlyList<PointState> states, IEnumerable<string> words)
    {
        var seen = states.Where(s => s.Status != PointStatus.New).OrderBy(s => s.Status switch { PointStatus.Repeat => 0, PointStatus.Partial => 1, _ => 2 }).ThenBy(s => s.Last).Select(s => s.Point).ToList();
        var fresh = NextNew(states);
        var old = seen.Take(fresh is null ? 2 : 1).ToList(); var main = fresh ?? old[0];
        IEnumerable<string> added = fresh is null ? [] : Block(fresh, "n");
        return [.. words.Select(w => $"w:{w}"), .. old.SelectMany(p => Block(p, "i")), .. added, .. Talks(Course.Lesson(main.Lesson)!)];
    }

    public static CoursePoint? NextNew(IEnumerable<PointState> states) => states.FirstOrDefault(s => s.Status == PointStatus.New && s.Point.Lesson >= FirstNewLesson)?.Point;

    /// <summary>Знает: последний ответ верный и среди трёх последних нет ошибок и подсказок. Частично: последний верный, но были ошибки или подсказка. Иначе повторить.</summary>
    public static IReadOnlyList<PointState> States(IEnumerable<Turn> learner)
    {
        var all = learner.Where(t => t.Step?.StartsWith("x:") == true && !t.Disputed && t.Verdict is not (null or "uncertain" or DialogueService.HelpVerdict)).ToLookup(t => PointId(t.Step!));
        static bool Ok(Turn t) => t.Verdict is "correct" or "natural_variant";
        return [.. Course.Points.Select(p =>
        {
            var last = all[p.Id].TakeLast(3).ToList();
            return last.Count == 0 ? new PointState(p, PointStatus.New, null)
                : new(p, !Ok(last[^1]) ? PointStatus.Repeat : last.All(t => Ok(t) && !t.HintUsed) ? PointStatus.Known : PointStatus.Partial, last[^1].CreatedAt);
        })];
    }

    /// <summary>x:6.1.0 → 6.1</summary>
    public static string PointId(string step) => step[2..step.LastIndexOf('.')];
}
