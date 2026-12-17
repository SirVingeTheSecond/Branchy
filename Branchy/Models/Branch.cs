using System.Diagnostics.CodeAnalysis;

namespace Branchy.Models;

/// <param name="Name">The short name such as "main" or "origin/main".</param>
/// <param name="LocalName">The name of the local branch such as "main" for both "main" and "origin/main".</param>
/// <param name="FullName">The full name such as "refs/remotes/origin/main" that tells every branch apart.</param>
/// <param name="RemoteName">The remote of a remote branch such as "origin", and null for a local branch.</param>
/// <remarks>Every git command that names a local branch uses <paramref name="LocalName"/> because git can shorten "main" to "heads/main".</remarks>
/// <param name="CommitId">The full id of the commit the branch points at.</param>
public record Branch(string Name, string LocalName, bool IsCurrent, string FullName, string? RemoteName, string CommitId)
{
    [MemberNotNullWhen(true, nameof(RemoteName))]
    public bool IsRemote => RemoteName is not null;
}
