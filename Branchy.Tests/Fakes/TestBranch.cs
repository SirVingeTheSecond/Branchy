using Branchy.Models;

namespace Branchy.Tests.Fakes;

/// <summary>
/// Creates the branches that a test gives the fake git service.
/// </summary>
public static class TestBranch
{
    // Every branch points at the commit "1" unless a test needs another.
    public static Branch Local(string name, bool isCurrent = false, string commitId = "1") =>
        new(name, name, isCurrent, IsRemote: false, $"refs/heads/{name}", RemoteName: null, commitId);

    public static Branch Remote(string remoteName, string localName, string commitId = "1") =>
        new($"{remoteName}/{localName}", localName, IsCurrent: false, IsRemote: true, $"refs/remotes/{remoteName}/{localName}", remoteName, commitId);
}
