using Avalonia.Input;

namespace Branchy.Views;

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
}
