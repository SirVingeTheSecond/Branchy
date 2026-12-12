namespace Branchy.Models;

// The position and size are the normal bounds that a maximized window returns to.
public record SavedWindowState(int X, int Y, int Width, int Height, bool IsMaximized);
