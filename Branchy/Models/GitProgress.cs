namespace Branchy.Models;

/// <summary>
/// One step of a pull or push as git reports it, such as "Receiving objects" at 45 percent.
/// </summary>
public sealed record GitProgress(string Title, int Percent);
