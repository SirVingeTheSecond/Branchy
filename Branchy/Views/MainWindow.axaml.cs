using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Branchy.Models;
using Branchy.Services;
using Branchy.ViewModels;

namespace Branchy.Views;

/// <summary>
/// Restores the window where it was when the app closed.
/// It tells the view model when it gains or loses focus.
/// </summary>
public sealed partial class MainWindow : Window
{
    private PixelPoint _normalPosition;
    private Size _normalSize;
    private CommandLogWindow? _commandLogWindow;
    private Control? _lastFocusedList;

    // Avalonia's XAML loader needs a constructor without parameters.
    // The settings therefore come through a required property.
    public MainWindow()
    {
        InitializeComponent();

        Opened += (_, _) => RestoreWindowState();
        PositionChanged += (_, _) => RememberNormalBounds();
        Resized += (_, _) => RememberNormalBounds();
        Closing += (_, _) => SaveWindowState();
        Activated += (_, _) => SetWindowActive(true);
        Deactivated += (_, _) => SetWindowActive(false);
    }

    public required ISettingsService Settings { get; init; }

    /// <summary>
    /// Opens the file at the full path with the operating system's default app.
    /// </summary>
    public async Task OpenFileAsync(string path)
    {
        if (!await Launcher.LaunchFileInfoAsync(new FileInfo(path)))
        {
            throw new InvalidOperationException($"No app could open {path}.");
        }
    }

    private void RememberNormalBounds()
    {
        if (WindowState == WindowState.Normal)
        {
            _normalPosition = Position;
            _normalSize = ClientSize;
        }
    }

    private void RestoreWindowState()
    {
        var state = Settings.GetWindowState();
        if (state is not null && state.Width >= MinWidth && state.Height >= MinHeight)
        {
            Width = state.Width;
            Height = state.Height;

            // A position on a screen that is no longer connected would put the window out of sight.
            var position = new PixelPoint(state.X, state.Y);
            if (Screens.All.Any(screen => screen.WorkingArea.Contains(position)))
            {
                Position = position;
            }

            if (state.IsMaximized)
            {
                WindowState = WindowState.Maximized;
            }
        }

        _normalPosition = Position;
        _normalSize = new Size(Width, Height);
    }

    private void SaveWindowState()
    {
        if (WindowState == WindowState.Minimized)
        {
            return;
        }

        Settings.SetWindowState(new SavedWindowState(
            _normalPosition.X,
            _normalPosition.Y,
            (int)_normalSize.Width,
            (int)_normalSize.Height,
            WindowState == WindowState.Maximized));
    }

    private void SetWindowActive(bool isActive) => (DataContext as MainWindowViewModel)?.SetWindowActive(isActive);

    private void OnExitClick(object? sender, RoutedEventArgs args) => Close();

    // One log window follows the main window and shows the log of whichever repository is open.
    private void OnCommandLogClick(object? sender, RoutedEventArgs args)
    {
        if (_commandLogWindow is { } open)
        {
            open.Activate();
            return;
        }

        _commandLogWindow = new CommandLogWindow { DataContext = DataContext };
        _commandLogWindow.Closed += (_, _) => _commandLogWindow = null;
        _commandLogWindow.Show(this);
    }

    private void OnListGotFocus(object? sender, FocusChangedEventArgs args) => _lastFocusedList = (Control)sender!;

    // A refresh replaces the items of a list and removes the focused row with them.
    // No control has the keyboard focus then and the selected row takes it so the keys keep working in the list.
    // A refresh of the file lists also reloads the diff.
    // Only the list that had the focus last takes it back so that the keys keep working where the user was.
    private void OnListSelectionChanged(object? sender, SelectionChangedEventArgs args)
    {
        var list = (SelectingItemsControl)sender!;
        var hadFocusLast = _lastFocusedList is null || _lastFocusedList == list;
        if (list.SelectedItem is { } item && hadFocusLast && FocusManager?.GetFocusedElement() is null)
        {
            Dispatcher.UIThread.Post(() => list.ContainerFromItem(item)?.Focus(NavigationMethod.Directional), DispatcherPriority.Loaded);
        }
    }

    // The diff pane's list copies with the platform's copy keys, such as Ctrl+C on Windows.
    private async void OnDiffLinesKeyDown(object? sender, KeyEventArgs args)
    {
        var copyGestures = Application.Current?.PlatformSettings?.HotkeyConfiguration.Copy ?? [];
        if (copyGestures.Any(gesture => gesture.Matches(args)))
        {
            args.Handled = true;
            await CopySelectedDiffLinesAsync();
        }
    }

    private async void OnCopyDiffLinesClick(object? sender, RoutedEventArgs args) => await CopySelectedDiffLinesAsync();

    private async Task CopySelectedDiffLinesAsync()
    {
        if (DiffLines.DataContext is DiffViewModel diff && Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(diff.SelectedText);
        }
    }

    // Avalonia has no command binding for a double tap.
    // A double tap on the column headers switches nothing.
    // Execute runs the command without asking CanExecute.
    private void OnBranchListDoubleTapped(object? sender, TappedEventArgs args)
    {
        var isOnRow = (args.Source as Visual)?.FindAncestorOfType<TableViewRow>(includeSelf: true) is not null;
        if (isOnRow && sender is TableView { DataContext: BranchesViewModel branches } && branches.SwitchCommand.CanExecute(null))
        {
            branches.SwitchCommand.Execute(null);
        }
    }
}
