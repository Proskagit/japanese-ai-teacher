namespace JapaneseCompanion.Core.Japanese;

/// <summary>Простые формы глагола из основы ます: て, た, ない, словарная, たい и формы уроков 13–25.</summary>
public static class Verbs
{
    // Основа на -и, но глагол второй группы: みます → みる.
    static readonly HashSet<string> Second = ["み", "おき", "い", "かり", "あび", "でき", "おり", "き", "に", "たり", "おち", "しんじ"];
    // Основа на -し, но глагол первой группы: はなします → はなす. Остальные на -し — する.
    static readonly HashSet<string> FirstSu = ["はなし", "かし", "だし", "けし", "おし", "さがし", "なおし", "わたし", "かえし", "なくし", "ひっこし", "おとし", "まわし", "うつし"];
    const string IRow = "いきぎしちにびみり", URow = "うくぐすつぬぶむる", ARow = "わかがさたなばまら";

    public enum Kind { First, Second, Suru, Kuru }

    public static Kind Of(string stem) =>
        stem == "き" ? Kind.Kuru
        : stem.EndsWith('し') && !FirstSu.Contains(stem) ? Kind.Suru
        : Second.Contains(stem) || !IRow.Contains(stem[^1]) ? Kind.Second : Kind.First;

    /// <summary>Форма て: かきます → かいて, のみます → のんで.</summary>
    public static string Te(string stem) => Te(stem, "て", "で");
    public static string Ta(string stem) => Te(stem, "た", "だ");

    static string Te(string stem, string t, string d)
    {
        if (Of(stem) != Kind.First) return stem + t;
        var head = stem[..^1];
        if (stem == "いき") return "いっ" + t;
        return stem[^1] switch
        {
            'い' or 'ち' or 'り' => head + "っ" + t,
            'み' or 'び' or 'に' => head + "ん" + d,
            'き' => head + "い" + t,
            'ぎ' => head + "い" + d,
            _ => head + "し" + t,
        };
    }

    /// <summary>Форма ない без ない: かき → かか, たべ → たべ, し → し, き → こ.</summary>
    public static string Nai(string stem) => Of(stem) switch
    {
        Kind.Kuru => "こ",
        Kind.First => stem[..^1] + ARow[IRow.IndexOf(stem[^1])],
        _ => stem,
    };

    /// <summary>Словарная форма: かき → かく, たべ → たべる, し → する, き → くる.</summary>
    public static string Dictionary(string stem) => Of(stem) switch
    {
        Kind.Kuru => "くる",
        Kind.Suru => stem[..^1] + "する",
        Kind.First => stem[..^1] + URow[IRow.IndexOf(stem[^1])],
        _ => stem + "る",
    };

    public static IEnumerable<(string Form, string Note)> Plain(string stem)
    {
        var te = Te(stem); var ta = Ta(stem); var nai = stem == "あり" ? "" : Nai(stem);
        yield return (te, " — форма て");
        yield return (ta, " — прошедшее, простая форма");
        yield return (Dictionary(stem), " — словарная форма");
        yield return (te[..^1] + (te[^1] == 'て' ? "ても" : "でも"), " — «даже если…»");
        yield return (ta + "ら", " — «если…, когда…»");
        yield return (ta[..^1] + (ta[^1] == 'た' ? "たり" : "だり"), " — «то…, то…»");
        yield return (stem + "たい", " — хочу…");
        yield return (stem + "たくない", " — не хочу…");
        yield return (stem + "たくありません", " — не хочу…");
        // かいに いきます — «иду, чтобы купить». Основа из одного знака い слишком часто встречается внутри слов.
        if (stem != "い") yield return (stem + "に", " — «чтобы…» (〜に いきます)");
        yield return (stem + "たかった", " — хотел…");
        yield return (stem + "ながら", " — одновременно с…");
        if (nai.Length == 0) yield break;
        yield return (nai + "ない", " — отрицание, простая форма");
        yield return (nai + "なかった", " — отрицание в прошедшем, простая форма");
        yield return (nai + "ないで", " — «не…» (в просьбе)");
        yield return (nai + "なければ", " — «если не…»; なければ なりません — «нужно»");
        yield return (nai + "なくても", " — «можно не…»");
    }
}
