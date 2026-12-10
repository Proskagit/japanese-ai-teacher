using JapaneseCompanion.Core.Ai;
using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Core.Textbook;
using JapaneseCompanion.Infrastructure.Japanese;
using JapaneseCompanion.Infrastructure.Persistence;
using JapaneseCompanion.Infrastructure.Textbook;
using UglyToad.PdfPig.Writer;

/// <summary>Строки ниже придуманы для тестов, это не текст учебника.</summary>
public class TextbookTests : IDisposable
{
    readonly Db db = new(); readonly KanaReader kana = new(); readonly TextbookStore store;
    public TextbookTests() => store = new(db.Factory, kana);
    public void Dispose() => db.Dispose();

    static OcrPage Page(int n, params string[] lines) => new(n, [.. lines.Select((t, i) => new OcrLine(t.TrimEnd('~'), 0.1, 0.05 * i, 0.5, 0.02, t.EndsWith('~') ? 0.4 : 0.95))]);
    static ParsedBook Book(PageNumbers? numbers = null) => TextbookParser.Parse([
        Page(1, "まえがき"), Page(2, "第1課", "文型", "1.ねこです。", "2.いぬです。", "例文", "1.ねこですか。", "……はい、ねこです。"), Page(3, "だいめい", "A:こんにちは。", "B:こんにちは。"), Page(4, "練習A", "1.とりです。~", "44"),
        Page(5, "第0課", "文型", "1.山へ行きます。", "文例", "1.海へ行きますか。"), Page(6, "復習A", "1.さかなです。"), Page(7, "学習項目一覧"),
        Page(8, [.. Enumerable.Range(1, 10).Select(i => $"ことば(言葉){i}"), "ながいことば[～を]", "(長い言葉)2.14"])], numbers);

    [Fact]
    public void Lessons_sections_and_items_are_found()
    {
        var f = Book().Fragments; Assert.Equal(["1文型", "1例文", "1会話", "1練習A", "2文型", "2例文", "2復習"], f.Select(x => $"{x.Lesson}{x.Section}"));
        Assert.Equal("1.ねこです。\n2.いぬです。", f[0].Text); Assert.Equal("1.ねこですか。\n……はい、ねこです。", f[1].Text); Assert.Equal(3, f[2].Text.Split('\n').Length); Assert.Equal(FragmentStatus.Review, f[3].Status); Assert.Equal("1.とりです。", f[3].Text); Assert.Null(f[0].PrintedPage);
    }

    [Fact]
    public void Index_words_have_lessons() { var w = Book().Words; Assert.Equal(11, w.Count); Assert.Equal(("ながいことば[～を]", "長い言葉", 2), (w[^1].Kana, w[^1].Written, w[^1].Lesson)); }

    [Fact]
    public void Swapped_pages_are_put_in_printed_order()
    {
        var n = PageNumbers.For("8C26C2585F48D0E949E57BFE2AFFDF3F93BB0094DFEFD1C2522267567476DF78")!; Assert.Equal((74, 73, 40), (n.Printed(93), n.Printed(94), n.Printed(60))); Assert.Null(n.Printed(21)); Assert.Null(PageNumbers.For("x"));
        var f = TextbookParser.Parse([Page(86, "文型", "1.いち", "例文", "1.に"), Page(93, "文型", "1.さん", "例文", "1.よん"), Page(94, "問題", "1.ごはんを たべましたか。")], n).Fragments; Assert.Equal(1, f.Single(x => x.Section == "問題").Lesson); Assert.Equal(2, f[^1].Lesson);
    }

    [Fact]
    public async Task Search_finds_kanji_by_reading_and_edits_survive_reimport()
    {
        await store.ReplaceAsync(new() { Title = "a", Path = "a", Hash = "1" }, Fill(Book())); var f = Assert.Single(await store.FragmentsAsync(null, "やまへ")); Assert.Equal(2, f.Lesson);
        Assert.Empty(await store.FragmentsAsync(1, "やまへ")); Assert.Empty(await store.FragmentsAsync(null, "ひこうき")); Assert.Empty(await store.FragmentsAsync(null, "。"));
        await store.SaveTextAsync(f, "1.川へ行きます。"); await store.ReplaceAsync(new() { Title = "b", Path = "b", Hash = "2" }, Fill(Book()));
        Assert.Equal((FragmentStatus.Checked, "1.川へ行きます。"), Assert.Single(await store.FragmentsAsync(null, "かわへ")) is var g ? (g.Status, g.Text) : default); Assert.Equal(7, (await store.FragmentsAsync(null, null)).Count);
    }
    ParsedBook Fill(ParsedBook b) { foreach (var f in b.Fragments) f.Key = TextbookImporter.SearchKey(f.Text, kana); return b; }

