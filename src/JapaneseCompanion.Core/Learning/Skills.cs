using System.Text.RegularExpressions;
using JapaneseCompanion.Core.Japanese;

namespace JapaneseCompanion.Core.Learning;

/// <param name="Lesson">Ориентировочный урок Minna no Nihongo. Ссылки на страницы появятся вместе с импортом учебника.</param>
public record Skill(string Code, string Title, int Lesson);

/// <summary>Какие навыки видны в фразе. Определяет программа, а не AI: так прогресс не зависит от фантазии модели.</summary>
public static partial class Skills
{
    public static readonly IReadOnlyList<Skill> All =
    [
        new("copula.desu", "です: кто это, что это", 1), new("particle.wa", "は: тема фразы", 1), new("question.ka", "か: вопрос", 1), new("particle.mo", "も: тоже", 1), new("particle.no", "の: чей, какой", 1),
        new("pointing", "これ, この, ここ: указание", 2), new("request.kudasai", "を ください: просьба", 3),
        new("verb.present", "ます: делаю, буду делать", 4), new("verb.negative", "ません: не делаю", 4), new("verb.past", "ました, ませんでした: прошлое", 4), new("time.ni", "に: во сколько, в какой день", 4), new("from.to", "から, まで: от и до", 4),
        new("particle.he.direction", "へ: куда", 5), new("particle.de.transport", "で: на чём едете", 5), new("particle.to.with", "と: с кем", 5),
        new("particle.wo.object", "を: что делаете", 6), new("particle.de.place", "で: где делаете", 6), new("invite", "ませんか, ましょう: приглашение", 6)
    ];
    public static Skill Find(string code) => All.First(s => s.Code == code);

    [GeneratedRegex("ま(す|した|せん|せんでした|しょう|せんか)$")] private static partial Regex Verb();
    [GeneratedRegex("^(いき|き|かえり)ま[すしせ]")] private static partial Regex Move();
    [GeneratedRegex("(じ|じはん|ようび|にち|がつ|ついたち|[つふっよむのう]か)$")] private static partial Regex Time();
    [GeneratedRegex("^([こそあど]こ|あそこ|[こそあど]れ|[こそあど]の|[こそあど]ちら)$")] private static partial Regex Pointing();
    // Готовые выражения, а не глагол в нужной форме.
    static readonly HashSet<string> Fixed = ["すみません", "おねがいします", "ありがとうございます", "ありがとうございました", "おはようございます", "ではありません", "じゃありません"];
    static readonly HashSet<string> People = ["ともだち", "かぞく", "せんせい", "だれ", "どなた", "ひと", "かれ", "かのじょ", "さん"];
    static readonly HashSet<string> Vehicles = ["でんしゃ", "しんかんせん", "ちかてつ", "ばす", "たくしー", "ひこうき", "くるま", "じてんしゃ", "なん", "なに"];

    /// <param name="kana">Фраза каной.</param>
    public static HashSet<string> In(string kana)
    {
        var found = new HashSet<string>();
        foreach (var sentence in kana.Split('。', '？', '！', '?', '!', '.'))
        {
            var w = Glossary.Split(sentence).Select(x => KanaText.ToHiragana(x.Text)).ToList();
            var verb = w.LastOrDefault(x => Verb().IsMatch(x) && !Fixed.Contains(x)); bool moves = verb is not null && Move().IsMatch(verb);
            if (verb is not null)
                found.Add(verb.EndsWith("ませんか") || verb.EndsWith("ましょう") ? "invite" : verb.EndsWith("ました") || verb.EndsWith("でした") ? "verb.past" : verb.EndsWith("ません") ? "verb.negative" : "verb.present");
            if (w.Any(x => x is "です" or "でした" or "ではありません" or "じゃありません")) found.Add("copula.desu");
            if (w.Count > 1 && (w[^1] == "か" || w[^1].EndsWith("ませんか"))) found.Add("question.ka");
            for (int i = 0; i < w.Count; i++)
            {
                if (Pointing().IsMatch(w[i])) found.Add("pointing");
                if (i == 0) continue;
                var before = w[i - 1];
                var code = w[i] switch
                {
                    "は" => "particle.wa", "も" => "particle.mo", "の" when i < w.Count - 1 => "particle.no", "から" or "まで" when before != "です" && !Verb().IsMatch(before) => "from.to",
                    "に" when Time().IsMatch(before) => "time.ni",
                    "へ" or "に" when moves => "particle.he.direction",
                    "で" when moves && Vehicles.Contains(before) => "particle.de.transport", "で" when verb is not null && !moves && before is not ("ひとり" or "ふたり") => "particle.de.place",
                    "と" when verb is not null && People.Contains(before) => "particle.to.with",
                    "を" when w.Contains("ください") || w.Contains("おねがいします") => "request.kudasai", "を" when verb is not null && !moves => "particle.wo.object",
                    _ => null
                };
                if (code is not null) found.Add(code);
            }
        }
        return found;
    }
}
