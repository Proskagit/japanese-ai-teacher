using System.Text.RegularExpressions;

namespace JapaneseCompanion.Core.Japanese;

/// <summary>Распознавание не ставит знаков. Ставим их после вежливых окончаний; обрывок фразы остаётся без точки, его можно продолжить.</summary>
public static partial class Punctuation
{
    [GeneratedRegex("(?:です|でした|ます|ました|ません|ましょう|ください|下さい|ませ)(?<q>か)?(?:よね|ね|よ)?(?!か|が|けど|けれど|の|と|し|ら|た|ん|でした|ま|[。、？?!！])")]
    private static partial Regex Sentence();
    [GeneratedRegex("(?<=^|[。？])(?:はい|いいえ|ええ)(?=[^。、？りるっ])")]
    private static partial Regex Answer();

    public static string Add(string text)
    {
        // «そうですか» — обычно не вопрос, а «понятно».
        text = Sentence().Replace(text, m => m.Value + (m.Groups["q"].Success && !text[..m.Index].EndsWith("そう", StringComparison.Ordinal) ? "？" : "。"));
        return Answer().Replace(text, "$0、");
    }
}