    static OcrLine L(string text, double x, double y, double w = 0.4, double sure = 0.95) => new(text, x, y, w, 0.014, sure);
    /// <summary>Урок, затем страницы упражнений с заданной разметкой.</summary>
    static List<Fragment> Exercises(params OcrPage[] pages) => [.. TextbookParser.Parse([Page(1, "文型", "1.ねこです。", "例文", "1.ねこですか。"), Page(2, "A:はい。"), .. pages], null).Fragments.Where(f => f.PdfPage > 2)];

    [Fact]
    public void Line_read_twice_is_kept_once()
    {
        var f = Exercises(new OcrPage(3, [L("練習B", 0.1, 0.04, 0.07), L("b.れい:いぬ→ねこ", 0.1, 0.06, 0.6, 0), L("5.れい:いぬ→ねこ", 0.1, 0.06, 0.6, 0.9), L("1)とり→", 0.15, 0.09),
            L("4.いっしょにやまへ", 0.1, 0.3, 0.3, 0.5), L("やまへ", 0.27, 0.3, 0.06, 0.6), L("いきませんか。", 0.37, 0.3, 0.14)]));
        Assert.Equal(["5.れい:いぬ→ねこ\n1)とり→", "4.いっしょにやまへ\nいきませんか。"], f.Select(x => x.Text));
    }

    [Fact]
    public void Dialogue_on_the_right_belongs_to_its_number_and_pictures_below_to_the_exercise()
    {
        var f = Exercises(new OcrPage(3, [L("練習C", 0.1, 0.04, 0.07), L("1.", 0.11, 0.09, 0.03), L("2. 例", 0.11, 0.38, 0.06), L("A:あさ なにを しますか。", 0.54, 0.1), L("B:パンを たべます。", 0.54, 0.12), L("A:どこへ いきますか。", 0.54, 0.39), L("6", 0.94, 0.13, 0.02)]));
        Assert.Equal(["1.\nA:あさ なにを しますか。\nB:パンを たべます。", "2. 例\nA:どこへ いきますか。"], f.Select(x => x.Text));
        Assert.Equal(0.38 - 0.01, f[0].Y + f[0].H, 3); Assert.True(f[1].Y + f[1].H >= 0.94); Assert.True(f[0].X + f[0].W >= 0.9);
    }

    [Fact]
    public void Exercise_continues_on_next_page_and_listening_is_separate()
    {
        var f = Exercises(new OcrPage(3, [L("問題", 0.1, 0.05, 0.05), L("(19)", 0.06, 0.12, 0.8, 0.3), L("1.1)", 0.06, 0.123, 0.1), L("()2,1)()2)()3)()", 0.06, 0.26, 0.6), L("3.れい:あした(どこへ)いきますか。", 0.09, 0.73, 0.6), L("1)きのう(なにを)しましたか。", 0.15, 0.78, 0.5)]),
            new OcrPage(4, [L("2)けさ(なにを)たべましたか。", 0.16, 0.06, 0.5), L("4.れい:ねこ(が)います。", 0.12, 0.15, 0.5)]));
        Assert.Equal([TextbookParser.Listening, TextbookParser.Listening, "問題", "問題"], f.Select(x => x.Section));
        Assert.Equal(["1.1)", "()2,1)()2)()3)()"], f.Take(2).Select(x => x.Text));
        Assert.Equal((3, "3.れい:あした(どこへ)いきますか。\n1)きのう(なにを)しましたか。\n2)けさ(なにを)たべましたか。"), (f[2].PdfPage, f[2].Text)); Assert.Equal(4, f[3].PdfPage);
    }

