using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JapaneseCompanion.Core.Ai;
using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Core.Learning;
using JapaneseCompanion.Core.Speech;
using JapaneseCompanion.Core.Textbook;
using JapaneseCompanion.Desktop;
using JapaneseCompanion.Desktop.ViewModels;
using JapaneseCompanion.Desktop.Views;
using JapaneseCompanion.Infrastructure.Ai;
using JapaneseCompanion.Infrastructure.Japanese;
using JapaneseCompanion.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

[assembly: AvaloniaTestApplication(typeof(TestApp))]
public static class TestApp { public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }); }

class FakeTeacher : IAiProvider
{
    public bool Offline; public List<AiRequest> Requests = [];
    bool Ask(AiRequest r) { Requests.Add(r); return Offline; }
    public string Id => OllamaProvider.ProviderId; public string Title => ""; public bool IsCloud => false;
    public Task<AiResponse> CompleteAsync(AiRequest r, CancellationToken ct) => Ask(r) ? throw new AiException(AiError.Unavailable, "Нет связи.")
        : Task.FromResult(new AiResponse(r.Name switch
        {
            "route" => """{"next":"seat"}""",
            "part" => """{"word":"なんめいさまですか","ru":"сколько вас?"}""",
            "help" => """{"kind":"word","phraseJa":"すみません、薬屋はどこですか。","phraseKana":"すみません、くすりやは どこですか。","phraseRu":"Извините, где аптека?","words":[{"kana":"くすりや","ru":"аптека"}],"explanationRu":"Аптека - くすりや.","replyJa":"","replyKana":"","replyRu":"","hintKana":"","hintRu":""}""",
            "open" => """{"replyJa":"いらっしゃいませ。今日はどうしますか。","replyKana":"いらっしゃいませ。きょうは どう しますか。","replyRu":"Добро пожаловать. Что будем делать сегодня?","hintKana":"みじかく おねがいします。","hintRu":"Покороче, пожалуйста."}""",
            "dialogue" => """{"verdict":"correct","recommended":"","explanationRu":"","replyJa":"はい、わかりました。","replyKana":"はい、わかりました。","replyRu":"Хорошо.","hintKana":"","hintRu":"","finished":false}""",
            _ => """{"verdict":"minor_error","recommended":"ふたりです","explanationRu":"Нужно です."}"""
        }, "m", 1, 1));
}
class FakeSound : ITextToSpeech, IAudioPlayer, IAudioRecorder, ISpeechToText, IEngines
{
    public AudioClip Clip = new([.. Enumerable.Range(0, 32000).Select(i => (byte)(i % 2 == 0 ? 0 : 40))], 16000);
    public List<string> Spoken = []; public List<int> Voices = [];
    public Task<IReadOnlyList<Voice>> GetVoicesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<Voice>>([new(2, "Shikoku Metan", "VOICEVOX:四国めたん", Gender.Female), new(11, "Kurono Takehiro", "VOICEVOX:玄野武宏", Gender.Male), new(3, "Zundamon", "VOICEVOX:ずんだもん")]);
    public Task<AudioClip> SynthesizeAsync(string text, int voice, double speed, CancellationToken ct) { Spoken.Add(text); Voices.Add(voice); return Task.FromResult(Clip); }
    public Task PlayAsync(AudioClip clip, CancellationToken ct) => Task.CompletedTask;
    public IReadOnlyList<string> Microphones => ["Krisp Microphone", "Микрофон (fifine Microphone)"];
    public void Start(string? microphone) { }
    public Task<AudioClip> StopAsync() => Task.FromResult(Clip);
    public Task<string> TranscribeAsync(AudioClip audio, SpeechLanguage language, CancellationToken ct) => Task.FromResult(language == SpeechLanguage.Russian ? "аптека" : "一人です");
    public Func<Action<string, EngineState>, Task>? Before;
    public Task StartAsync(Action<string, EngineState> report, CancellationToken ct) { if (Before is { } b) { Before = null; return b(report); } report("Озвучка", EngineState.Ready); return Task.CompletedTask; }
}
class NoSecrets : ISecretStore { public string? Load(string name) => null; public void Save(string name, string value) { } public void Delete(string name) { } }

