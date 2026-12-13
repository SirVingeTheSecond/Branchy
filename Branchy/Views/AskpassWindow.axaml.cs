using Avalonia.Controls;
using Avalonia.Interactivity;
using Branchy.Services;

namespace Branchy.Views;

/// <summary>
/// Asks the user for the answer to one prompt of git or ssh.
/// </summary>
public sealed partial class AskpassWindow : Window
{
    private const char HiddenCharacter = '\u2022';

    // Avalonia's XAML loader needs a constructor without parameters.
    public AskpassWindow()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Shows the prompt over the owner and returns the answer, or null when the user cancels.
    /// </summary>
    public static Task<string?> AskAsync(Window owner, string prompt)
    {
        var window = new AskpassWindow();
        var kind = AskpassPrompt.KindOf(prompt);
        var isQuestion = kind == AskpassPromptKind.YesNo;
        window.PromptText.Text = prompt.Trim();
        window.AnswerBox.IsVisible = !isQuestion;
        window.AnswerBox.PasswordChar = kind == AskpassPromptKind.Secret ? HiddenCharacter : default;
        window.OkButton.IsVisible = !isQuestion;
        window.OkButton.IsDefault = !isQuestion;
        window.YesButton.IsVisible = isQuestion;
        window.YesButton.IsDefault = isQuestion;
        window.NoButton.IsVisible = isQuestion;
        window.Opened += (_, _) => window.AnswerBox.Focus();
        return window.ShowDialog<string?>(owner);
    }

    private void OnOk(object? sender, RoutedEventArgs args) => Close(AnswerBox.Text ?? string.Empty);

    private void OnYes(object? sender, RoutedEventArgs args) => Close("yes");

    private void OnNo(object? sender, RoutedEventArgs args) => Close("no");

    private void OnCancel(object? sender, RoutedEventArgs args) => Close(null);
}
