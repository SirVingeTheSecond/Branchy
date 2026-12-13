using Avalonia.Input;

namespace Branchy.Views;

/// <summary>
/// The shortcut keys that work anywhere in the main window.
/// The main window binds each gesture to its command and its menu item shows the same gesture.
/// Keys that act on the selected row of a list are bound on that list.
/// </summary>
public static class Shortcuts
{
    public static KeyGesture OpenRepository { get; } = new(Key.O, KeyModifiers.Control);

    public static KeyGesture Refresh { get; } = new(Key.F5);

    // The Win32 keyboard guide lists Ctrl+L and Ctrl+K among the keys that no Windows convention takes.
    public static KeyGesture Pull { get; } = new(Key.L, KeyModifiers.Control);

    public static KeyGesture Push { get; } = new(Key.K, KeyModifiers.Control);

    // A fetch is a pull without the merge and gets the pull key with Shift.
    public static KeyGesture Fetch { get; } = new(Key.L, KeyModifiers.Control | KeyModifiers.Shift);

    public static KeyGesture Commit { get; } = new(Key.Enter, KeyModifiers.Control);

    // SourceGit uses the same key.
    // Ctrl+B is bold in a text editor and Branchy formats no text.
    public static KeyGesture NewBranch { get; } = new(Key.B, KeyModifiers.Control);
}
