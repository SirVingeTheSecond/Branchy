using Avalonia.Controls;
using Avalonia.Interactivity;
using Branchy.Models;

namespace Branchy.Views;

public partial class StashWindow : Window
{
    public StashWindow()
    {
        InitializeComponent();
    }

    public static Task<StashRequest?> AskAsync(Window owner)
    {
        var window = new StashWindow();
        window.Opened += (_, _) => window.StashMessageBox.Focus();
        return window.ShowDialog<StashRequest?>(owner);
    }

    private void OnStashClick(object? sender, RoutedEventArgs args) =>
        Close(new StashRequest((StashMessageBox.Text ?? string.Empty).Trim(), IncludeUntrackedBox.IsChecked == true));

    private void OnCancelClick(object? sender, RoutedEventArgs args) => Close(null);
}