    [Fact]
    public void Pictures_above_first_item_and_review_pictures_belong_to_the_item()
    {
        var f = Exercises(new OcrPage(3, [L("練習B", 0.1, 0.05, 0.07), L("れい たなか", 0.11, 0.1, 0.6, 0.5), L("1.れい:→たなかさんです。", 0.11, 0.28), L("2.れい:やまだ→", 0.11, 0.5)]),
            new OcrPage(4, [L("復習A", 0.1, 0.06, 0.08), L("1.れい:わたし(は)たなかです。", 0.11, 0.12), L("B:あちらです。", 0.2, 0.16, 0.14)]));
        Assert.Equal(["1.れい:→たなかさんです。\nれい たなか", "2.れい:やまだ→", "1.れい:わたし(は)たなかです。\nB:あちらです。"], f.Select(x => x.Text));
        Assert.Equal(0.05 + 0.014 + 0.01, f[0].Y, 3); Assert.Equal("復習", f[2].Section); Assert.True(f[2].X + f[2].W >= 0.9); Assert.True(f[2].Y + f[2].H >= 0.94);
    }

    [Theory]
    [InlineData("4)2.1)①", true)]
    [InlineData("(1)2.1)2)()", true)]
    [InlineData("5)8.010()", false)]
    [InlineData("2.180円の切手を", true)]
    [InlineData("4)→", false)]
    public void Speaker_icon_before_number_is_not_a_sub_item(string line, bool item)
    {
        var f = Exercises(new OcrPage(3, [L("問題", 0.1, 0.05, 0.05), L("1.れい:あした(どこへ)いきますか。", 0.1, 0.1), L(line, 0.1, 0.3)]));
        Assert.Equal(item ? 2 : 1, f.Count);
    }

    [Fact]
    public void Patterns_are_one_fragment_but_practice_asks_one_sentence()
    {
        var f = TextbookParser.Parse([Page(1, "文型", "1.ねこです。", "2.いぬです。", "例文", "1.ねこですか。", "……はい、ねこです。", "2.いぬですか。"), Page(2, "A:はい。")], null).Fragments;
        Assert.Equal(["1.ねこです。\n2.いぬです。", "1.ねこですか。\n……はい、ねこです。\n2.いぬですか。"], f.Take(2).Select(x => x.Text));
        string[] sentences = ["1.ねこです。", "2.いぬです。", "1.ねこですか。\n……はい、ねこです。", "2.いぬですか。"];
        Assert.Equal(sentences.Order(StringComparer.Ordinal), Enumerable.Range(1, 4).Select(i => LessonPractice.Pick(f, 1, i)!.Text).Order(StringComparer.Ordinal));
    }

