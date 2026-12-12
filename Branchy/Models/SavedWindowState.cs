namespace Branchy.Models;

/// <summary>
/// The window's position and size in its normal state.
/// A maximized window also remembers these to return to them.
/// </summary>
public sealed record SavedWindowState(int X, int Y, int Width, int Height, bool IsMaximized);
