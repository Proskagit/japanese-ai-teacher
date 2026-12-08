using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using JapaneseCompanion.Core.Japanese;

namespace JapaneseCompanion.Desktop.Views;

/// <summary>Текст, где изменённые слова выделены: ошибка красным и подчёркнута, исправление зелёным. Не только цветом, чтобы разницу было видно всем.</summary>
public class Marked : AvaloniaObject
{
    public static readonly AttachedProperty<IReadOnlyList<TextPart>?> WrongProperty = AvaloniaProperty.RegisterAttached<Marked, TextBlock, IReadOnlyList<TextPart>?>("Wrong");
    public static readonly AttachedProperty<IReadOnlyList<TextPart>?> RightProperty = AvaloniaProperty.RegisterAttached<Marked, TextBlock, IReadOnlyList<TextPart>?>("Right");
    public static IReadOnlyList<TextPart>? GetWrong(TextBlock b) => b.GetValue(WrongProperty);
    public static void SetWrong(TextBlock b, IReadOnlyList<TextPart>? v) => b.SetValue(WrongProperty, v);
    public static IReadOnlyList<TextPart>? GetRight(TextBlock b) => b.GetValue(RightProperty);
    public static void SetRight(TextBlock b, IReadOnlyList<TextPart>? v) => b.SetValue(RightProperty, v);

    static Marked()
    {
        WrongProperty.Changed.AddClassHandler<TextBlock>((b, e) => Show(b, e.NewValue as IReadOnlyList<TextPart>, "WrongBrush", true));
        RightProperty.Changed.AddClassHandler<TextBlock>((b, e) => Show(b, e.NewValue as IReadOnlyList<TextPart>, "GoodBrush", false));
    }

    static void Show(TextBlock block, IReadOnlyList<TextPart>? parts, string brush, bool underline)
    {
        var inlines = new InlineCollection();
        foreach (var p in parts ?? [])
        {
            var run = new Run(p.Text);
            if (p.Changed) { run.FontWeight = FontWeight.Bold; if (underline) run.TextDecorations = TextDecorations.Underline; run.Bind(TextElement.ForegroundProperty, block.GetResourceObservable(brush)); }
            inlines.Add(run);
        }
        block.Inlines = inlines;
    }
}