    /// <summary>Строки распознавания уроков 5 и 6 настоящей книги лежат только в .local: текст учебника в репозиторий не кладём.</summary>
    [Fact(Skip = "Нужен .local/ocr-lesson6.json", SkipUnless = nameof(HasRealPages))]
    public void Real_lesson_pages_are_split_into_exercises()
    {
        var o = new System.Text.Json.JsonSerializerOptions();
        var f = TextbookParser.Parse(System.Text.Json.JsonSerializer.Deserialize<List<OcrPage>>(File.ReadAllText(RealPages!), o)!, PageNumbers.For("8c26c2585f48d0e949e57bfe2affdf3f93bb0094dfefd1c2522267567476df78")).Fragments;
        string Items(int page, string section) => string.Join(",", f.Where(x => x.PdfPage == page && x.Section == section).Select(x => x.Text[..1]));
        Assert.Equal("1,2,3,4,5", Items(70, "練習A")); Assert.Equal("5,6,7", Items(72, "練習B")); Assert.Equal("1,2,3", Items(73, "練習C"));
        Assert.Equal("1,(", Items(74, TextbookParser.Listening)); Assert.Equal("3,4", Items(74, "問題")); Assert.Equal("5,6", Items(75, "問題"));
        Assert.All(f.Where(x => x.PdfPage == 73), x => Assert.Contains("A:", x.Text));
    }
    static string? RealPages => Enumerable.Range(0, 8).Select(i => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, string.Concat(Enumerable.Repeat("../", i)), ".local", "ocr-lesson6.json"))).FirstOrDefault(File.Exists);
    public static bool HasRealPages => RealPages is not null;

    [Theory]
    [InlineData(true, null, "みんなの日本語", "初級Ⅰ 第3版", "本冊")]
    [InlineData(true, null, "みんなの 日本語", "初級 l", "第３版")]
    [InlineData(false, "вторая часть", "みんなの日本語", "初級Ⅱ 第3版", "本冊")]
    [InlineData(false, "2-е издание", "みんなの日本語", "初級Ⅰ 第2版", "本冊")]
    [InlineData(false, "перевод", "みんなの日本語", "初級Ⅰ 第3版", "翻訳・文法解説 ロシア語版")]
    [InlineData(false, "среднего", "みんなの日本語", "中級Ⅰ", "本冊")]
    [InlineData(null, null, "みんなの日本語", "初級Ⅰ", "本冊")]
    [InlineData(null, null, "まえがき", "初級Ⅰ 第3版", "")]
    public void Title_page_is_checked(bool? ok, string? reason, params string[] lines)
    {
        var c = TextbookEdition.Title([Page(1, "表紙"), Page(3, lines)]); Assert.Equal(ok, c.Title);
        if (reason != null) Assert.Contains(reason, c.Reason);
    }

    [Fact]
    public void Preface_and_late_pages_are_not_title_pages()
    {
        string[] preface = ["みんなの日本語 初級Ⅰ 第3版", .. Enumerable.Repeat("この本は翻訳・文法解説と一緒に使います。", 20)];
        Assert.Null(TextbookEdition.Title([Page(2, preface)]).Title);
        Assert.Null(TextbookEdition.Title([.. Enumerable.Range(1, 8).Select(n => Page(n, "白")), Page(40, "みんなの日本語", "初級Ⅱ 第3版")]).Title);
    }

    [Fact]
    public void Without_title_first_lesson_headings_decide()
    {
        Assert.Equal(true, TextbookEdition.Lessons([Page(22, "第１課", "文型"), Page(30, "第3課")]).Title);
        Assert.Contains("вторая часть", TextbookEdition.Lessons([Page(22, "第26課", "文型"), Page(30, "第27課")]).Reason);
        Assert.Equal(false, TextbookEdition.Lessons([Page(1, "Chapter 1")]).Title);
    }

    class FrontOcr(OcrPage title) : IPageOcr
    {
        public List<string> Folders { get; } = [];
        public Task<IReadOnlyList<OcrPage>> ReadAsync(string folder, IProgress<int> done, CancellationToken ct) { Folders.Add(Path.GetFileName(folder)); return Task.FromResult<IReadOnlyList<OcrPage>>([title]); }
    }

    [Fact]
    public async Task Wrong_book_is_refused_before_reading_all_pages()
    {
        var b = new PdfDocumentBuilder(); var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        for (int i = 0; i < 10; i++) b.AddPage(600, 800).AddPng(png, new(new(0, 0), new(600, 800)));
        var path = Path.Combine(db.Dir, "scan.pdf"); await File.WriteAllBytesAsync(path, b.Build(), TestContext.Current.CancellationToken);
        var ocr = new FrontOcr(Page(1, "みんなの日本語", "初級Ⅱ 第3版", "本冊"));
        var e = await Assert.ThrowsAsync<TextbookException>(() => new TextbookImporter(store, ocr, kana, TimeProvider.System).ImportAsync(path, new Progress<string>(), default));
        Assert.StartsWith("Это вторая часть", e.Message); Assert.Contains("3-е издание", e.Message); Assert.Equal(["front"], ocr.Folders); Assert.Null(await store.CurrentAsync());
    }

    class NoOcr : IPageOcr { public Task<IReadOnlyList<OcrPage>> ReadAsync(string folder, IProgress<int> done, CancellationToken ct) => throw new InvalidOperationException(); }

    class BookOcr : IPageOcr
    {
        public int Calls;
        public Task<IReadOnlyList<OcrPage>> ReadAsync(string folder, IProgress<int> done, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<OcrPage>>(Path.GetFileName(folder) == "front" ? [Page(1, "みんなの日本語", "初級Ⅰ 第3版", "本冊")] : [Page(9, "文型", "1.ねこです。", "例文", "1.ねこですか。"), Page(10, "A:はい。"), Page(11, "練習B", "1.れい:いぬ→ねこ")]);
        }
    }

    [Fact]
    public async Task Same_book_imported_again_is_parsed_from_saved_lines_and_keeps_edits()
    {
        var b = new PdfDocumentBuilder(); var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        for (int i = 0; i < 12; i++) b.AddPage(600, 800).AddPng(png, new(new(0, 0), new(600, 800)));
        var path = Path.Combine(db.Dir, "book.pdf"); await File.WriteAllBytesAsync(path, b.Build(), TestContext.Current.CancellationToken);
        var ocr = new BookOcr(); var cache = Path.Combine(db.Dir, "textbook"); var importer = new TextbookImporter(store, ocr, kana, TimeProvider.System, cache);
        Assert.True(await importer.ImportAsync(path, new Progress<string>(), default)); Assert.Equal(2, ocr.Calls); Assert.Single(Directory.GetFiles(cache, "ocr-*.json"));
        var f = (await store.FragmentsAsync(1, null))[0]; await store.SaveTextAsync(f, "1.いぬです。");
        Assert.False(await importer.ImportAsync(path, new Progress<string>(), default)); Assert.Equal(2, ocr.Calls);
        Assert.Equal("1.いぬです。", (await store.FragmentsAsync(1, null))[0].Text); Assert.Equal(4, (await store.FragmentsAsync(null, null)).Count);
    }

    [Fact]
    public async Task Text_layer_is_read_and_unknown_book_is_refused()
    {
        var b = new PdfDocumentBuilder(); var font = b.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica); var p = b.AddPage(600, 800);
        p.AddText("First line of the page", 20, new(60, 700), font); p.AddText("Second line", 12, new(60, 600), font); var path = Path.Combine(db.Dir, "t.pdf"); await File.WriteAllBytesAsync(path, b.Build(), TestContext.Current.CancellationToken);
        using (var pdf = PdfFile.Open(path)) { var t = PdfFile.Text(pdf.GetPage(1))!; Assert.Equal(["Firstlineofthepage", "Secondline"], t.Lines.Select(l => l.Text)); Assert.InRange(t.Lines[0].Y, 0.08, 0.12); }
        var importer = new TextbookImporter(store, new NoOcr(), kana, TimeProvider.System);
        await Assert.ThrowsAsync<TextbookException>(() => importer.ImportAsync(path, new Progress<string>(), default)); Assert.Null(await store.CurrentAsync());
        await File.WriteAllTextAsync(path, "не pdf", TestContext.Current.CancellationToken); await Assert.ThrowsAsync<TextbookException>(() => importer.ImportAsync(path, new Progress<string>(), default));
    }

    const string Ok = """{"verdict":"correct","recommended":"","explanationRu":""}""", Ask = """{"questionJa":"どこへ 行（い）きますか。","questionKana":"どこへ こうきますか。","questionRu":"Куда вы идёте?","hintJa":"昼ごはんを食べます。","hintKana":"ちゅうごはんを たべます。","hintRu":"Обедаю.","sampleKana":"","sampleRu":"Перевод образца."}""";

    [Fact]
    public async Task Lesson_asks_six_questions_with_real_source()
    {
        await store.ReplaceAsync(new() { Title = "a", Path = "a", Hash = "1" }, Fill(Book())); var ai = new FakeAi(false).Text([Ask, .. Enumerable.Repeat(new[] { Ok, Ask }, 5).SelectMany(x => x), Ok]); var d = new DialogueService(db.Store, [ai], kana, TimeProvider.System, null, store);
        var s = await d.StartAsync(LessonPractice.SceneId(2), "fake"); Assert.Equal("どこへいきますか。", s.Turns[0].Kana.Replace(" ", "")); Assert.Equal("ひるごはんをたべます。", s.Turns[0].HintKana); Assert.Matches("Чтение: (やまへいきます|うみへいきますか)。\nПеревод AI: Перевод образца.$", s.Turns[0].Task); Assert.Matches("^урок 2, с. PDF 5, (文型|例文)$", s.Turns[0].Source);
        var repeat = await d.AnswerAsync(s, await d.AddLearnerTurnAsync(s, "もういちどおねがいします", null), default); Assert.Equal(s.Turns[0].Kana, repeat.Kana); Assert.Equal("1", s.LineId);
        for (int i = 0; i < 6; i++) await d.AnswerAsync(s, await d.AddLearnerTurnAsync(s, "かいしゃへいきます", null), default);
        Assert.Equal(SessionStatus.Finished, s.Status); Assert.Equal(6, ai.Requests.Count(r => r.Name == "question")); Assert.Null(s.Turns[^1].Source);
    }

    [Fact]
    public async Task Failed_lesson_start_keeps_current_session()
    {
        var d = new DialogueService(db.Store, [new FakeAi(false)], kana, TimeProvider.System, null, store); var s = await d.StartAsync("cafe", "fake");
        Assert.Contains("не найден", (await Assert.ThrowsAsync<AiException>(() => d.StartAsync("lesson-3", "fake"))).Message); Assert.Equal(s.Id, (await db.Store.FindActiveAsync())!.Id);
    }
}
