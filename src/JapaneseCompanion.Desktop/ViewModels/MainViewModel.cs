using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JapaneseCompanion.Core.Ai;
using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Core.Japanese;
using JapaneseCompanion.Core.Learning;
using JapaneseCompanion.Core.Speech;
using Microsoft.Extensions.Logging;

namespace JapaneseCompanion.Desktop.ViewModels;

public partial class MainViewModel(DialogueService dialogue, IDialogueStore store, VoiceInput voice, IAudioRecorder recorder, ITextToSpeech tts, IAudioPlayer player,
    AppSettings settings, SettingsViewModel settingsView, IEngines engines, WordLookup words, LearningMemory memory, TextbookViewModel textbook, CourseRunner course, ICustomSceneStore customScenes, ILogger<MainViewModel> log, SetupViewModel? setup = null) : ObservableObject
{
    static readonly TimeSpan MaxRecording = TimeSpan.FromSeconds(30);
    public const int MaxInput = 200;
    readonly Dictionary<(string Text, int Voice, double Speed), AudioClip> sounds = [];
    Session? current, shown;
    string? rawAsr;
    CancellationTokenSource? playing, answering, recording, translating;

    public SettingsViewModel Settings => settingsView;
    public TextbookViewModel Textbook => textbook;
    /// <summary>Экран «Подготовка». В тестах его нет: движки там поддельные.</summary>
    public SetupViewModel? Setup => setup;
    /// <summary>Готовые сцены, затем свои.</summary>
    public ObservableCollection<Scene> SceneList { get; } = [.. Scenes.All];
    public ObservableCollection<TurnViewModel> Turns { get; } = [];
    public ObservableCollection<HistoryItem> History { get; } = [];
    public ObservableCollection<EngineViewModel> Engines { get; } = [];
    /// <summary>Одна строка вместо списка движков: подробности видны, только если что-то не готово.</summary>
    public bool EnginesReady => Engines.Count > 0 && Engines.All(e => e.State == EngineState.Ready);
    public bool EnginesFailed => Engines.Any(e => e.IsFailed);
    public bool EnginesStarting => !EnginesReady && !EnginesFailed;
    public string EnginesText => EnginesReady ? "Движки готовы" : EnginesFailed ? "Не всё запустилось" : "Движки запускаются…";
    public string EnginesDetails => string.Join("\n", Engines.Select(e => e.Text));

    /// <summary>В меню видны первые сцены, остальные — по «Ещё».</summary>
    public const int ShownScenes = 4;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(VisibleScenes), nameof(MoreScenesText))] public partial bool ShowAllScenes { get; set; }
    public IEnumerable<Scene> VisibleScenes => ShowAllScenes ? SceneList : SceneList.Take(ShownScenes);
    public bool HasMoreScenes => SceneList.Count > ShownScenes;
    public string MoreScenesText => ShowAllScenes ? "Свернуть" : $"Ещё {SceneList.Count - ShownScenes} {Plural(SceneList.Count - ShownScenes)}";
    static string Plural(int n) => (n % 10, n % 100) switch { (1, not 11) => "сцена", (>= 2 and <= 4, < 10 or > 20) => "сцены", _ => "сцен" };
    [RelayCommand] void ToggleScenes() => ShowAllScenes = !ShowAllScenes;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSend))] public partial string Input { get; set; } = "";
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial string Title { get; set; } = "Выберите сцену слева";
    [ObservableProperty] public partial string? Goal { get; set; }
    [ObservableProperty] public partial string? Heard { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSend), nameof(CanRecord), nameof(CanStart))] public partial bool IsBusy { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSend), nameof(MicText), nameof(RuMicText), nameof(CanStart), nameof(IsRecordingJapanese), nameof(IsRecordingRussian))] public partial bool IsRecording { get; set; }
    SpeechLanguage recordLanguage;
    public bool IsRecordingJapanese => IsRecording && recordLanguage == SpeechLanguage.Japanese;
    public bool IsRecordingRussian => IsRecording && recordLanguage == SpeechLanguage.Russian;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSend), nameof(CanRecord), nameof(CanStart))] public partial bool IsRecognizing { get; set; }
    [ObservableProperty] public partial bool ShowSettings { get; set; }
    [ObservableProperty] public partial bool ShowTextbook { get; set; }
    [ObservableProperty] public partial bool ShowSceneForm { get; set; }
    /// <summary>Своя сцена, которую правят. null — новая.</summary>
    string? editing;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSaveScene))] public partial string SceneTitle { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSaveScene))] public partial string ScenePartner { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSaveScene))] public partial string SceneGoal { get; set; } = "";
    public bool CanSaveScene => SceneTitle.Trim().Length > 0 && ScenePartner.Trim().Length > 0 && SceneGoal.Trim().Length > 0;
    public string SceneFormTitle => editing is null ? "Своя сцена" : "Изменить сцену";
    public string SaveSceneText => editing is null ? "Сохранить и начать" : "Сохранить";
    [ObservableProperty] public partial ProgressViewModel? Progress { get; set; }
    /// <summary>Открыто старое занятие: только чтение.</summary>
    [ObservableProperty] public partial bool IsHistory { get; set; }
    [ObservableProperty] public partial bool UsesCloud { get; set; }

    bool HasPending => current?.Turns.Any(t => t.Status == TurnStatus.Pending) == true;
    string? Step => current is { Status: SessionStatus.Active } && !IsHistory ? CourseRunner.Step(current) : null;
    bool IsIntro => CourseRunner.IsIntro(Step);
    bool IsLast(Turn t) => CanTalk && !IsBusy && current!.Turns[^1] == t;
    public bool CanContinue(Turn t) => IsLast(t) && IsIntro;
    public bool CanGiveUp(Turn t) => IsLast(t) && Step is { } s && !CourseRunner.IsIntro(s);
    public bool CanTalk => !IsHistory && current?.Status == SessionStatus.Active;
    public bool CanRecord => (textbook.PicturePracticeActive ? !textbook.PicturePracticeFinished : CanTalk && (!IsIntro || CourseRunner.IsRepeat(Step)) && !HasPending) && !IsBusy && !IsRecognizing;
    public bool CanSend => CanRecord && !IsRecording && !string.IsNullOrWhiteSpace(Input);
    public bool CanStart => !IsBusy && !IsRecording && !IsRecognizing;
    /// <summary>Запись идёт, пока зажата кнопка «Говорить» или колёсико мыши. На Mac без колёсика есть ⌘D.</summary>
    public static string Hotkey => OperatingSystem.IsMacOS() ? "⌘D" : "колёсико";
    public string MicText => IsRecordingJapanese ? "Отпустите — готово" : $"日本語 · {Hotkey}";
    public static string MicHint => OperatingSystem.IsMacOS()
        ? "Короткое нажатие или ⌘D — включить/выключить запись"
        : "Короткое нажатие кнопки — включить/выключить запись";
    public string RuMicText => IsRecordingRussian ? "Отпустите — готово" : "По-русски";
    public bool ShowRu { get => settings.ShowRu; set { settings.ShowRu = value; OnPropertyChanged(); foreach (var t in Turns) t.Refresh(); } }
    public bool ShowRomaji { get => settings.ShowRomaji; set { settings.ShowRomaji = value; OnPropertyChanged(); foreach (var t in Turns) t.Refresh(); } }
    public bool ShowKeyboard { get => settings.ShowKeyboard; set { settings.ShowKeyboard = value; OnPropertyChanged(); } }
    public int KanaModeIndex { get => (int)settings.KanaMode; set { if (value < 0) return; settings.KanaMode = (KanaMode)value; OnPropertyChanged(); } }
    public KanaMode KanaMode => settings.KanaMode;

    public async Task InitializeAsync()
    {
        await LoadScenesAsync(); await LoadHistoryAsync();
        if (await store.FindActiveAsync() is { } s)
        {
            Show(s, true);
            Message = HasPending ? "Занятие восстановлено. На последнюю фразу ещё нет ответа: нажмите «Повторить»." : "Занятие восстановлено, можно продолжать.";
        }
        if (settingsView.Backup.Notice is { } notice) Message = notice + (Message is null ? "" : "\n" + Message);
        settingsView.Sync.Received += async () => { await LoadScenesAsync(); await LoadHistoryAsync(); if (Progress is not null) Progress = await ProgressAsync(); };
        _ = CopyProgressAsync();
        if (setup is not null) await setup.WaitAsync();
        await StartEnginesAsync();
    }

    async Task CopyProgressAsync()
    {
        void Add(string? error) { if (error is not null) Message = Message is null ? error : Message + "\n" + error; }
        Add(await settingsView.Backup.AutoAsync()); Add(await settingsView.Sync.AutoAsync());
    }

    [RelayCommand]
    async Task StartEnginesAsync()
    {
        Engines.Clear();
        var ui = SynchronizationContext.Current;
        void Report(string name, EngineState state)
        {
            void Apply()
            {
                var e = Engines.FirstOrDefault(x => x.Name == name); if (e is null) Engines.Add(e = new(name)); e.State = state;
                foreach (var n in new[] { nameof(EnginesReady), nameof(EnginesFailed), nameof(EnginesStarting), nameof(EnginesText), nameof(EnginesDetails) }) OnPropertyChanged(n);
                // Голоса нужны раньше, чем запустится модель: она грузится дольше.
                if (name == "Озвучка" && state == EngineState.Ready) voices = LoadVoicesAsync();
            }
            if (ui is null || SynchronizationContext.Current == ui) Apply(); else ui.Post(_ => Apply(), null);
        }
        await engines.StartAsync(Report, default);
        await (voices ?? LoadVoicesAsync());
    }

    Task? voices;
    async Task LoadVoicesAsync()
    {
        try { await settingsView.LoadVoicesAsync(); OnPropertyChanged(nameof(Credit)); } catch (SpeechException e) { log.LogWarning(e, "Список голосов"); Message = e.Message; }
    }

    async Task LoadHistoryAsync() { var list = await store.RecentAsync(30); History.Clear(); foreach (var s in list) History.Add(new(s)); }

    void Show(Session s, bool live)
    {
        var scene = Scenes.Find(s.SceneId);
        if (live) current = s;
        shown = s; OnPropertyChanged(nameof(Credit));
        IsHistory = !live; Title = scene.Title; Goal = live ? scene.Goal : $"Занятие {s.StartedAt.ToLocalTime():dd.MM.yyyy HH:mm}"; UsesCloud = dialogue.Provider(s.ProviderId).IsCloud;
        Turns.Clear(); foreach (var t in s.Turns) Turns.Add(new(t, this, live));
        Changed();
    }

    /// <summary>Где ученик в занятии по курсу: «Тема 1 из 4 · を: что делаете». В остальных занятиях — цель сцены.</summary>
    public string? Subtitle
    {
        get
        {
            if (current is not { Plan: not null } s || IsHistory) return Goal;
            var all = CourseRunner.Steps(s); int at = Math.Min(int.Parse(s.LineId), all.Length - 1);
            var topics = all.Select((x, i) => (x, i)).Where(p => CourseRunner.IsRepeat(p.x)).ToList();
            if (topics.Count == 0) return $"Шаг {at + 1} из {all.Length}";
            int k = topics.Count(p => p.i <= at); if (k == 0) return $"{topics.Count} {(topics.Count is >= 2 and <= 4 ? "темы" : topics.Count == 1 ? "тема" : "тем")} · {Goal}";
            return $"Тема {k} из {topics.Count} · {Course.Point(topics[k - 1].x[2..]).Title}";
        }
    }
    partial void OnGoalChanged(string? value) => OnPropertyChanged(nameof(Subtitle));

    void Changed()
    {
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(CanTalk)); OnPropertyChanged(nameof(CanRecord)); OnPropertyChanged(nameof(CanSend));
        foreach (var t in Turns.TakeLast(4)) t.Refresh();
    }

    [RelayCommand]
    async Task StartSceneAsync(Scene scene)
    {
        if (!CanStart) return;
        StopAudio(); Message = null; CloseScreens(); ClearInput(); IsBusy = true;
        Session started;
        try { started = await dialogue.StartAsync(scene.Id, settingsView.ProviderId, PickVoice()); }
        catch (AiException e) { log.LogWarning(e, "Начало занятия: {Kind}", e.Kind); Message = e.Message; return; }
        finally { IsBusy = false; }
        Show(started, true);
        await LoadHistoryAsync();
        if (settings.AutoPlay) _ = SpeakAsync(current!.Turns[^1].Ja, 1);
    }

    [RelayCommand]
    void OpenHistory(HistoryItem item)
    {
        if (!CanStart) return;
        StopAudio(); Message = null; CloseScreens();
        if (item.Session.Id == current?.Id) Show(current, true); else Show(item.Session, false);
    }

    [RelayCommand]
    void BackToCurrent()
    {
        if (current is not null) { Show(current, true); return; }
        Turns.Clear(); IsHistory = false; Title = "Выберите сцену слева"; Goal = null; shown = null; OnPropertyChanged(nameof(Credit)); Changed();
    }

    [RelayCommand] void ToggleSettings() { bool open = !ShowSettings; CloseScreens(); ShowSettings = open; if (ShowSettings) { settingsView.RefreshMicrophones(); settingsView.Backup.Refresh(); } }
    [RelayCommand] async Task ToggleProgressAsync() { bool open = Progress is null; CloseScreens(); if (open) Progress = await ProgressAsync(); }
    [RelayCommand] async Task ToggleTextbookAsync() { bool open = !ShowTextbook; CloseScreens(); ShowTextbook = open; if (open) await textbook.LoadAsync(); }
    [RelayCommand] async Task OpenSourceAsync(TurnViewModel t) { if (t.Turn.SourcePage is not { } page) return; CloseScreens(); ShowTextbook = true; await textbook.OpenPageAsync(page); }
    [RelayCommand] Task StartLessonAsync() => textbook.Lesson is { } n ? n == Lesson6PicturePractice.Lesson ? StartPicturePracticeAsync() : StartSceneAsync(LessonPractice.Scene(n)) : Task.CompletedTask;
    [RelayCommand] Task StartLessonConversationAsync() => textbook.Lesson is { } n ? StartSceneAsync(LessonPractice.Scene(n)) : Task.CompletedTask;
    async Task StartPicturePracticeAsync() { if (!CanStart) return; ClearInput(); await textbook.StartPicturePracticeAsync(); Changed(); }
    [RelayCommand] async Task RestartPicturePracticeAsync() { if (!CanStart) return; ClearInput(); await textbook.RestartPicturePracticeAsync(); Changed(); }
    [RelayCommand] void StopPicturePractice() { textbook.StopPicturePractice(); ClearInput(); Changed(); }
    [RelayCommand] Task TestLessonAsync() => textbook.HasCourse ? StartSceneAsync(CoursePlan.Scene(CoursePlan.Test + textbook.LessonIndex)!) : Task.CompletedTask;
    [RelayCommand] Task StartDailyAsync() => StartSceneAsync(CoursePlan.Scene(CoursePlan.Daily)!);
    [RelayCommand] Task StartDiagnosticAsync() => StartSceneAsync(CoursePlan.Scene(CoursePlan.Diagnostic)!);
    [RelayCommand] Task StartFreeChatAsync() => StartSceneAsync(Scenes.Free);
    async Task<ProgressViewModel> ProgressAsync() => new(await memory.LoadAsync(), await course.StatesAsync());

    /// <summary>Объяснение прочитано, показать следующий шаг.</summary>
    [RelayCommand]
    async Task ContinueAsync(TurnViewModel t)
    {
        if (!CanStart || !CanContinue(t.Turn)) return;
        StopAudio(); Message = null; IsBusy = true; Turn next;
        try { next = await dialogue.ContinueAsync(current!); } finally { IsBusy = false; }
        Turns.Add(new(next, this, true)); Changed();
        if (settings.AutoPlay) _ = SpeakAsync(next.Ja, 1);
    }

    [RelayCommand] Task GiveUpAsync(TurnViewModel t) { if (!CanGiveUp(t.Turn) || !CanRecord || IsRecording) return Task.CompletedTask; rawAsr = null; Input = CourseRunner.GiveUp; return SendAsync(); }
    void CloseScreens() { textbook.StopPicturePractice(); ShowSettings = ShowTextbook = ShowSceneForm = false; Progress = null; }

    async Task LoadScenesAsync()
    {
        var mine = await customScenes.ListAsync(); CustomScenes.Set(mine);
        SceneList.Clear(); foreach (var s in Scenes.All.Concat(mine.Select(m => m.ToScene()))) SceneList.Add(s);
        foreach (var n in new[] { nameof(VisibleScenes), nameof(HasMoreScenes), nameof(MoreScenesText) }) OnPropertyChanged(n);
    }

    [RelayCommand] void NewScene() { CloseScreens(); editing = null; SceneTitle = ScenePartner = SceneGoal = ""; OnPropertyChanged(nameof(SceneFormTitle)); OnPropertyChanged(nameof(SaveSceneText)); ShowSceneForm = true; }
    [RelayCommand] void EditScene(Scene s) { if (!s.IsFree) return; CloseScreens(); editing = s.Id; (SceneTitle, ScenePartner, SceneGoal) = (s.Title, s.Partner, s.Goal); OnPropertyChanged(nameof(SceneFormTitle)); OnPropertyChanged(nameof(SaveSceneText)); ShowSceneForm = true; }
    [RelayCommand] void CancelScene() => ShowSceneForm = false;

    [RelayCommand]
    async Task SaveSceneAsync()
    {
        if (!CanSaveScene) return;
        static string Cut(string s, int max) { s = s.Trim().ReplaceLineEndings(" "); return s.Length > max ? s[..max] : s; }
        var scene = new CustomScene { Id = editing ?? CustomScene.NewId(), Title = Cut(SceneTitle, CustomScene.MaxTitle), Partner = Cut(ScenePartner, CustomScene.MaxPartner), Goal = Cut(SceneGoal, CustomScene.MaxGoal) };
        await customScenes.SaveAsync(scene); await LoadScenesAsync(); ShowSceneForm = false;
        if (editing is null) await StartSceneAsync(scene.ToScene());
    }

    [RelayCommand]
    async Task DeleteSceneAsync(Scene s)
    {
        if (!s.IsFree) return;
        await customScenes.DeleteAsync(s.Id); await LoadScenesAsync(); Message = $"Сцена «{s.Title}» удалена. Занятия по ней остались в истории.";
    }
    [RelayCommand] async Task DeleteWordAsync(WordItem w) { await memory.DeleteWordAsync(w.State.Word); Progress = await ProgressAsync(); }
    [RelayCommand] async Task DisputeAsync(TurnViewModel t) { await memory.SetDisputedAsync(t.Turn, !t.Turn.Disputed); t.Refresh(); }
    [RelayCommand] void ToggleHint(TurnViewModel t) => t.ShowHint = !t.ShowHint;
    void ClearInput() { Input = ""; rawAsr = null; Heard = null; }

    /// <summary>Нажатие: запись идёт, пока кнопку держат. Короткий щелчок оставляет запись включённой до следующего щелчка.</summary>
    public void PressMic(SpeechLanguage language) { micStarted = !IsRecording; if (micStarted) micPressed = DateTime.UtcNow; ToggleRecordingCommand.Execute(language); }
    public void ReleaseMic() { if (micStarted && IsRecording && DateTime.UtcNow - micPressed >= HoldThreshold) ToggleRecordingCommand.Execute(null); micStarted = false; }
    public static readonly TimeSpan HoldThreshold = TimeSpan.FromMilliseconds(350);
    bool micStarted; DateTime micPressed;

    [RelayCommand(AllowConcurrentExecutions = true)]
    async Task ToggleRecordingAsync(SpeechLanguage? language)
    {
        if (IsRecording) { recording?.Cancel(); return; }
        if (!CanRecord) return;
        recordLanguage = language ?? SpeechLanguage.Japanese;
        StopAudio(); Message = null;
        try
        {
            recorder.Start(settingsView.Microphone);
            using (recording = new())
            {
                IsRecording = true;
                try { await Task.Delay(MaxRecording, recording.Token); } catch (OperationCanceledException) { }
            }
            recording = null; IsRecognizing = true; IsRecording = false;
            var heard = await voice.RecognizeAsync(await recorder.StopAsync(), recordLanguage, default);
            // Дописываем к тому, что уже сказано или напечатано.
            var before = Input.TrimEnd(); if (before.Length == 0) rawAsr = null;
            if (KanaMode != KanaMode.Off && before.EndsWith('n') && recordLanguage == SpeechLanguage.Japanese) before = before[..^1] + "ん";
            // Русское слово отделяем пробелом, как раньше при распознавании вперемешку.
            if (before.Length > 0 && (recordLanguage == SpeechLanguage.Russian || DialogueService.HasRussian(before))) before += " ";
            before += heard.Kana; if (before.Length > MaxInput) { before = before[..MaxInput]; Message = $"Фраза длиннее {MaxInput} знаков, конец отброшен."; }
            Input = before; rawAsr += heard.Raw; Heard = null; Heard = $"Услышано: {heard.Raw} Проверьте текст и отправьте или зажмите «Говорить» и договорите.";
        }
        catch (SpeechException e) { log.LogWarning(e, "Голосовой ввод"); Message = e.Message; }
        finally { IsRecording = false; IsRecognizing = false; }
    }

    [RelayCommand]
    async Task SendAsync()
    {
        if (!CanSend) return;
        var text = RomajiConverter.Convert(Input.Trim(), KanaMode, true);
        if (textbook.PicturePracticeActive)
        {
            textbook.SubmitPictureAnswer(text); ClearInput(); Changed(); return;
        }
        if (current is null) return;
        IsBusy = true;
        Turn turn;
        try { turn = await dialogue.AddLearnerTurnAsync(current, text, rawAsr, Turns.LastOrDefault(t => t.IsPartner)?.HintSeen == true); } finally { IsBusy = false; }
        Turns.Add(new(turn, this, true)); ClearInput();
        await AnswerAsync(turn);
    }

    [RelayCommand] Task RetryAsync(TurnViewModel t) => IsBusy ? Task.CompletedTask : AnswerAsync(t.Turn);

    [RelayCommand]
    async Task EditPendingAsync(TurnViewModel t)
    {
        if (IsBusy || current is null) return;
        await dialogue.WithdrawAsync(current, t.Turn);
        Turns.Remove(t); Input = t.Kana; rawAsr = t.Turn.RawAsr; Message = null; Changed();
    }

    public bool CanRedo(Turn t) => !IsBusy && current is not null && DialogueService.CanRedo(current, t);

    [RelayCommand]
    async Task RedoAsync(TurnViewModel t)
    {
        if (!CanStart || !CanRedo(t.Turn)) return;
        StopAudio(); IsBusy = true;
        try { await dialogue.RedoAsync(current!, t.Turn); } finally { IsBusy = false; }
        Turns.Remove(Turns[^1]); Message = "Ответьте на тот же вопрос ещё раз."; Changed();
    }

    [RelayCommand] void CancelAnswer() => answering?.Cancel();

    async Task AnswerAsync(Turn turn)
    {
        StopAudio(); Message = null; IsBusy = true; Changed();
        var watch = Stopwatch.StartNew(); Turn? reply = null;
        using (answering = new())
            try { reply = await dialogue.AnswerAsync(current!, turn, answering.Token); }
            catch (AiException e) { log.LogWarning(e, "AI: {Kind}", e.Kind); Message = e.Message; }
            catch (OperationCanceledException) { Message = "Остановлено. Фраза сохранена."; }
            finally { answering = null; IsBusy = false; Changed(); }
        if (reply is null) return;
        Turns.Add(new(reply, this, true));
        if (current!.Status == SessionStatus.Finished) { Message = Summary(current); if (current.Plan is not null) Message = await CourseSummaryAsync(current); _ = CopyProgressAsync(); }
        // Звук не задерживает следующую фразу: запись и отправка доступны сразу.
        if (settings.AutoPlay) _ = SpeakAsync(reply.Ja, 1, watch);
        await LoadHistoryAsync();
    }

    [ObservableProperty] public partial string? WordText { get; set; }
    [ObservableProperty] public partial string? WordRu { get; set; }
    [ObservableProperty] public partial bool WordFromAi { get; set; }

    public Task TranslateWordAsync(string sentence, FoundWord word) => TranslateAsync(word.Text, ct => words.TranslateAsync(sentence, word, ct));
    /// <summary>Выделенный кусок, правая кнопка.</summary>
    public Task TranslatePartAsync(string sentence, string part) => TranslateAsync(part.Trim(), ct => words.TranslatePartAsync(sentence, part, ct));

    async Task TranslateAsync(string text, Func<CancellationToken, Task<WordMeaning>> translate)
    {
        translating?.Cancel(); using var cts = translating = new();
        WordText = text; WordRu = "Перевожу…"; WordFromAi = false;
        try
        {
            var m = await translate(cts.Token);
            if (translating == cts) (WordText, WordRu, WordFromAi) = (m.Word, m.Ru, m.FromAi);
            await memory.RememberAsync(m);
        }
        catch (OperationCanceledException) { }
        catch (AiException e) { log.LogWarning(e, "Перевод слова"); if (translating == cts) WordRu = "В словарике этого нет, а локальная модель не ответила."; }
        finally { if (translating == cts) translating = null; }
    }

    async Task<string> CourseSummaryAsync(Session s)
    {
        var steps = s.Turns.Where(t => t.Role == TurnRole.Learner && t.Step?[0] == 'x').Select(t => CoursePlan.PointId(t.Step!)).ToHashSet(); var states = (await course.StatesAsync()).Where(p => steps.Contains(p.Point.Id)).ToList();
        string List(string title, PointStatus status) => states.Where(p => p.Status == status).Select(p => $"{p.Point.Title} (урок {p.Point.Lesson})").ToList() is { Count: > 0 } l ? $"\n{title}: {string.Join("; ", l)}." : "";
        var said = s.Turns.Where(t => t.Role == TurnRole.Learner && !t.Retried && t.Verdict != DialogueService.HelpVerdict).ToList();
        return $"Занятие закончено. Ответов: {said.Count}, без исправлений: {said.Count(t => t.Verdict is "correct" or "natural_variant")}." + List("Знаете", PointStatus.Known) + List("Частично", PointStatus.Partial) + List("Повторить", PointStatus.Repeat)
            + "\nОшибки и давние темы вернутся в «Занятии дня».";
    }

    string Summary(Session s)
    {
        var said = s.Turns.Where(t => t.Role == TurnRole.Learner && !t.Retried && t.Verdict != DialogueService.HelpVerdict).ToList();
        var (good, repeat) = memory.Summary(s); static string List(IReadOnlyList<Skill> k) => string.Join("; ", k.Select(x => x.Title));
        return $"Сцена закончена. Ваших фраз: {said.Count}, без исправлений: {said.Count(t => t.Verdict is "correct" or "natural_variant")}."
            + (good.Count > 0 ? $"\nПолучилось: {List(good)}." : "") + (repeat.Count > 0 ? $"\nПовторить: {List(repeat)}." : "") + "\nВыберите следующую сцену слева.";
    }

    /// <summary>«Слушать» у звучащей реплики становится «Стоп».</summary>
    [RelayCommand(AllowConcurrentExecutions = true)] Task PlayAsync(TurnViewModel t) { if (PlayingText == t.Turn.Ja) { StopAudio(); return Task.CompletedTask; } return SpeakAsync(t.Turn.Ja, 1); }
    [ObservableProperty] public partial string? PlayingText { get; set; }
    partial void OnPlayingTextChanged(string? value) { foreach (var t in Turns) t.PlayingChanged(); }
    [RelayCommand(AllowConcurrentExecutions = true)] Task PlaySlowAsync(TurnViewModel t) => SpeakAsync(t.Turn.Ja, 0.75);
    [RelayCommand(AllowConcurrentExecutions = true)] Task PlayHintAsync(TurnViewModel t) => SpeakAsync(t.Turn.HintKana!, 1);
    [RelayCommand(AllowConcurrentExecutions = true)] Task PlayRecommendedAsync(TurnViewModel t) => SpeakAsync(t.Turn.Recommended!, 1);
    [RelayCommand(AllowConcurrentExecutions = true)]
    Task PreviewVoiceAsync()
    {
        var v = settingsView.Voice?.Id == PartnerVoices.Rotate ? PartnerVoices.Next(settingsView.Real, null, Random.Shared) : settingsView.Voice;
        settingsView.VoiceMessage = settingsView.Voice?.Id == PartnerVoices.Rotate && v is not null ? $"Например, {v.Title}." : null;
        return SpeakAsync("はじめまして。どうぞよろしくお願いします。", 1, onError: m => settingsView.VoiceMessage = m, voice: v?.Id);
    }

    /// <summary>Чтобы не было однообразно, у каждого занятия свой голос: мужской и женский по очереди.</summary>
    Voice? PickVoice() => settings.Voice != PartnerVoices.Rotate ? settingsView.Real.FirstOrDefault(v => v.Id == settings.Voice)
        : PartnerVoices.Next(settingsView.Real, current?.Voice ?? History.FirstOrDefault()?.Session.Voice, Random.Shared);
    /// <summary>Открытое занятие звучит своим голосом, даже если в настройках выбран другой.</summary>
    int VoiceId => shown?.Voice ?? (settings.Voice != PartnerVoices.Rotate ? settings.Voice : settingsView.Real.FirstOrDefault()?.Id ?? 2);
    /// <summary>Условие VOICEVOX: указывать, чей голос звучит.</summary>
    public string? Credit => settingsView.Real.FirstOrDefault(v => v.Id == VoiceId) is { } v ? $"Голос: {v.Credit}" : null;
    [RelayCommand] void StopAudio() => playing?.Cancel();

    async Task SpeakAsync(string text, double factor, Stopwatch? sinceSend = null, Action<string>? onError = null, int? voice = null)
    {
        if (IsRecording) return;
        StopAudio(); if (text.Length == 0) return;
        using var cts = playing = new CancellationTokenSource();
        try
        {
            var key = (Text: text, Voice: voice ?? VoiceId, Speed: Math.Max(0.5, settings.Speed * factor));
            if (!sounds.TryGetValue(key, out var clip)) { clip = await tts.SynthesizeAsync(text, key.Voice, key.Item3, cts.Token); if (sounds.Count > 100) sounds.Clear(); sounds[key] = clip; }
            if (sinceSend is not null) log.LogInformation("От отправки до озвучки {Milliseconds} мс", sinceSend.ElapsedMilliseconds);
            PlayingText = text;
            await player.PlayAsync(clip, cts.Token);
        }
        catch (OperationCanceledException) { }
        catch (SpeechException e) { log.LogWarning(e, "Озвучка"); if (onError is null) Message = e.Message; else onError(e.Message); }
        finally { if (playing == cts) { playing = null; PlayingText = null; } }
    }
}
