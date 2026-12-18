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
    public void Constructor_WithRecordedOutput_RecognizesTheKind(string standardError, string standardOutput, GitErrorKind kind)
    {
        new GitException(standardError, standardOutput).Kind.Should().Be(kind);
    }

    [Theory]
    [InlineData("fatal: pathspec 'x' did not match any files\nhint: check the path\n", "", "pathspec 'x' did not match any files")]
    [InlineData("fatal: Unable to create 'C:/repo/.git/worktrees/linked/index.lock': File exists.\n", "", "C:/repo/.git/worktrees/linked/index.lock")]
    [InlineData("", "CONFLICT (content): Merge conflict in a.txt\nCONFLICT (content): Merge conflict in b.txt\n", "a.txt")]
    [InlineData("", "CONFLICT (content): Merge conflict in a.txt\nCONFLICT (content): Merge conflict in b.txt\n", "b.txt")]
    public void Message_WithRecordedOutput_ContainsTheUsefulPart(string standardError, string standardOutput, string expectedPart)
    {
        new GitException(standardError, standardOutput).Message.Should().Contain(expectedPart).And.NotContainAny("fatal:", "hint:");
    }
}