public class UiTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jc-ui").FullName;
    readonly FakeTeacher teacher = new(); readonly FakeSound sound = new();
    public void Dispose()
    {
        // Фоновая копия прогресса может ещё дописываться.
        for (int i = 0; ; i++) try { SqliteConnection.ClearAllPools(); Directory.Delete(dir, true); return; } catch (IOException) when (i < 50) { Thread.Sleep(100); }
    }

    (MainWindow, MainViewModel) Open(SetupViewModel? setup = null)
    {
        var db = new AppDbFactory(Path.Combine(dir, "companion.db")); db.Initialize();
        var kana = new KanaReader(); var store = new DialogueStore(db); var settings = new AppSettings(new(db)); var books = new TextbookStore(db, kana);
        var course = new CourseRunner(new MemoryStore(db), new ReviewStore(db), kana, TimeProvider.System, books); var dialogue = new DialogueService(store, [teacher], kana, TimeProvider.System, null, books, course); var textbook = new TextbookViewModel(books, new(books, new JapaneseCompanion.Infrastructure.Textbook.NdlOcr(""), kana, TimeProvider.System), NullLogger<TextbookViewModel>.Instance);
        var view = new SettingsViewModel(settings, dialogue, sound, new ChatGptProvider(new(), new NoSecrets()), sound, new(new(db), settings, NullLogger<BackupViewModel>.Instance), new(new(new(), new NoSecrets(), new(db), "test"), NullLogger<SyncViewModel>.Instance), NullLogger<SettingsViewModel>.Instance);
        var vm = new MainViewModel(dialogue, store, new VoiceInput(sound, kana), sound, sound, sound, settings, view, sound, new([teacher]), new LearningMemory(new MemoryStore(db), kana, TimeProvider.System), textbook, course, new CustomSceneStore(db, TimeProvider.System), NullLogger<MainViewModel>.Instance, setup);
        var w = new MainWindow { DataContext = vm }; w.Show();
        return (w, vm);
    }

    static async Task Until(Func<bool> ready) { for (int i = 0; i < 500 && !ready(); i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(10); } Dispatcher.UIThread.RunJobs(); Assert.True(ready()); }
    static TextBox Box(Window w) => w.FindControl<TextBox>("InputBox")!;
    static void Type(Window w, string keys) { Box(w).Focus(); foreach (var k in keys) { w.KeyTextInput(k.ToString()); Dispatcher.UIThread.RunJobs(); } }
