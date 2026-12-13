using Branchy.Models;

namespace Branchy.Tests.Fakes;

/// <summary>
/// Creates the branches that a test gives the fake git service.
/// </summary>
public static class TestBranch
{
    public static Branch Local(string name, bool isCurrent = false) =>
        new(name, name, isCurrent, IsRemote: false, $"refs/heads/{name}", RemoteName: null);

    public static Branch Remote(string remoteName, string localName) =>
        new($"{remoteName}/{localName}", localName, IsCurrent: false, IsRemote: true, $"refs/remotes/{remoteName}/{localName}", remoteName);
}
