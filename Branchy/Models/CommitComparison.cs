namespace Branchy.Models;

// The two sides of a diff-tree read: a parent and a commit, or no parent for a root commit.
public record CommitComparison(string? ParentId, string Id);
