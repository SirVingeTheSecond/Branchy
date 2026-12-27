using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public class GitExceptionTests
{
    // Recorded from git 2.56.1 with LC_ALL=C.UTF-8.
    // The sign-in failure and the capitalized branch message of older versions are not recorded and their text comes from git's source.
    [Theory]
    [InlineData("fatal: not a git repository (or any of the parent directories): .git\n", "", GitErrorKind.NotARepository)]
    [InlineData("error: Your local changes to the following files would be overwritten by checkout:\n\tf.txt\n", "", GitErrorKind.LocalChangesWouldBeOverwritten)]
    [InlineData("To C:/remote\n ! [rejected]        main -> main (fetch first)\nerror: failed to push some refs\n", "", GitErrorKind.PushRejected)]
    [InlineData("From C:/remote\n ! [rejected] v1         -> v1  (would clobber existing tag)\n", "", GitErrorKind.Unknown)]
    [InlineData("", "On branch main\nnothing to commit, working tree clean\n", GitErrorKind.NothingToCommit)]
    [InlineData("fatal: could not read Username for 'https://example.com': terminal prompts disabled\n", "", GitErrorKind.AuthenticationFailed)]
    [InlineData("error: the branch 'topic' is not fully merged\nhint: If you are sure you want to delete it, run 'git branch -D topic'\n", "", GitErrorKind.BranchNotFullyMerged)]
    [InlineData("error: The branch 'topic' is not fully merged.\nIf you are sure you want to delete it, run 'git branch -D topic'.\n", "", GitErrorKind.BranchNotFullyMerged)]
    [InlineData("error: The following untracked working tree files would be overwritten by checkout:\n\ta file.txt\n\tsecond.txt\nPlease move or remove them before you switch branches.\nAborting\n", "", GitErrorKind.UntrackedFilesInTheWay)]
    [InlineData("error: The following untracked working tree files would be removed by merge:\n\tkeep.txt\nPlease move or remove them before you merge.\nAborting\n", "", GitErrorKind.UntrackedFilesInTheWay)]
    [InlineData("error: Updating the following directories would lose untracked files in them:\n\tdirname\n\nAborting\n", "", GitErrorKind.UntrackedFilesInTheWay)]
    [InlineData("error: Your local changes to the following files would be overwritten by merge:\n\ttracked.txt\nPlease commit your changes or stash them before you merge.\nerror: The following untracked working tree files would be overwritten by merge:\n\ta file.txt\n\tsecond.txt\nPlease move or remove them before you merge.\nAborting\n", "", GitErrorKind.UntrackedFilesInTheWay)]
    public void Constructor_WithRecordedOutput_RecognizesTheKind(string standardError, string standardOutput, GitErrorKind kind)
    {
        new GitException(standardError, standardOutput).Kind.Should().Be(kind);
    }

    [Theory]
    [InlineData("fatal: pathspec 'x' did not match any files\nhint: check the path\n", "", "pathspec 'x' did not match any files")]
    [InlineData("fatal: Unable to create 'C:/repo/.git/worktrees/linked/index.lock': File exists.\n", "", "C:/repo/.git/worktrees/linked/index.lock")]
    [InlineData("", "CONFLICT (content): Merge conflict in a.txt\nCONFLICT (content): Merge conflict in b.txt\n", "a.txt")]
    [InlineData("", "CONFLICT (content): Merge conflict in a.txt\nCONFLICT (content): Merge conflict in b.txt\n", "b.txt")]
    [InlineData("error: The following untracked working tree files would be overwritten by checkout:\n\ta file.txt\n\tsecond.txt\nPlease move or remove them before you switch branches.\nAborting\n", "", "in the way: a file.txt, second.txt.")]
    [InlineData("error: The following untracked working tree files would be removed by merge:\n\tkeep.txt\nPlease move or remove them before you merge.\nAborting\n", "", "in the way: keep.txt.")]
    [InlineData("error: Updating the following directories would lose untracked files in them:\n\tdirname\n\nAborting\n", "", "in the way: dirname.")]
    [InlineData("error: Your local changes to the following files would be overwritten by merge:\n\ttracked.txt\nPlease commit your changes or stash them before you merge.\nerror: The following untracked working tree files would be overwritten by merge:\n\ta file.txt\n\tsecond.txt\nPlease move or remove them before you merge.\nAborting\n", "", "in the way: a file.txt, second.txt.")]
    public void Message_WithRecordedOutput_ContainsTheUsefulPart(string standardError, string standardOutput, string expectedPart)
    {
        new GitException(standardError, standardOutput).Message.Should().Contain(expectedPart).And.NotContainAny("fatal:", "hint:", "tracked.txt");
    }
}
