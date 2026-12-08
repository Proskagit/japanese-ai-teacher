using System.Text;

namespace JapaneseCompanion.Core.Japanese;

public static class KanaText
{
    const string Plain = "かきくけこさしすせそたちつてとはひふへほう";
    const string Voiced = "がぎぐげござじずぜぞだぢづでどばびぶべぼゔ";
    const string HRow = "はひふへほ", BRow = "ばびぶべぼ", PRow = "ぱぴぷぺぽ";
    const string Big = "あいうえおつやゆよわ", Small = "ぁぃぅぇぉっゃゅょゎ";

    public static bool IsHiragana(char c) => c is >= 'ぁ' and <= 'ゖ';
    public static bool IsKatakana(char c) => c is >= 'ァ' and <= 'ヶ';
    public static bool IsKana(char c) => IsHiragana(c) || IsKatakana(c) || c == 'ー';

    public static string ToHiragana(string s) => string.Concat(s.Select(c => IsKatakana(c) ? (char)(c - 0x60) : c));
    public static string ToKatakana(string s) => string.Concat(s.Select(c => IsHiragana(c) ? (char)(c + 0x60) : c));

    /// <summary>Ключ для сравнения: без пробелов и знаков, катакана равна хирагане.</summary>
    public static string Key(string s) =>
        string.Concat(ToHiragana(s.Normalize(NormalizationForm.FormKC)).Where(c => char.IsLetterOrDigit(c) || c == 'ー'));

    public static string ToggleDakuten(string s) => ChangeLast(s, c => Swap(c, Plain, Voiced) ?? Swap(Swap(c, PRow, HRow) ?? c, HRow, BRow));
    public static string ToggleHandakuten(string s) => ChangeLast(s, c => Swap(c, HRow, PRow) ?? Swap(c, BRow, PRow));
    public static string ToggleSmall(string s) => ChangeLast(s, c => Swap(c, Big, Small));

    /// <summary>Меняет знак на парный в обе стороны; null, если пары нет.</summary>
    static char? Swap(char c, string a, string b)
    {
        int i = a.IndexOf(c);
        if (i >= 0) return b[i];
        i = b.IndexOf(c);
        return i >= 0 ? a[i] : null;
    }

    static string ChangeLast(string s, Func<char, char?> change)
    {
        if (s.Length == 0) return s;
        var last = s[^1];
        var kata = IsKatakana(last);
        if (change(kata ? (char)(last - 0x60) : last) is not { } to) return s;
        return s[..^1] + (kata ? (char)(to + 0x60) : to);
    }
}
