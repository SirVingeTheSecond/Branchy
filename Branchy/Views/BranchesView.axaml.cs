using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Branchy.ViewModels;

namespace Branchy.Views;

public partial class BranchesView : UserControl
{
    public BranchesView()
    {
        InitializeComponent();
    }

    // Avalonia has no command binding for a double tap.
    // A double tap on the column headers switches nothing.
    // Execute runs the command without asking CanExecute.
    private void OnBranchListDoubleTapped(object? sender, TappedEventArgs args)
    {
        var isOnRow = (args.Source as Visual)?.FindAncestorOfType<TableViewRow>(includeSelf: true) is not null;
        if (isOnRow && DataContext is BranchesViewModel branches && branches.SwitchCommand.CanExecute(null))
        {
            branches.SwitchCommand.Execute(null);
        }
    }
}
