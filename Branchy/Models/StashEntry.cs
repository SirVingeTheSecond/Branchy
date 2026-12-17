namespace Branchy.Models;

/// <summary>
/// One entry of <c>git stash list</c>.
/// </summary>
/// <param name="Index">The N of stash@{N}, the entry's position in the list with the newest at 0.</param>
/// <param name="Id">The full commit id of the stash.</param>
/// <param name="Message">The reflog subject such as "On main: half done" or "WIP on main: 1a2b3c4 Subject".</param>
public record StashEntry(int Index, string Id, DateTimeOffset CreatedAt, string Message);
