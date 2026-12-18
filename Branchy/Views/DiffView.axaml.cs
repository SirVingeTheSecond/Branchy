using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Branchy.ViewModels;

namespace Branchy.Views;

public partial class DiffView : UserControl
{
    public DiffView()
    {
        InitializeComponent();
    }

    // The diff pane's list copies with the platform's copy keys, such as Ctrl+C on Windows.
    private async void OnDiffLinesKeyDown(object? sender, KeyEventArgs args)
    {
        var copyGestures = Application.Current?.PlatformSettings?.HotkeyConfiguration.Copy ?? [];
        if (copyGestures.Any(gesture => gesture.Matches(args)))
        {
            args.Handled = true;
            await CopySelectedDiffLinesAsync();
        }
    }

    private async void OnCopyDiffLinesClick(object? sender, RoutedEventArgs args) => await CopySelectedDiffLinesAsync();

    private async Task CopySelectedDiffLinesAsync()
    {
        if (DataContext is DiffViewModel diff && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(diff.SelectedText);
        }
    }
}