#pragma warning disable CS0618
    static void Shot(Window w, string name) { var d = Environment.GetEnvironmentVariable("JC_SHOTS"); if (d is not null) { Dispatcher.UIThread.RunJobs(); w.CaptureRenderedFrame()!.Save(Path.Combine(d, name + ".png")); } }
    static async Task Cafe(MainViewModel vm) { vm.StartSceneCommand.Execute(Scenes.Cafe); await Until(() => vm.Turns.Count == 1 && !vm.StartSceneCommand.IsRunning); }

    [AvaloniaFact]
    public async Task Setup_screen_covers_window_until_engines_are_ready()
    {
        var parts = new[] { new FakePart("Распознавание речи", 360L << 20), new FakePart("Озвучка VOICEVOX", 2L << 30), new FakePart("Ollama", 1700L << 20), new FakePart("Преподаватель: модель gemma4:12b", 7500L << 20) };
        var setup = new SetupViewModel(new(dir, parts, new(new())), NullLogger<SetupViewModel>.Instance);
        var (w, vm) = Open(setup); var init = vm.InitializeAsync();
        await Until(() => setup.IsVisible); Assert.True(w.FindControl<StackPanel>("SetupPanel")!.IsEffectivelyVisible); Assert.Empty(vm.Engines);
        Shot(w, "setup");
        await setup.StartCommand.ExecuteAsync(null); await init;
        Assert.False(w.FindControl<StackPanel>("SetupPanel")!.IsEffectivelyVisible); Assert.NotEmpty(vm.Engines);
    }

    [AvaloniaFact]
    public async Task Romaji_is_converted_and_enter_sends()
    {
        var (w, vm) = Open(); await Cafe(vm);
        Type(w, "hitori desu"); Assert.Equal("ひとり です", Box(w).Text); Assert.Equal(6, Box(w).CaretIndex);
        w.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); await Until(() => vm.Turns.Count == 3);
        Assert.Equal("ひとりです", vm.Turns[1].Kana); Assert.Equal("", vm.Input); Assert.Equal(2, sound.Spoken.Count);
    }

    [AvaloniaFact]
    public async Task Russian_word_is_answered_with_japanese_phrase()
    {
        var (w, vm) = Open(); await Cafe(vm);
        Type(w, "sumimasen аптека wa doko desu ka"); Assert.Equal("すみません аптека は どこ です か", Box(w).Text);
        w.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); await Until(() => vm.Turns.Count == 3 && !vm.IsBusy);
        Assert.Equal("help", teacher.Requests.Last().Name); var said = vm.Turns[1];
        Assert.True(said.HasCorrection); Assert.False(said.CanDispute); Assert.Equal("По-японски это так:", said.VerdictText); Assert.Equal("Аптека - くすりや. Скажите фразу целиком по-японски.", said.Explanation);
        Assert.Equal(vm.Turns[0].Kana, vm.Turns[2].Kana); Assert.Equal("すみません、くすりやは どこですか。", vm.Turns[2].HintKana);
        Shot(w, "russian-word");
    }

    [AvaloniaFact]
    public async Task Typing_in_the_middle_keeps_caret()
    {
        var (w, vm) = Open(); await Cafe(vm); Type(w, "mizukudasai"); Box(w).CaretIndex = 2; Type(w, "wo");
        Assert.Equal("みずをください", Box(w).Text); Assert.Equal(3, Box(w).CaretIndex);
    }

    [AvaloniaFact]
    public async Task Screen_keyboard_edits_text()
    {
        var (w, vm) = Open(); await Cafe(vm); vm.ShowKeyboard = true; Dispatcher.UIThread.RunJobs();
        foreach (var key in new[] { "か", "゛", "き", "よ", "小", "あ", "←" })
            w.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("key") && b.Content as string == key).RaiseEvent(new(Button.ClickEvent));
        Assert.Equal("がきょ", Box(w).Text); Shot(w, "keyboard");
    }

    [AvaloniaFact]
    public async Task Voice_goes_to_input_for_confirmation()
    {
        var (w, vm) = Open(); await Cafe(vm); Assert.Contains("fifine", vm.Settings.Microphone);
        // Зажатая кнопка «Говорить»: запись до отпускания.
        var mic = w.FindControl<Button>("MicButton")!; var at = mic.TranslatePoint(new(mic.Bounds.Width / 2, mic.Bounds.Height / 2), w)!.Value;
        w.MouseDown(at, MouseButton.Left); await Until(() => vm.IsRecording); Assert.False(vm.CanSend); Assert.True(mic.IsEffectivelyEnabled);
        await Task.Delay(MainViewModel.HoldThreshold + TimeSpan.FromMilliseconds(50)); w.MouseUp(at, MouseButton.Left); await Until(() => vm.Input.Length > 0);
        Assert.Equal("ひとりです。", vm.Input); Assert.Single(vm.Turns);
        // Зажатое колёсико в любом месте окна.
        w.MouseDown(new(20, 20), MouseButton.Middle); await Until(() => vm.IsRecording);
        await Task.Delay(MainViewModel.HoldThreshold + TimeSpan.FromMilliseconds(50)); w.MouseUp(new(20, 20), MouseButton.Middle); await Until(() => !vm.IsRecording && !vm.IsRecognizing);
        Assert.Equal("ひとりです。ひとりです。", vm.Input);
        // Короткий щелчок оставляет запись включённой до следующего.
        w.MouseDown(at, MouseButton.Left); w.MouseUp(at, MouseButton.Left); await Until(() => vm.IsRecording); await Task.Delay(MainViewModel.HoldThreshold); Assert.True(vm.IsRecording);
        w.MouseDown(at, MouseButton.Left); w.MouseUp(at, MouseButton.Left); await Until(() => !vm.IsRecording && !vm.IsRecognizing); Shot(w, "voice");
        vm.Input = ""; Type(w, "hon"); await Say(vm); Assert.Equal("ほんひとりです。", vm.Input);
        // «По-русски» дописывает русское слово через пробел и распознаёт русской моделью.
        var ru = w.FindControl<Button>("RuMicButton")!; var rat = ru.TranslatePoint(new(ru.Bounds.Width / 2, ru.Bounds.Height / 2), w)!.Value;
        w.MouseDown(rat, MouseButton.Left); await Until(() => vm.IsRecordingRussian); Assert.False(vm.IsRecordingJapanese); Assert.Equal("Отпустите — готово", vm.RuMicText);
        await Task.Delay(MainViewModel.HoldThreshold + TimeSpan.FromMilliseconds(50)); w.MouseUp(rat, MouseButton.Left); await Until(() => !vm.IsRecording && !vm.IsRecognizing);
        Assert.Equal("ほんひとりです。 аптека", vm.Input);
    }
    static async Task Say(MainViewModel vm) { vm.ToggleRecordingCommand.Execute(null); await Until(() => vm.IsRecording); vm.ToggleRecordingCommand.Execute(null); await Until(() => !vm.IsRecording && !vm.IsRecognizing); }

    [AvaloniaFact]
    public async Task Double_click_translates_word()
    {
        var (w, vm) = Open(); await Cafe(vm);
        var block = w.GetVisualDescendants().OfType<SelectableTextBlock>().First(b => b.Text == vm.Turns[0].Kana && b.IsEffectivelyVisible);
        var p = block.TranslatePoint(block.TextLayout.HitTestTextPosition(block.Text!.IndexOf("です")).Center, w)!.Value;
        for (int i = 0; i < 2; i++) { w.MouseDown(p, MouseButton.Left); w.MouseUp(p, MouseButton.Left); }
        await Until(() => vm.WordRu is not null && vm.WordRu != "Перевожу…");
        Assert.Equal("です", block.SelectedText); Assert.Contains("связка", vm.WordRu); Assert.True(w.FindControl<Avalonia.Controls.Primitives.Popup>("WordPopup")!.IsOpen); Shot(w, "word");
    }

    [AvaloniaFact]
    public async Task Selected_part_is_translated_by_right_click()
    {
        var (w, vm) = Open(); await Cafe(vm); Dispatcher.UIThread.RunJobs();
        var block = w.GetVisualDescendants().OfType<SelectableTextBlock>().First(b => b.Text == vm.Turns[0].Kana && b.IsEffectivelyVisible);
        int at = block.Text!.IndexOf("なんめい"); block.SelectionStart = at; block.SelectionEnd = block.Text.IndexOf("。", at);
        var p = block.TranslatePoint(block.TextLayout.HitTestTextPosition(at + 2).Center, w)!.Value; w.MouseDown(p, MouseButton.Right); w.MouseUp(p, MouseButton.Right);
        await Until(() => vm.WordRu is not null && vm.WordRu != "Перевожу…");
        Assert.Equal("part", teacher.Requests.Last().Name); Assert.Equal("сколько вас?", vm.WordRu); Assert.Equal("なんめいさまですか", vm.WordText); Assert.True(w.FindControl<Avalonia.Controls.Primitives.Popup>("WordPopup")!.IsOpen); Shot(w, "part");
        // Одно слово из словарика переводится без AI.
        w.FindControl<Avalonia.Controls.Primitives.Popup>("WordPopup")!.IsOpen = false; int asked = teacher.Requests.Count; block.SelectionStart = 0; block.SelectionEnd = block.Text.IndexOf("。");
        var q = block.TranslatePoint(block.TextLayout.HitTestTextPosition(2).Center, w)!.Value; w.MouseDown(q, MouseButton.Right); w.MouseUp(q, MouseButton.Right);
        await Until(() => vm.WordText != "なんめいさまですか" && vm.WordRu != "Перевожу…"); Assert.Equal("いらっしゃいませ", vm.WordText); Assert.False(vm.WordFromAi); Assert.Equal(asked, teacher.Requests.Count);
    }

    [AvaloniaFact]
    public async Task Progress_shows_weakness_until_disputed()
    {
        var (w, vm) = Open(); await Cafe(vm); await vm.TranslateWordAsync("みずを のみました", JapaneseCompanion.Core.Japanese.Glossary.Find("みずを のみました", 5)!);
        for (int i = 0; i < 2; i++) { await Cafe(vm); vm.Input = "ふたり"; vm.SendCommand.Execute(null); await Until(() => vm.Turns.Count == 3 && !vm.SendCommand.IsRunning); }
        vm.ToggleProgressCommand.Execute(null); await Until(() => vm.Progress is not null); Assert.Contains("です", Assert.Single(vm.Progress!.Weak).Title); Assert.Equal("のみます", Assert.Single(vm.Progress.Words).Word); Shot(w, "progress");
        vm.DeleteWordCommand.Execute(vm.Progress.Words[0]); await Until(() => vm.Progress!.Words.Count == 0);
        vm.ToggleProgressCommand.Execute(null); await Until(() => vm.Progress is null); vm.DisputeCommand.Execute(vm.Turns[1]); await Until(() => vm.Turns[1].Turn.Disputed); Shot(w, "disputed");
        vm.ToggleProgressCommand.Execute(null); await Until(() => vm.Progress is not null); Assert.Empty(vm.Progress!.Weak);
    }

    [AvaloniaFact]
    public async Task Hint_scrolls_into_view_and_answer_can_be_redone()
    {
        var (w, vm) = Open(); w.Height = 600; await Cafe(vm); vm.Input = "ふたり"; vm.SendCommand.Execute(null); await Until(() => vm.Turns.Count == 3 && !vm.SendCommand.IsRunning); Dispatcher.UIThread.RunJobs();
        var scroll = w.FindControl<ScrollViewer>("Scroll")!; Button Find(string text) => w.GetVisualDescendants().OfType<Button>().Last(x => x.Content as string == text && x.IsEffectivelyVisible);
        void Click(Button b) { var p = b.TranslatePoint(new(5, 5), w)!.Value; w.MouseDown(p, MouseButton.Left); w.MouseUp(p, MouseButton.Left); }
        Click(Find("Подсказка")); await Until(() => vm.Turns[2].ShowHint); Dispatcher.UIThread.RunJobs(); Shot(w, "hint");
        Assert.True(scroll.Extent.Height > scroll.Viewport.Height); Assert.True(scroll.Offset.Y + scroll.Viewport.Height >= scroll.Extent.Height - 13);
        vm.RedoCommand.Execute(vm.Turns[1]); await Until(() => vm.Turns.Count == 2 && !vm.IsBusy); Assert.True(vm.CanRecord); Shot(w, "redo");
        vm.Input = "ふたりです"; vm.SendCommand.Execute(null); await Until(() => vm.Turns.Count == 4); Assert.False(vm.Turns[1].CanRedo); Assert.True(vm.Turns[2].CanRedo);
    }

    [AvaloniaFact]
    public async Task Mistake_is_marked_and_sample_has_romaji()
    {
        var (w, vm) = Open(); w.Height = 860; vm.StartSceneCommand.Execute(LessonPractice.Scene(6)); await Until(() => vm.Turns.Count == 1 && !vm.StartSceneCommand.IsRunning);
        while (vm.Turns[^1].Turn.Step != "x:6.3.0") { int n = vm.Turns.Count; if (vm.Turns[^1].CanContinue) vm.ContinueCommand.Execute(vm.Turns[^1]); else vm.GiveUpCommand.Execute(vm.Turns[^1]); await Until(() => vm.Turns.Count > n && !vm.IsBusy); }
        Assert.Equal(["へ"], vm.Turns[^1].SampleCue.Where(p => p.Changed).Select(p => p.Text)); Assert.Equal(["で"], vm.Turns[^1].SampleAnswer.Where(p => p.Changed).Select(p => p.Text)); Assert.Equal("Покупаю газету на станции.", vm.Turns[^1].Ru);
        vm.ShowRomaji = true; Assert.Contains("restoran", vm.Turns[^1].SampleRomaji!.Replace("resuto", "resto")); Shot(w, "marked-sample");
        vm.Input = "えきへしんぶんをかいます"; vm.SendCommand.Execute(null); await Until(() => !vm.IsBusy && vm.Turns[^2].HasCorrection && vm.Turns[^2].Kana.StartsWith("えきへ")); Assert.Equal(["へ"], vm.Turns[^2].Said.Where(p => p.Changed).Select(p => p.Text));
        vm.ToggleHintCommand.Execute(vm.Turns[^1]); Shot(w, "marked-answer"); w.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark; Shot(w, "marked-dark");
        var said = w.GetVisualDescendants().OfType<SelectableTextBlock>().Last(b => b.Inlines?.Text == "えきへしんぶんをかいます"); said.BringIntoView(); Dispatcher.UIThread.RunJobs(); var at = said.TranslatePoint(said.TextLayout.HitTestTextPosition(0).Center + new Point(4, 0), w)!.Value;
        for (int i = 0; i < 2; i++) { w.MouseDown(at, MouseButton.Left); w.MouseUp(at, MouseButton.Left); } await Until(() => vm.WordText == "えき");
    }

    [AvaloniaFact]
    public async Task Progress_is_exported_and_restored_from_settings()
    {
        var (w, vm) = Open(); w.Height = 1250; await Cafe(vm); vm.Input = "ひとりです"; vm.SendCommand.Execute(null); await Until(() => !vm.IsBusy && vm.Turns.Count > 2); var b = vm.Settings.Backup; var folder = Directory.CreateDirectory(Path.Combine(dir, "Яндекс Диск")).FullName;
        vm.ToggleSettingsCommand.Execute(null); b.SetFolderCommand.Execute(folder); await Until(() => b.Folder == folder); var file = Assert.Single(Directory.GetFiles(folder));
        b.ChooseCommand.Execute(file); await Until(() => b.Question is not null); Assert.Contains("В копии: ваших ответов 1", b.Question); Shot(w, "backup");
        bool restart = false; b.RestartNeeded += () => restart = true; b.RestoreCommand.Execute(null); await Until(() => restart); Assert.True(File.Exists(Path.Combine(dir, "companion.db.restore"))); App.Restart = false;
        var (_, again) = Open(); await Until(() => again.Message is not null); Assert.Contains("восстановлен из копии", again.Message); Assert.Equal(folder, again.Settings.Backup.Folder);
    }

    [Fact]
    public void Old_data_folder_is_renamed_once()
    {
        string old = Path.Combine(dir, "JapaneseCompanion"), now = Path.Combine(dir, "JapaneseAITeacher"); Assert.Equal(now, AppPaths.DataFolder(dir)); AppPaths.RenameOldData(dir); Assert.False(Directory.Exists(now));
        Directory.CreateDirectory(old); File.WriteAllText(Path.Combine(old, "companion.db"), "1"); Assert.Equal(old, AppPaths.DataFolder(dir));
        if (OperatingSystem.IsWindows()) using (File.OpenRead(Path.Combine(old, "companion.db"))) { AppPaths.RenameOldData(dir); Assert.Equal(old, AppPaths.DataFolder(dir)); }
        AppPaths.RenameOldData(dir); Assert.Equal(now, AppPaths.DataFolder(dir)); Assert.Equal("1", File.ReadAllText(Path.Combine(now, "companion.db"))); Assert.False(Directory.Exists(old));
        Directory.CreateDirectory(old); AppPaths.RenameOldData(dir); Assert.True(File.Exists(Path.Combine(now, "companion.db")));
    }

    [AvaloniaFact]
    public async Task Each_session_has_its_own_voice()
    {
        var (w, vm) = Open(); await Until(() => vm.Settings.Voices.Count == 4); Assert.Equal(SettingsViewModel.Rotation, vm.Settings.Voice); Assert.Equal("Shikoku Metan", vm.Settings.Voices[1].Title);
        await Cafe(vm); var first = vm.Turns[0].Turn; vm.Input = "ひとりです"; vm.SendCommand.Execute(null); await Until(() => !vm.IsBusy && vm.Turns.Count > 2); int a = sound.Voices[^1]; Assert.Contains(a, new[] { 2, 11 }); Assert.Contains(a == 2 ? "四国めたん" : "玄野武宏", vm.Credit);
        await Cafe(vm); int b = sound.Voices[^1]; Assert.Equal(a == 2 ? 11 : 2, b);
        vm.OpenHistoryCommand.Execute(vm.History.First(h => h.Session.Turns[0].Id == first.Id)); Assert.Contains(a == 2 ? "四国めたん" : "玄野武宏", vm.Credit); vm.BackToCurrentCommand.Execute(null); Assert.Contains(b == 2 ? "四国めたん" : "玄野武宏", vm.Credit);
        vm.Settings.Voice = vm.Settings.Voices[3]; await Cafe(vm); Assert.Equal(3, sound.Voices[^1]); Shot(w, "voices");
    }

    [AvaloniaFact]
    public async Task Own_scene_is_created_played_and_deleted()
    {
        var (w, vm) = Open(); await Until(() => vm.Engines.Count > 0); Assert.Equal(Scenes.All.Count, vm.SceneList.Count);
        vm.NewSceneCommand.Execute(null); Assert.False(vm.CanSaveScene); vm.SceneTitle = "Парикмахерская"; vm.ScenePartner = "парикмахер"; vm.SceneGoal = "записаться на стрижку"; Shot(w, "own-scene-form");
        vm.SaveSceneCommand.Execute(null); await Until(() => vm.Turns.Count == 1 && !vm.IsBusy); Assert.Equal("Парикмахерская", vm.Title); Assert.Contains("きょうは", vm.Turns[0].Turn.Kana);
        Assert.Equal("open", teacher.Requests.Last().Name); Assert.Contains("парикмахер", teacher.Requests.Last().Input);
        vm.Input = "みじかく おねがいします"; vm.SendCommand.Execute(null); await Until(() => !vm.IsBusy && vm.Turns.Count == 3); Assert.Equal("dialogue", teacher.Requests.Last().Name); Shot(w, "own-scene");
        var scene = vm.SceneList.Last(); Assert.True(scene.IsFree); vm.EditSceneCommand.Execute(scene); Assert.Equal("Сохранить", vm.SaveSceneText); vm.SceneTitle = "Стрижка"; vm.SaveSceneCommand.Execute(null); await Until(() => vm.SceneList.Last().Title == "Стрижка");
        vm.DeleteSceneCommand.Execute(vm.SceneList.Last()); await Until(() => vm.SceneList.Count == Scenes.All.Count); Assert.Equal("Своя сцена", vm.History[0].Title);
        var (_, again) = Open(); await Until(() => again.Engines.Count > 0); Assert.Equal(Scenes.All.Count, again.SceneList.Count);
    }

    [AvaloniaFact]
    public async Task Yandex_disk_asks_for_code()
    {
        var (w, vm) = Open(); w.Height = 1250; await Until(() => vm.Engines.Count > 0); var s = vm.Settings.Sync; string? page = null; s.OpenPage = u => page = u;
        vm.ToggleSettingsCommand.Execute(null); s.ConnectCommand.Execute(null); Assert.StartsWith("https://oauth.yandex.ru/authorize?", page); Assert.True(s.IsWaiting); Shot(w, "yandex"); s.CancelCommand.Execute(null); Assert.True(s.CanConnect);
    }

    /// <summary>Занятие дня на копии настоящей базы: JC_COPY — папка с companion.db.</summary>
    [AvaloniaFact]
    public async Task Daily_lesson_starts()
    {
        if (Environment.GetEnvironmentVariable("JC_COPY") is { } copy) File.Copy(Path.Combine(copy, "companion.db"), Path.Combine(dir, "companion.db"));
        var (w, vm) = Open(); await Until(() => vm.CanStart && vm.Engines.Count > 0); vm.StartDailyCommand.Execute(null); await Until(() => vm.Title == "Занятие дня" && !vm.IsBusy); Assert.Single(vm.Turns); Shot(w, "daily");
        vm.ToggleProgressCommand.Execute(null); await Until(() => vm.Progress is not null); Shot(w, "daily-progress");
        vm.StartDiagnosticCommand.Execute(null); await Until(() => vm.Title == "Проверка уровня" && !vm.IsBusy); Assert.False(vm.Turns[0].HasHint); Assert.True(vm.Turns[0].CanGiveUp); Shot(w, "diagnostic");
    }

    /// <summary>С выключенным переводом японские фразы преподавателя видны без русского, в занятии дня и в проверке.</summary>
    [AvaloniaFact]
    public async Task Translation_switch_hides_teacher_translations()
    {
        var (w, vm) = Open(); w.Width = 1060; w.Height = 4000; await Until(() => vm.CanStart && vm.Engines.Count > 0); vm.ShowRu = false;
        var seen = new List<string>();
        async Task Walk(int steps)
        {
            for (int i = 0; i < steps && vm.CanTalk; i++)
            {
                var last = vm.Turns[^1]; int n = vm.Turns.Count;
                if (last.CanContinue) vm.ContinueCommand.Execute(last); else if (last.CanGiveUp) vm.GiveUpCommand.Execute(last); else break;
                await Until(() => vm.Turns.Count > n && !vm.IsBusy);
            }
            Dispatcher.UIThread.RunJobs();
            var shown = w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).Select(t => t.Text!).ToList();
            foreach (var t in vm.Turns.Where(t => t.IsPartner && t.HasJapanese && !string.IsNullOrEmpty(t.Ru))) { seen.Add(t.Ru!); Assert.DoesNotContain(shown, x => x.Contains(t.Ru!)); }
            foreach (var t in vm.Turns.Where(t => t.SampleRu is { Length: > 0 })) Assert.DoesNotContain(shown, x => x.Contains(t.SampleRu!));
        }
        vm.StartSceneCommand.Execute(LessonPractice.Scene(1)); await Until(() => vm.Turns.Count == 1 && !vm.StartSceneCommand.IsRunning); await Walk(8);
        Assert.Contains(seen, r => r.Length > 0); Assert.DoesNotContain("Танака — служащий компании.", vm.Turns[0].TaskText);
        vm.StartDailyCommand.Execute(null); await Until(() => vm.Title == "Занятие дня" && !vm.IsBusy); await Walk(12);
        vm.StartDiagnosticCommand.Execute(null); await Until(() => vm.Title == "Проверка уровня" && !vm.IsBusy); await Walk(6);
        vm.ShowRu = true; Dispatcher.UIThread.RunJobs();
        Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && seen.Contains(t.Text ?? ""));
    }

    [AvaloniaFact]
    public async Task Lesson_explains_then_gives_tasks()
    {
        var (w, vm) = Open(); w.Width = 1060; w.Height = 780; vm.StartSceneCommand.Execute(LessonPractice.Scene(6)); await Until(() => vm.Turns.Count == 1 && !vm.StartSceneCommand.IsRunning);
        Assert.False(vm.CanRecord); Assert.True(vm.Turns[0].CanContinue); Assert.Empty(sound.Spoken); Shot(w, "lesson-start");
        vm.ContinueCommand.Execute(vm.Turns[0]); await Until(() => vm.Turns.Count == 2 && !vm.IsBusy); Assert.False(vm.Turns[0].CanContinue); Shot(w, "lesson-topic");
        vm.ContinueCommand.Execute(vm.Turns[1]); await Until(() => vm.Turns.Count == 3 && !vm.IsBusy); Assert.True(vm.CanRecord); Assert.Equal("Ем хлеб.", vm.Turns[2].Cue); Shot(w, "lesson-task");
        vm.Input = "パンをたべます"; vm.SendCommand.Execute(null); await Until(() => vm.Turns.Count == 5 && !vm.IsBusy); Assert.True(vm.Turns[3].IsGood);
        vm.GiveUpCommand.Execute(vm.Turns[4]); await Until(() => vm.Turns.Count == 7 && !vm.IsBusy); Assert.Equal("おんがくを ききます。", vm.Turns[5].Recommended); Assert.True(vm.Turns[5].CanRedo); Shot(w, "lesson-answers");
        vm.ToggleProgressCommand.Execute(null); await Until(() => vm.Progress is not null); Assert.Contains(vm.Progress!.Points, p => p.Status == "повторить"); Shot(w, "lesson-progress");
    }

    [AvaloniaFact]
    public async Task Textbook_is_searched_and_corrected()
    {
        // Для снимка экрана можно взять базу с настоящим учебником.
        var real = Environment.GetEnvironmentVariable("JC_BOOK_DATA") is { } data && Environment.GetEnvironmentVariable("JC_SHOTS") is not null ? data : null;
        if (real is not null) File.Copy(Path.Combine(real, "companion.db"), Path.Combine(dir, "companion.db"));
        else
        {
            var db = new AppDbFactory(Path.Combine(dir, "companion.db")); db.Initialize();
            Fragment F(string t) => new() { Lesson = 6, Section = TextbookParser.Patterns, PdfPage = 1, Original = t, Text = t, Key = t, Status = FragmentStatus.Review };
            await new TextbookStore(db, new KanaReader()).ReplaceAsync(new() { Title = "a", Path = Path.Combine(dir, "нет.pdf"), Hash = "1", Pages = 1 }, new([F("ねこです"), F("いぬです")], []));
        }
        var (w, vm) = Open(); w.Width = 1280; w.Height = 800; var t = vm.Textbook; vm.ToggleTextbookCommand.Execute(null); await Until(() => t.Items.Count > 1 && t.Selected is not null);
        if (real is not null) { await Until(() => t.PageImage is not null); Shot(w, "textbook"); return; }
        await Until(() => t.Message?.Contains("импортируйте его снова") == true);
        t.EditText = "とりです"; t.SaveTextCommand.Execute(null); await Until(() => t.Selected == t.Items[1]); Assert.Equal(FragmentStatus.Checked, t.Items[0].Fragment.Status);
        t.Query = "とり"; await Until(() => t.Items.Count == 1); t.Query = "ひこうき"; await Until(() => t.Items.Count == 0); Assert.Equal("В учебнике не найдено.", t.Message);
    }

    [AvaloniaFact]
    public async Task Voices_appear_before_slow_engines_and_after_restart()
    {
        var gate = new TaskCompletionSource(); sound.Before = r => { r("Озвучка", EngineState.Ready); return gate.Task; };
        var (w, vm) = Open(); await Until(() => vm.Settings.Voice is not null); Assert.Equal(PartnerVoices.Rotate, vm.Settings.Voice!.Id); gate.SetResult();
        vm.StartEnginesCommand.Execute(null); await Until(() => !vm.StartEnginesCommand.IsRunning); vm.ToggleSettingsCommand.Execute(null); Dispatcher.UIThread.RunJobs();
        var box = w.GetVisualDescendants().OfType<ComboBox>().First(c => c.ItemsSource == vm.Settings.Voices); Assert.Same(vm.Settings.Voice, box.SelectedItem); Assert.Equal(PartnerVoices.Rotate, ((Voice)box.SelectedItem!).Id);
    }

    [AvaloniaFact]
    public async Task Voice_preview_speaks()
    {
        var (w, vm) = Open(); await Until(() => vm.Settings.Voice is not null); vm.ToggleSettingsCommand.Execute(null); Dispatcher.UIThread.RunJobs(); Shot(w, "preview");
        var b = w.GetVisualDescendants().OfType<Button>().First(x => x.Content as string == "Прослушать"); Assert.True(b.IsEffectivelyEnabled); b.Command!.Execute(null); await Until(() => sound.Spoken.Count == 1);
    }

    [AvaloniaFact]
    public async Task Offline_phrase_survives_restart_and_is_answered()
    {
        teacher.Offline = true; var (w, vm) = Open(); await Cafe(vm); Type(w, "hutari"); vm.SendCommand.Execute(null); await Until(() => vm.Message == "Нет связи.");
        Assert.True(vm.Turns[1].CanRetry); Assert.False(vm.CanRecord); Shot(w, "offline"); w.Close();
        teacher.Offline = false; var (w2, vm2) = Open(); await Until(() => vm2.Turns.Count == 2 && vm2.Turns[1].CanRetry);
        vm2.RetryCommand.Execute(vm2.Turns[1]); await Until(() => vm2.Turns.Count == 3); Assert.True(vm2.Turns[1].HasCorrection); Assert.True(vm2.CanRecord);
        vm2.ToggleHintCommand.Execute(vm2.Turns[2]); vm2.ShowRomaji = true; Shot(w2, "dialogue"); w2.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark; Shot(w2, "dark"); vm2.ToggleSettingsCommand.Execute(null); Shot(w2, "settings");
    }

    [AvaloniaFact]
    public async Task Pending_phrase_can_be_edited()
    {
        teacher.Offline = true; var (_, vm) = Open(); await Cafe(vm); vm.Input = "ふたり"; vm.SendCommand.Execute(null); await Until(() => vm.Turns.Count == 2 && !vm.IsBusy);
        vm.EditPendingCommand.Execute(vm.Turns[1]); await Until(() => vm.Turns.Count == 1); Assert.Equal("ふたり", vm.Input); Assert.True(vm.CanSend);
    }
}
