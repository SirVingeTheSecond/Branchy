using Avalonia.Controls;
using Avalonia.Input;
using Branchy.ViewModels;

namespace Branchy.Views;

public partial class BranchesView : UserControl
{
    public BranchesView()
    {
        InitializeComponent();
    }

    // Avalonia has no command binding for a double tap and Execute runs the command without asking CanExecute.
    private void OnBranchDoubleTapped(object? sender, TappedEventArgs args)
    {
        if (sender is Control { DataContext: BranchViewModel branch }
            && DataContext is MainWindowViewModel { Workspace: { } workspace })
        {
            workspace.Branches.SwitchCommand.Execute(branch);
        }
    }
}
