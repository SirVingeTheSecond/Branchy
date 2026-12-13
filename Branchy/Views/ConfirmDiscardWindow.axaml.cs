using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Branchy.Views;

/// <summary>
/// Asks the user to confirm a discard that cannot be undone.
/// Cancel is the default button because Discard loses work.
/// </summary>
public sealed partial class ConfirmDiscardWindow : Window
{
    // Avalonia's XAML loader needs a constructor without parameters.
    public ConfirmDiscardWindow()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Shows the question over the owner and returns whether the user chose Discard.
    /// Closing the window returns false like Cancel does.
    /// </summary>
    public static Task<bool> AskAsync(Window owner, string question)
    {
        var window = new ConfirmDiscardWindow();
        window.QuestionText.Text = question;
        window.Opened += (_, _) => window.CancelButton.Focus();
        return window.ShowDialog<bool>(owner);
    }

    private void OnDiscard(object? sender, RoutedEventArgs args) => Close(true);

    private void OnCancel(object? sender, RoutedEventArgs args) => Close(false);
}
