using JapaneseCompanion.Core.Japanese;

namespace JapaneseCompanion.Core.Conversation;

/// <summary>Four exercises from lesson 6, printed page 51. Page images are read from the learner's PDF.</summary>
public sealed record PictureExerciseItem(string Prompt, string[] Answers);
public sealed record PictureExercise(string Title, string Instruction, string Sample, double X, double Y, double W, double H, PictureExerciseItem[] Items);

public static class Lesson6PicturePractice
{
    public const int Lesson = 6;
    public const int PrintedPage = 51;
    // This edition has 20 preliminary PDF pages before printed page 1. Never store page scans here.
    public const int DefaultPdfPage = PrintedPage + 20;

    public static readonly PictureExercise[] Exercises =
    [
        new("1. Что делают на картинках", "Посмотрите на выделенную картинку и скажите полную фразу.", "Образец: ラジオを聞きます。", .077, .127, .564, .095,
        [
            new("Что делает человек?", ["水を飲みます", "みずをのみます"]),
            new("Что делает человек?", ["本を読みます", "ほんをよみます"]),
            new("Что делает человек?", ["手紙を書きます", "てがみをかきます"]),
            new("Что делает человек?", ["写真を撮ります", "しゃしんをとります"])
        ]),
        new("2. Ответьте на вопросы", "Ответьте на вопрос по-японски: согласитесь или откажите, как указано в скобках.", "Образец: たばこを吸いますか。（いいえ） → いいえ、吸いません。", .075, .278, .56, .12,
        [
            new("お酒を飲みますか。（いいえ）", ["いいえ、飲みません", "いいえ、のみません"]),
            new("あした日本語を勉強しますか。（はい）", ["はい、日本語を勉強します", "はい、にほんごをべんきょうします"]),
            new("けさ朝ごはんを食べましたか。（はい）", ["はい、朝ごはんを食べました", "はい、あさごはんをたべました"]),
            new("きのうの晩サッカーを見ましたか。（いいえ）", ["いいえ、サッカーを見ませんでした", "いいえ、さっかーをみませんでした"])
        ]),
        new("3. Что вы делаете с этим?", "Посмотрите на картинку и задайте вопрос с 何を, затем ответьте полной фразой.", "Образец: 買います → 何を買いますか。……かばんを買います。", .077, .512, .564, .093,
        [
            new("勉強します · にほんごの本", ["日本語を勉強します", "にほんごをべんきょうします"]),
            new("飲みます · бутылка с напитком", ["ジュースを飲みます", "じゅーすをのみます"]),
            new("食べました · рыба", ["魚を食べました", "さかなをたべました"]),
            new("買いました · хлеб и молоко", ["パンと牛乳を買いました", "ぱんとぎゅうにゅうをかいました"])
        ]),
        new("4. Что вы делаете в это время?", "Составьте полную фразу по времени и картинке. Для прошлого используйте прошедшее время.", "Образец: あした → あした何をしますか。……サッカーをします。", .077, .744, .564, .075,
        [
            new("きょうの午後 · レポート", ["きょうの午後レポートを書きます", "今日の午後レポートを書きます", "きょうのごごれぽーとをかきます"]),
            new("今晩 · телевизор", ["今晩テレビを見ます", "こんばんテレビをみます"]),
            new("きのう · чтение книги", ["きのう本を読みました", "昨日本を読みました", "きのうほんをよみました"]),
            new("おととい · универмаг", ["おとといデパートへ行きました", "おとといデパートに行きました", "一昨日デパートへ行きました", "おとといでぱーとへいきました"])
        ])
    ];

    public static bool IsCorrect(int exercise, int item, string answer)
    {
        if (exercise < 0 || exercise >= Exercises.Length || item < 0 || item >= Exercises[exercise].Items.Length) return false;
        var key = KanaText.Key(answer);
        return key.Length > 0 && Exercises[exercise].Items[item].Answers.Any(a => KanaText.Key(a) == key);
    }
}
