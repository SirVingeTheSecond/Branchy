using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Branchy.Views;

public partial class ConfirmDiscardWindow : Window
{
    // Avalonia's XAML loader needs a constructor without parameters.
    public ConfirmDiscardWindow()
    {
        InitializeComponent();
    }

    public static Task<bool> AskAsync(Window owner, string question)
    {
        var window = new ConfirmDiscardWindow();
        window.QuestionText.Text = question;
        window.Opened += (_, _) => window.CancelButton.Focus();
        return window.ShowDialog<bool>(owner);
    }

    private void OnDiscard(object? sender, RoutedEventArgs args) => Close(true);

    private void OnCancelClick(object? sender, RoutedEventArgs args) => Close(false);
}
