using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;

namespace Branchy.Tests.Views;

/// <summary>
/// Drives a headless window the way a user does with the keyboard.
/// </summary>
public static class WindowInput
{
    private static readonly TimeSpan GitWait = TimeSpan.FromSeconds(20);

    // Each pane view has its own name scope and the window's FindControl does not see into it.
    public static TControl Find<TControl>(Window window, string name)
        where TControl : Control =>
        window.GetVisualDescendants().OfType<TControl>().Single(control => control.Name == name);

    public static void FocusRow(Window window, string listName, int index)
    {
        var list = Find<TableView>(window, listName);
        list.SelectedIndex = index;
        Dispatcher.UIThread.RunJobs();
        list.ContainerFromIndex(index)!.Focus(NavigationMethod.Tab);
    }

    // RawInputModifiers gives Alt, Control, Shift and Meta the same values as KeyModifiers.
    // A dialog that the key closes on its press gets no release because a closed window takes no input.
    public static void Press(Window window, KeyGesture gesture)
    {
        var modifiers = (RawInputModifiers)gesture.KeyModifiers;
        window.KeyPress(gesture.Key, modifiers, PhysicalKey.None, null);
        if (window.IsVisible)
        {
            window.KeyRelease(gesture.Key, modifiers, PhysicalKey.None, null);
        }

        Dispatcher.UIThread.RunJobs();
    }

    // Alt with the access key of a menu opens it and the access key of an item runs the item.
    // Avalonia matches an access key by the text its key types.
    public static void ChooseMenuItem(Window window, Key menu, Key item)
    {
        Type(window, menu, RawInputModifiers.Alt);
        Type(window, item, RawInputModifiers.None);
    }

    private static void Type(Window window, Key letter, RawInputModifiers modifiers)
    {
        var text = letter.ToString().ToLowerInvariant();
        window.KeyPress(letter, modifiers, PhysicalKey.None, text);
        window.KeyRelease(letter, modifiers, PhysicalKey.None, text);
        Dispatcher.UIThread.RunJobs();
    }

    // Git runs in other processes and its results reach the window through the dispatcher.
    public static void WaitUntil(Func<bool> condition)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            stopwatch.Elapsed.Should().BeLessThan(GitWait, "git should have finished");
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(1);
        }
    }
}
