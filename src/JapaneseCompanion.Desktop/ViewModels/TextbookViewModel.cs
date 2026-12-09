using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JapaneseCompanion.Core.Learning;
using JapaneseCompanion.Core.Textbook;
using JapaneseCompanion.Infrastructure.Textbook;
using Microsoft.Extensions.Logging;

namespace JapaneseCompanion.Desktop.ViewModels;

public partial class TextbookViewModel(ITextbookStore store, TextbookImporter importer, ILogger<TextbookViewModel> log) : ObservableObject
{
    /// <summary>Ширина, к которой приведены страница и рамка фрагмента.</summary>
    const double Width = 1000;
    TextbookFile? file; int page, request;

    public IReadOnlyList<string> LessonNames { get; } = ["Все уроки", .. Enumerable.Range(1, 25).Select(n => $"Урок {n}")];
    public ObservableCollection<FragmentItem> Items { get; } = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Lesson), nameof(HasCourse))] public partial int LessonIndex { get; set; } = 6;
    partial void OnLessonIndexChanged(int value) => _ = SearchAsync();
    [ObservableProperty] public partial string Query { get; set; } = "";
    partial void OnQueryChanged(string value) => _ = SearchAsync();
    [ObservableProperty] public partial FragmentItem? Selected { get; set; }
    partial void OnSelectedChanged(FragmentItem? value) { EditText = value?.Fragment.Text ?? ""; if (value is not null) _ = ShowPageAsync(value.Fragment.PdfPage); }
    [ObservableProperty] public partial string EditText { get; set; } = "";
    [ObservableProperty] public partial string? Message { get; set; }
    [ObservableProperty] public partial bool HasBook { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ImageHeight))] public partial Bitmap? PageImage { get; set; }
    [ObservableProperty] public partial string? PageTitle { get; set; }
    [ObservableProperty] public partial bool ShowFrame { get; set; }
    public double ImageHeight => PageImage is { } i ? Width * i.PixelSize.Height / i.PixelSize.Width : 0;
    public double FrameX => (Selected?.Fragment.X ?? 0) * Width - 8;
    public double FrameY => (Selected?.Fragment.Y ?? 0) * ImageHeight - 14;
    public double FrameWidth => (Selected?.Fragment.W ?? 0) * Width + 16;
    public double FrameHeight => (Selected?.Fragment.H ?? 0) * ImageHeight + 22;
    /// <summary>null, пока выбраны все уроки.</summary>
    public int? Lesson => LessonIndex > 0 ? LessonIndex : null;

    /// <summary>Есть готовые объяснения и задания.</summary>
    public bool HasCourse => Course.Lesson(LessonIndex) is not null;

    public async Task LoadAsync() { file = await store.CurrentAsync(); HasBook = file is not null; await SearchAsync(); if (Selected is null && Items.Count > 0) Selected = Items[0]; }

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
            ShowFrame = Selected?.Fragment.PdfPage == number;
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
