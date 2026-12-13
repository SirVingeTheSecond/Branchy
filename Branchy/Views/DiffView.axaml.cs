using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Branchy.ViewModels;

namespace Branchy.Views;

public partial class DiffView : UserControl
{
    public DiffView()
    {
        InitializeComponent();
    }

    // The diff pane's list copies with the platform's copy keys, such as Ctrl+C on Windows.
    private async void OnDiffListKeyDown(object? sender, KeyEventArgs args)
    {
        var copyGestures = Application.Current?.PlatformSettings?.HotkeyConfiguration.Copy ?? [];
        if (copyGestures.Any(gesture => gesture.Matches(args)) && sender is ListBox { DataContext: DiffViewModel diff } && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            args.Handled = true;
            await clipboard.SetTextAsync(diff.SelectedText);
        }
    }
}
