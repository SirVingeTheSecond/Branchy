using Avalonia.Controls;
using Avalonia.Interactivity;
using Branchy.Models;

namespace Branchy.Views;

/// <summary>
/// Asks for the message of a stash and whether it takes the untracked files.
/// </summary>
public sealed partial class StashWindow : Window
{
    // Avalonia's XAML loader needs a constructor without parameters.
    public StashWindow()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Shows the window over the owner and returns the user's choice, or null when the user cancels.
    /// </summary>
    public static Task<StashRequest?> AskAsync(Window owner)
    {
        var window = new StashWindow();
        window.Opened += (_, _) => window.MessageBox.Focus();
        return window.ShowDialog<StashRequest?>(owner);
    }

    private void OnStash(object? sender, RoutedEventArgs args) =>
        Close(new StashRequest((MessageBox.Text ?? string.Empty).Trim(), IncludeUntrackedBox.IsChecked == true));

    private void OnCancel(object? sender, RoutedEventArgs args) => Close(null);
}
