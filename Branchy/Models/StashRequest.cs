namespace Branchy.Models;

/// <summary>
/// What the user chose in the stash window.
/// </summary>
/// <param name="Message">The message of the stash, or empty for git's "WIP on branch: commit" message.</param>
/// <param name="IncludeUntracked">Whether the stash takes the untracked files too.</param>
public sealed record StashRequest(string Message, bool IncludeUntracked);
