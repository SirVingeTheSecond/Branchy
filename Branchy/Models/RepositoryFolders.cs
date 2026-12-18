namespace Branchy.Models;

// In a linked worktree GitFolder has HEAD and the index of this working tree and CommonGitFolder has the refs every worktree shares.
// In any other repository both are the ".git" folder of the working tree.
public record RepositoryFolders(string WorkingTree, string GitFolder, string CommonGitFolder);
