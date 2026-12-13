using Avalonia.Controls;
using Avalonia.Interactivity;
using Branchy.ViewModels;

namespace Branchy.Views;

// Cancel is the default button because the action loses work.
public partial class ConfirmWindow : Window
{
    public ConfirmWindow()
    {
        InitializeComponent();
    }

    public static Task<bool> AskAsync(Window owner, Confirmation confirmation)
    {
        var window = new ConfirmWindow();
        window.QuestionText.Text = confirmation.Question;
        window.ActionButton.Content = confirmation.ActionLabel;
        window.Opened += (_, _) => window.CancelButton.Focus();
        return window.ShowDialog<bool>(owner);
    }

    private void OnActionClick(object? sender, RoutedEventArgs args) => Close(true);

    private void OnCancelClick(object? sender, RoutedEventArgs args) => Close(false);
}
