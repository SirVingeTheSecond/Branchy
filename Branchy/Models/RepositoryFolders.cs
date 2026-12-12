namespace Branchy.Models;

/// <summary>
/// Where a repository keeps its files.
/// In a linked worktree the git folder is outside the working tree and the shared refs are in the main repository's git folder.
/// In any other repository the git folder is the ".git" folder of the working tree and keeps the refs itself.
/// </summary>
/// <param name="WorkingTree">The root folder of the checked-out files.</param>
/// <param name="GitFolder">The folder with HEAD and the index of this working tree.</param>
/// <param name="CommonGitFolder">The folder with the refs that every worktree of the repository shares.</param>
public sealed record RepositoryFolders(string WorkingTree, string GitFolder, string CommonGitFolder);
