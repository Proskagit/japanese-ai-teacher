using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JapaneseCompanion.Core.Japanese;
using JapaneseCompanion.Core.Speech;
using JapaneseCompanion.Desktop.ViewModels;
using JapaneseCompanion.Infrastructure.Persistence;

namespace JapaneseCompanion.Desktop.Views;

public partial class MainWindow : Window
{
    // Столбцы あかさたなはまやらわ, строки по гласным.
    static readonly string[] Rows = ["あかさたなはまやらわ", "いきしちにひみ り ", "うくすつぬふむゆるを", "えけせてねへめ れ ", "おこそとのほもよろん"];
    MainViewModel? Model => DataContext as MainViewModel;
    bool katakana;

    public MainWindow()
    {
        InitializeComponent();
        InputBox.TextChanged += (_, _) => ConvertInput(InputBox);
        PictureInputBox.TextChanged += (_, _) => ConvertInput(PictureInputBox);
        // До TextBox: сам он Enter не отдаёт.
        InputBox.AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Model?.SendCommand.Execute(null); } }, RoutingStrategies.Tunnel);
        PictureInputBox.AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Model?.SendCommand.Execute(null); } }, RoutingStrategies.Tunnel);
        BuildKeyboard();
        // Запись, пока зажата кнопка «Говорить» или колёсико мыши в любом месте окна. Обработчики туннельные: Button сам съедает нажатие.
        foreach (var (button, language) in new[] { (MicButton, SpeechLanguage.Japanese), (RuMicButton, SpeechLanguage.Russian) })
        {
            button.AddHandler(PointerPressedEvent, (_, e) => { if (e.GetCurrentPoint(button).Properties.IsLeftButtonPressed && button.IsEffectivelyEnabled) { e.Handled = true; e.Pointer.Capture(button); Model?.PressMic(language); } }, RoutingStrategies.Tunnel);
            button.AddHandler(PointerReleasedEvent, (_, e) => { if (e.InitialPressMouseButton == MouseButton.Left) { e.Handled = true; e.Pointer.Capture(null); Model?.ReleaseMic(); } }, RoutingStrategies.Tunnel);
            button.Click += (_, _) => Model?.ToggleRecordingCommand.Execute(language); // клавиатура: пробел или Enter на кнопке
        }
        foreach (var (button, language) in new[] { (PictureMicButton, SpeechLanguage.Japanese), (PictureRuMicButton, SpeechLanguage.Russian) })
        {
            button.AddHandler(PointerPressedEvent, (_, e) => { if (e.GetCurrentPoint(button).Properties.IsLeftButtonPressed && button.IsEffectivelyEnabled) { e.Handled = true; e.Pointer.Capture(button); Model?.PressMic(language); } }, RoutingStrategies.Tunnel);
            button.AddHandler(PointerReleasedEvent, (_, e) => { if (e.InitialPressMouseButton == MouseButton.Left) { e.Handled = true; e.Pointer.Capture(null); Model?.ReleaseMic(); } }, RoutingStrategies.Tunnel);
            button.Click += (_, _) => Model?.ToggleRecordingCommand.Execute(language);
        }
        AddHandler(PointerPressedEvent, (_, e) => { if (e.GetCurrentPoint(this).Properties.IsMiddleButtonPressed) { e.Handled = true; Model?.PressMic(SpeechLanguage.Japanese); } }, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, (_, e) => { if (e.InitialPressMouseButton == MouseButton.Middle) { e.Handled = true; Model?.ReleaseMic(); } }, RoutingStrategies.Tunnel);
        ImportButton.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new() { Title = "Выберите PDF учебника", FileTypeFilter = [FilePickerFileTypes.Pdf] });
            if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) Model?.Textbook.ImportCommand.Execute(path);
        };
        FilePickerFileType[] copies = [new("Копия прогресса") { Patterns = ["*" + ProgressBackup.Extension, "*.db"] }];
        ExportButton.Click += async (_, _) =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new() { Title = "Сохранить копию прогресса", SuggestedFileName = $"Japanese AI Teacher {DateTime.Now:yyyy-MM-dd}{ProgressBackup.Extension}", DefaultExtension = ProgressBackup.Extension[1..], FileTypeChoices = [new("Копия прогресса") { Patterns = ["*" + ProgressBackup.Extension] }] });
            if (file?.TryGetLocalPath() is { } path) Model?.Settings.Backup.ExportCommand.Execute(path);
        };
        RestoreButton.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new() { Title = "Выберите копию прогресса", FileTypeFilter = copies });
            if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) Model?.Settings.Backup.ChooseCommand.Execute(path);
        };
        FolderButton.Click += async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new() { Title = "Папка для второй копии" });
            if (folders.FirstOrDefault()?.TryGetLocalPath() is { } path) Model?.Settings.Backup.SetFolderCommand.Execute(path);
        };
        Scroll.AddHandler(DoubleTappedEvent, ShowWord, RoutingStrategies.Bubble, true);
        Scroll.AddHandler(PointerPressedEvent, TranslateSelection, RoutingStrategies.Tunnel, true);
        // Вместо меню «Копировать» показываем перевод.
        Scroll.AddHandler(ContextRequestedEvent, (_, e) => { if (translated) { translated = false; e.Handled = true; } }, RoutingStrategies.Tunnel, true);
        // Открытая подсказка не должна прятаться за нижним краем.
        Scroll.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is Button { CommandParameter: TurnViewModel t } b && b.Command == Model?.ToggleHintCommand)
                Dispatcher.UIThread.Post(() => { if (t.ShowHint) b.FindAncestorOfType<ContentPresenter>()?.BringIntoView(); }, DispatcherPriority.Background);
        });
        Opened += async (_, _) =>
        {
            if (Model is not { } m) return;
            void ToEnd() => Dispatcher.UIThread.Post(Scroll.ScrollToEnd, DispatcherPriority.Background);
            m.Turns.CollectionChanged += (_, _) => ToEnd();
            m.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(m.Message) or nameof(m.ShowKeyboard) or nameof(m.IsBusy)) ToEnd();
                // После распознавания Enter сразу отправляет фразу.
                if (e.PropertyName == nameof(m.Heard) && m.Heard is not null) Dispatcher.UIThread.Post(() => { InputBox.Focus(); InputBox.CaretIndex = InputBox.Text?.Length ?? 0; }, DispatcherPriority.Background);
            };
            // После входа в браузере возвращаем окно вперёд.
            m.Settings.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(m.Settings.IsSignedIn)) Activate(); };
            m.Settings.Backup.RestartNeeded += () => { App.Restart = true; Close(); };
            await m.InitializeAsync();
        };
    }

    void ShowWord(object? sender, TappedEventArgs e)
    {
        if (Model is not { } m || (e.Source as Visual)?.FindAncestorOfType<SelectableTextBlock>(true) is not { } block || (block.Inlines is { Count: > 0 } parts ? parts.Text : block.Text) is not { } text) return;
        var hit = block.TextLayout.HitTestPoint(e.GetPosition(block));
        if (!hit.IsInside || Glossary.Find(text, hit.CharacterHit.FirstCharacterIndex) is not { } word) return;
        // После собственного выделения SelectableTextBlock: он делит японский текст не на слова.
        Dispatcher.UIThread.Post(() =>
        {
            block.SelectionStart = word.Start; block.SelectionEnd = word.Start + word.Length;
            WordPopup.IsOpen = false; WordPopup.PlacementTarget = block; WordPopup.PlacementRect = block.TextLayout.HitTestTextRange(word.Start, word.Length).FirstOrDefault(); WordPopup.IsOpen = true;
            _ = m.TranslateWordAsync(text, word);
        });
    }

    bool translated;
    /// <summary>Правая кнопка по выделенному японскому тексту — перевод выделенного.</summary>
    void TranslateSelection(object? sender, PointerPressedEventArgs e)
    {
        if (Model is not { } m || !e.GetCurrentPoint(this).Properties.IsRightButtonPressed || (e.Source as Visual)?.FindAncestorOfType<SelectableTextBlock>(true) is not { } block) return;
        string text = (block.Inlines is { Count: > 0 } parts ? parts.Text : block.Text) ?? ""; int from = Math.Min(block.SelectionStart, block.SelectionEnd), to = Math.Max(block.SelectionStart, block.SelectionEnd);
        if (to <= from || to > text.Length || !text[from..to].Any(c => KanaText.IsKana(c) || c is >= '一' and <= '龯')) return;
        e.Handled = translated = true;
        WordPopup.IsOpen = false; WordPopup.PlacementTarget = block; WordPopup.PlacementRect = block.TextLayout.HitTestTextRange(from, to - from).FirstOrDefault(); WordPopup.IsOpen = true;
        _ = m.TranslatePartAsync(text, text[from..to]);
    }

    void ConvertInput(TextBox box)
    {
        if (Model is not { } m || box.Text is not { Length: > 0 } text) return;
        var converted = RomajiConverter.Convert(text, m.KanaMode);
        if (converted == text) return;
        int caret = RomajiConverter.Convert(text[..Math.Min(box.CaretIndex, text.Length)], m.KanaMode).Length;
        box.Text = converted; box.CaretIndex = Math.Min(caret, converted.Length);
    }

    void BuildKeyboard()
    {
        Keyboard.Children.Clear();
        for (int i = 0; i < Rows.Length; i++)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var c in Rows[i])
                if (c == ' ') line.Children.Add(new Border { Width = 40 });
                else { var kana = katakana ? KanaText.ToKatakana(c.ToString()) : c.ToString(); line.Children.Add(KeyButton(kana, () => Insert(kana))); }
            line.Children.Add(new Border { Width = 14 });
            var tsu = katakana ? "ッ" : "っ";
            (string, Action)[] extra = i switch
            {
                0 => [("゛", () => Edit(KanaText.ToggleDakuten)), ("゜", () => Edit(KanaText.ToggleHandakuten)), ("小", () => Edit(KanaText.ToggleSmall))],
                1 => [(tsu, () => Insert(tsu)), ("ー", () => Insert("ー")), ("、", () => Insert("、"))],
                2 => [("。", () => Insert("。")), ("？", () => Insert("？")), ("←", () => Edit(t => t.Length > 0 ? t[..^1] : t))],
                3 => [(katakana ? "ひらがな" : "カタカナ", () => { katakana = !katakana; BuildKeyboard(); })],
                _ => [("Пробел", () => Insert(" ")), ("Ввод", () => Model?.SendCommand.Execute(null))]
            };
            foreach (var (text, act) in extra) line.Children.Add(KeyButton(text, act));
            Keyboard.Children.Add(line);
        }
    }

    static Button KeyButton(string text, Action act)
    {
        var b = new Button { Content = text, Classes = { "key" } };
        if (text.Length > 1) { b.Width = 70; b.FontSize = 13; }
        b.Click += (_, _) => act();
        return b;
    }

    void Insert(string s) => Edit(t => t + s);

    /// <summary>Меняет текст слева от курсора.</summary>
    void Edit(Func<string, string> before)
    {
        var text = InputBox.Text ?? ""; int at = Math.Min(InputBox.CaretIndex, text.Length);
        var head = before(text[..at]);
        InputBox.Text = head + text[at..]; InputBox.CaretIndex = head.Length;
    }
}
