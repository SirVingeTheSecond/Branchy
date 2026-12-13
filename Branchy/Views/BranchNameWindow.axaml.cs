using System.Runtime.ExceptionServices;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Branchy.ViewModels;

namespace Branchy.Views;

public partial class BranchNameWindow : Window
{
    private Func<BranchNameAnswer, Task<string?>> _submit = null!;
    private ExceptionDispatchInfo? _failure;
    private bool _isSubmitting;

    public BranchNameWindow()
    {
        InitializeComponent();
        Closing += (_, args) => args.Cancel = _isSubmitting;
    }

    public static async Task AskAsync(Window owner, BranchNameRequest request, Func<BranchNameAnswer, Task<string?>> submit)
    {
        var window = new BranchNameWindow { Title = request.Title, _submit = submit };
        window.NameBox.Text = request.InitialName;
        window.StartPointText.Text = $"From: {request.ShownStartPoint}";
        window.StartPointText.IsVisible = request.ShownStartPoint is not null;
        window.SwitchBox.IsVisible = request.OffersSwitch;
        window.ActionButton.Content = request.ActionLabel;
        window.Opened += (_, _) =>
        {
            window.NameBox.Focus();
            window.NameBox.SelectAll();
        };
        await window.ShowDialog(owner);
        window._failure?.Throw();
    }

    // The buttons are disabled while git runs so that a second press does not submit the name twice.
    private async void OnActionClick(object? sender, RoutedEventArgs args)
    {
        var answer = new BranchNameAnswer(NameBox.Text ?? string.Empty, SwitchBox.IsChecked == true);
        SetSubmitting(true);
        string? refusal;
        try
        {
            refusal = await _submit(answer);
        }
        catch (Exception exception)
        {
            _failure = ExceptionDispatchInfo.Capture(exception);
            SetSubmitting(false);
            Close();
            return;
        }

        SetSubmitting(false);

        if (refusal is null)
        {
            Close();
            return;
        }

        RefusalText.Text = refusal;
        RefusalText.IsVisible = true;
        NameBox.Focus();
    }

    // The window stays open while git runs so that the result of the name always reaches the user.
    private void SetSubmitting(bool isSubmitting)
    {
        _isSubmitting = isSubmitting;
        ActionButton.IsEnabled = !isSubmitting;
        CancelButton.IsEnabled = !isSubmitting;
    }

    private void OnCancelClick(object? sender, RoutedEventArgs args) => Close();
}
