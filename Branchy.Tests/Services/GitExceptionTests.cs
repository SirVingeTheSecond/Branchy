using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public sealed class GitExceptionTests
{
    [Fact]
    public void Constructor_WithAnUnknownErrorAndAHint_UsesTheErrorWithoutItsPrefix()
    {
        var exception = new GitException("fatal: pathspec 'x' did not match any files\nhint: check the path\n");

        exception.Kind.Should().Be(GitErrorKind.Unknown);
        exception.Message.Should().Be("pathspec 'x' did not match any files");
    }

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
    public void Constructor_WithRecordedOutput_RecognizesTheKind(string standardError, string standardOutput, GitErrorKind kind)
    {
        new GitException(standardError, standardOutput).Kind.Should().Be(kind);
    }

    [Fact]
    public void Constructor_WithTheIndexLockOfALinkedWorktree_NamesThatLock()
    {
        var exception = new GitException("fatal: Unable to create 'C:/repo/.git/worktrees/linked/index.lock': File exists.\n");

        exception.Message.Should().Contain("C:/repo/.git/worktrees/linked/index.lock");
    }

    [Fact]
    public void Constructor_WithAConflict_ListsTheConflictedFiles()
    {
        var exception = new GitException("", "CONFLICT (content): Merge conflict in a.txt\nCONFLICT (content): Merge conflict in b.txt\n");

        exception.Message.Should().Contain("a.txt").And.Contain("b.txt");
    }
}
