using CommunityToolkit.Mvvm.Input;
using Yrk.PdfStudio.App.Imaging;

namespace Yrk.PdfStudio.App.ViewModels;

/// <summary>The amount in words window: the same words as the right-click menu, without having to find it.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "Each asynchronous operation disposes its cancellation source in finally; tab teardown must not dispose active work.")]
public sealed partial class MainViewModel
{
    private IRelayCommand? _amountWordsCommand;

    public IRelayCommand AmountWordsCommand => _amountWordsCommand ??= new RelayCommand(AskAmountWords);

    private void AskAmountWords()
    {
        if (_dialogs.AskAmountWords(_document is not null) is { } words)
        {
            BeginPlacement(new Placement(PlacedItemKind.Text, null, null, "Click where the words should go. Press Esc to cancel.", Words: words));
        }
    }

    private PlacedItemViewModel PlaceAmountWords(PageViewModel page, double x, double y, string words)
    {
        var style = _newTextStyle;
        var size = TextRendering.Measure(words, style);
        if (size.Width > page.WidthPoints)
        {
            var padding = 2 * TextRendering.Padding;
            // Leave room for the editor border and WPF glyph metric rounding at the new size.
            style = style with { FontSize = style.FontSize * (page.WidthPoints - padding - 1) / (size.Width - padding) };
            size = TextRendering.Measure(words, style);
        }

        var item = PlacedItemViewModel.CreateText(page.Index, page.WidthPoints, page.HeightPoints, style, isAmountWords: true);
        item.Text = words;
        item.Bounds = item.ToBounds(x, y - (size.Height / 2), size.Width, size.Height);
        AttachItem(item);
        _undo.Push(() => DetachItem(item), () => AttachItem(item));
        return item;
    }
}
