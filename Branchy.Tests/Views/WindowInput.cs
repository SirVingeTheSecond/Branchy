using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;

namespace Branchy.Tests.Views;

/// <summary>
/// Drives a headless window the way a user does with the keyboard.
/// </summary>
public static class WindowInput
{
    public static void FocusRow(Window window, string listName, int index)
    {
        var list = window.FindControl<TableView>(listName)!;
        list.SelectedIndex = index;
        Dispatcher.UIThread.RunJobs();
        list.ContainerFromIndex(index)!.Focus(NavigationMethod.Tab);
    }

    // RawInputModifiers gives Alt, Control, Shift and Meta the same values as KeyModifiers.
    public static void Press(Window window, KeyGesture gesture)
    {
        var modifiers = (RawInputModifiers)gesture.KeyModifiers;
        window.KeyPress(gesture.Key, modifiers, PhysicalKey.None, null);
        window.KeyRelease(gesture.Key, modifiers, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }
}
