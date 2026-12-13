namespace Branchy.Models;

/// <param name="Name">The short name such as "main" or "origin/main".</param>
/// <param name="LocalName">The name of the local branch such as "main" for both "main" and "origin/main".</param>
/// <remarks>Every git command that names a local branch uses <paramref name="LocalName"/> because git can shorten "main" to "heads/main".</remarks>
public sealed record Branch(string Name, string LocalName, bool IsCurrent, bool IsRemote);
