using JapaneseCompanion.Core.Learning;
using JapaneseCompanion.Core.Textbook;

namespace JapaneseCompanion.Core.Conversation;

public record LessonQuestion(string QuestionJa, string QuestionKana, string QuestionRu, string HintJa, string HintKana, string HintRu, string SampleKana, string SampleRu);

/// <summary>Устные вопросы по уроку учебника. Фрагмент выбирает приложение, поэтому ссылка на страницу всегда настоящая.</summary>
public static class LessonPractice
{
    const string Prefix = "lesson-";
    /// <summary>Строка задания, которую прячет выключенный перевод.</summary>
    public const string Translation = "Перевод AI: ";
    public const int Questions = 6;
    public static readonly Phrase Finish = new("お疲れ様でした。", "おつかれさまでした。", "Отлично поработали. На сегодня всё.");

    public static string SceneId(int lesson) => Prefix + lesson;
    public static int? Lesson(string sceneId) => sceneId.StartsWith(Prefix) ? int.Parse(sceneId[Prefix.Length..]) : null;
    public static Scene Scene(int lesson) => new(SceneId(lesson), $"Урок {lesson}", Course.Lesson(lesson)?.Goal ?? $"Ответить на {Questions} вопросов по образцам из учебника", "преподаватель японского", [], []);

    /// <summary>В каждом занятии свой порядок, без повторов, пока фрагментов хватает. Непроверенный спорный текст и задания с картинками не берём.</summary>
    public static Fragment? Pick(IEnumerable<Fragment> all, long session, int number)
    {
        // 文型 и 例文 хранятся одним фрагментом на раздел, а вопрос задаётся по одному предложению.
        var list = all.Where(f => f.Section is TextbookParser.Patterns or TextbookParser.Examples && f.Status != FragmentStatus.Review).OrderBy(f => f.Id)
            .SelectMany(f => TextbookParser.Sentences(f.Text).Select(t => new Fragment { Id = f.Id, TextbookId = f.TextbookId, Lesson = f.Lesson, Section = f.Section, PdfPage = f.PdfPage, PrintedPage = f.PrintedPage, Original = f.Original, Text = t, X = f.X, Y = f.Y, W = f.W, H = f.H, Confidence = f.Confidence, Status = f.Status })).ToArray();
        new Random((int)session).Shuffle(list);
        return list.Length == 0 ? null : list[(number - 1) % list.Length];
    }
}
