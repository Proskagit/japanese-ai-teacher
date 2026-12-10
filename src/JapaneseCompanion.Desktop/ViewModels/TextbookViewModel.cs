using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JapaneseCompanion.Core.Learning;
using JapaneseCompanion.Core.Textbook;
using JapaneseCompanion.Core.Conversation;
using JapaneseCompanion.Infrastructure.Textbook;
using Microsoft.Extensions.Logging;

namespace JapaneseCompanion.Desktop.ViewModels;

public partial class TextbookViewModel(ITextbookStore store, TextbookImporter importer, ILogger<TextbookViewModel> log) : ObservableObject
{
    /// <summary>Ширина, к которой приведены страница и рамка фрагмента.</summary>
    const double Width = 1000;
    TextbookFile? file; int page, request;
    int picturePage = Lesson6PicturePractice.DefaultPdfPage;

    public IReadOnlyList<string> LessonNames { get; } = ["Все уроки", .. Enumerable.Range(1, 25).Select(n => $"Урок {n}")];
    public ObservableCollection<FragmentItem> Items { get; } = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Lesson), nameof(HasCourse), nameof(CanStartPicturePractice))] public partial int LessonIndex { get; set; } = 6;
    partial void OnLessonIndexChanged(int value) => _ = SearchAsync();
    [ObservableProperty] public partial string Query { get; set; } = "";
    partial void OnQueryChanged(string value) => _ = SearchAsync();
    [ObservableProperty] public partial FragmentItem? Selected { get; set; }
    partial void OnSelectedChanged(FragmentItem? value) { EditText = value?.Fragment.Text ?? ""; if (value is not null) _ = ShowPageAsync(value.Fragment.PdfPage); }
    [ObservableProperty] public partial string EditText { get; set; } = "";
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanStartPicturePractice))] public partial bool HasBook { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ImageHeight))] public partial Bitmap? PageImage { get; set; }
    [ObservableProperty] public partial string? PageTitle { get; set; }
    [ObservableProperty] public partial bool ShowFrame { get; set; }
    [ObservableProperty] public partial bool PicturePracticeActive { get; set; }
    [ObservableProperty] public partial bool PicturePracticeFinished { get; set; }
    [ObservableProperty] public partial int PictureExerciseIndex { get; set; }
    [ObservableProperty] public partial int PictureItemIndex { get; set; }
    int pictureCorrect;
    public double ImageHeight => PageImage is { } i ? Width * i.PixelSize.Height / i.PixelSize.Width : 0;
    public double FrameX => PicturePracticeActive ? CurrentExercise.X * Width - 6 : (Selected?.Fragment.X ?? 0) * Width - 8;
    public double FrameY => PicturePracticeActive ? CurrentExercise.Y * ImageHeight - 6 : (Selected?.Fragment.Y ?? 0) * ImageHeight - 14;
    public double FrameWidth => PicturePracticeActive ? CurrentExercise.W * Width + 12 : (Selected?.Fragment.W ?? 0) * Width + 16;
    public double FrameHeight => PicturePracticeActive ? CurrentExercise.H * ImageHeight + 12 : (Selected?.Fragment.H ?? 0) * ImageHeight + 22;
    public PictureExercise CurrentExercise => Lesson6PicturePractice.Exercises[Math.Clamp(PictureExerciseIndex, 0, Lesson6PicturePractice.Exercises.Length - 1)];
    public PictureExerciseItem CurrentPictureItem => CurrentExercise.Items[Math.Clamp(PictureItemIndex, 0, CurrentExercise.Items.Length - 1)];
    public string PictureProgress => PicturePracticeFinished ? "Завершено · 16 заданий" : PicturePracticeActive ? $"Упражнение {PictureExerciseIndex + 1} из 4 · пункт {PictureItemIndex + 1} из 4" : "";
    public string PictureTitle => CurrentExercise.Title;
    public string PictureInstruction => CurrentExercise.Instruction;
    public string PictureSample => CurrentExercise.Sample;
    public string PicturePrompt => CurrentPictureItem.Prompt;
    public bool CanStartPicturePractice => HasBook && LessonIndex == Lesson6PicturePractice.Lesson;
    /// <summary>null, пока выбраны все уроки.</summary>
    public int? Lesson => LessonIndex > 0 ? LessonIndex : null;

    /// <summary>Есть готовые объяснения и задания.</summary>
    public bool HasCourse => Course.Lesson(LessonIndex) is not null;

    public async Task LoadAsync() { file = await store.CurrentAsync(); HasBook = file is not null; await SearchAsync(); if (Selected is null && Items.Count > 0) Selected = Items[0]; }

    public async Task StartPicturePracticeAsync()
    {
        file ??= await store.CurrentAsync();
        if (file is null) { Message = "Сначала импортируйте свой PDF учебника."; return; }
        if (LessonIndex != Lesson6PicturePractice.Lesson) { Message = "Задания с картинками подготовлены для урока 6."; return; }
        picturePage = PageNumbers.For(file.Hash) is { } numbers
            ? Enumerable.Range(1, file.Pages).FirstOrDefault(n => numbers.Printed(n) == Lesson6PicturePractice.PrintedPage, Lesson6PicturePractice.DefaultPdfPage)
            : Lesson6PicturePractice.DefaultPdfPage;
        PictureExerciseIndex = PictureItemIndex = pictureCorrect = 0; PicturePracticeFinished = false;
        Selected = null; PicturePracticeActive = true; Message = null;
        await ShowPageAsync(picturePage);
        NotifyPictureProperties();
    }

    public void StopPicturePractice() { PicturePracticeActive = PicturePracticeFinished = false; Message = null; NotifyPictureProperties(); }

    public Task RestartPicturePracticeAsync() => StartPicturePracticeAsync();

    /// <summary>Проверяет один ответ; неверный ответ остаётся доступен для исправления.</summary>
    public bool SubmitPictureAnswer(string answer)
    {
        if (PicturePracticeActive && DialogueService.HasRussian(answer))
        {
            Message = "Русская фраза распознана. Для проверки введите или произнесите ответ по-японски.";
            return false;
        }
        if (!PicturePracticeActive || !Lesson6PicturePractice.IsCorrect(PictureExerciseIndex, PictureItemIndex, answer))
        {
            if (PicturePracticeActive && !PicturePracticeFinished) Message = "Пока не совпало. Попробуйте ещё раз или посмотрите образец выше.";
            return false;
        }
        pictureCorrect++; Message = "Верно!";
        if (++PictureItemIndex >= CurrentExercise.Items.Length)
        {
            PictureItemIndex = 0;
            if (++PictureExerciseIndex >= Lesson6PicturePractice.Exercises.Length)
            {
                PicturePracticeFinished = true;
                Message = $"Все четыре упражнения пройдены. Верных ответов: {pictureCorrect} из 16.";
            }
            else Message = "Упражнение завершено. Переходим дальше.";
        }
        NotifyPictureProperties(); return true;
    }

    void NotifyPictureProperties()
    {
        foreach (var name in new[] { nameof(PictureTitle), nameof(PictureInstruction), nameof(PictureSample), nameof(PicturePrompt), nameof(PictureProgress), nameof(PicturePracticeFinished), nameof(CanStartPicturePractice), nameof(FrameX), nameof(FrameY), nameof(FrameWidth), nameof(FrameHeight), nameof(ShowFrame) }) OnPropertyChanged(name);
        ShowFrame = PicturePracticeActive && page == picturePage;
    }

    async Task SearchAsync()
    {
        if (file is null) return;
        int mine = ++request; var found = await store.FragmentsAsync(Lesson, Query); if (mine != request) return;
        Items.Clear(); foreach (var f in found) Items.Add(new(f));
        Message = found.Count == 0 ? "В учебнике не найдено." : null;
    }

    /// <summary>Открыть страницу, по которой задан вопрос.</summary>
    public async Task OpenPageAsync(int pdfPage) { file ??= await store.CurrentAsync(); HasBook = file is not null; Selected = null; await ShowPageAsync(pdfPage); if (Items.Count == 0) await SearchAsync(); }

    async Task ShowPageAsync(int number)
    {
        if (file is null || number < 1 || number > file.Pages) return;
        page = number;
        try
        {
            if (await PdfFile.PageImageAsync(file.Path, number) is not { } bytes) { if (page == number) { PageImage = null; PageTitle = $"Страница PDF {number}: скана нет"; ShowFrame = false; } return; }
            var image = await Task.Run(() => Bitmap.DecodeToWidth(new MemoryStream(bytes), 1400)); if (page != number) { image.Dispose(); return; }
            var old = PageImage; PageImage = image; old?.Dispose();
            PageTitle = PageNumbers.For(file.Hash)?.Printed(number) is { } p ? $"Страница {p} (в PDF {number})" : $"Страница PDF {number}";
            ShowFrame = PicturePracticeActive ? number == picturePage : Selected?.Fragment.PdfPage == number;
            foreach (var n in new[] { nameof(FrameX), nameof(FrameY), nameof(FrameWidth), nameof(FrameHeight) }) OnPropertyChanged(n);
        }
        catch (TextbookException e) { log.LogWarning(e, "Страница учебника"); Message = e.Message + " Если вы перенесли PDF, импортируйте его снова: правки сохранятся."; }
    }

    [RelayCommand] Task PreviousPageAsync() => ShowPageAsync(page - 1);
    [RelayCommand] Task NextPageAsync() => ShowPageAsync(page + 1);

    [RelayCommand]
    async Task SaveTextAsync()
    {
        if (Selected is not { } s || string.IsNullOrWhiteSpace(EditText)) return;
        await store.SaveTextAsync(s.Fragment, EditText.Trim()); s.Refresh();
        int next = Items.IndexOf(s) + 1; if (next > 0 && next < Items.Count) Selected = Items[next];
    }

    [RelayCommand(IncludeCancelCommand = true)]
    async Task ImportAsync(string path, CancellationToken ct)
    {
        try
        {
            bool added = await importer.ImportAsync(path, new Progress<string>(t => { if (ImportCommand.IsRunning) Message = t; }), ct);
            Selected = null; await LoadAsync(); Message = added ? "Учебник импортирован." : "Учебник разобран заново. Ваши правки сохранены.";
        }
        catch (OperationCanceledException) { Message = "Импорт остановлен, прежние данные на месте."; }
        catch (TextbookException e) { log.LogError(e, "Импорт учебника"); Message = e.Message; }
        catch (Exception e) { log.LogError(e, "Импорт учебника"); Message = $"Импорт не удался ({e.GetType().Name}). Подробности в журнале."; }
    }
}

public class FragmentItem(Fragment fragment) : ObservableObject
{
    public Fragment Fragment => fragment;
    public string Text => fragment.Text;
    public string Details => char.ToUpper(fragment.Reference[0]) + fragment.Reference[1..] + fragment.Status switch { FragmentStatus.Review => " · нужна проверка", FragmentStatus.Checked => " · проверено", _ => "" };
    public void Refresh() => OnPropertyChanged(string.Empty);
}
