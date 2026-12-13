using Avalonia.Controls;
using Avalonia.Interactivity;
using Branchy.ViewModels;

namespace Branchy.Views;

/// <summary>
/// Asks the user to confirm an action that cannot be undone.
/// Cancel is the default button because the action loses work.
/// </summary>
public sealed partial class ConfirmWindow : Window
{
    // Avalonia's XAML loader needs a constructor without parameters.
    public ConfirmWindow()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Shows the question over the owner and returns whether the user chose the action.
    /// Closing the window returns false like Cancel does.
    /// </summary>
    public static Task<bool> AskAsync(Window owner, Confirmation confirmation)
    {
        var window = new ConfirmWindow();
        window.QuestionText.Text = confirmation.Question;
        window.ActionButton.Content = confirmation.Action;
        window.Opened += (_, _) => window.CancelButton.Focus();
        return window.ShowDialog<bool>(owner);
    }

    private void OnAction(object? sender, RoutedEventArgs args) => Close(true);

    private void OnCancel(object? sender, RoutedEventArgs args) => Close(false);
}
