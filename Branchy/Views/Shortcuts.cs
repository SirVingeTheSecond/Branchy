using Avalonia.Input;

namespace Branchy.Views;

/// <summary>
/// The shortcut keys of the main window that a menu item shows beside its command.
/// The window binds the keys that work anywhere.
/// A list binds the keys that act on its selected row.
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

    public static KeyGesture Rename { get; } = new(Key.F2);

    public static KeyGesture Delete { get; } = new(Key.Delete, KeyModifiers.Shift);

    public static KeyGesture StageLines { get; } = new(Key.S);

    public static KeyGesture UnstageLines { get; } = new(Key.U);
}
