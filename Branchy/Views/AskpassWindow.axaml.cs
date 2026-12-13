using Avalonia.Controls;
using Avalonia.Interactivity;
using Branchy.Services;

namespace Branchy.Views;

public partial class AskpassWindow : Window
{
    private const char HiddenCharacter = '\u2022';

    public AskpassWindow()
    {
        InitializeComponent();
    }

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

    private void OnOkClick(object? sender, RoutedEventArgs args) => Close(AnswerBox.Text ?? string.Empty);

    private void OnYesClick(object? sender, RoutedEventArgs args) => Close("yes");

    private void OnNoClick(object? sender, RoutedEventArgs args) => Close("no");

    private void OnCancelClick(object? sender, RoutedEventArgs args) => Close(null);
}
