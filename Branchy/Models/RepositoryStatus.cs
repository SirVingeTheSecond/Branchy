namespace Branchy.Models;

public record BranchStatus(string Name, int AheadBy, int BehindBy);

public record RepositoryStatus(BranchStatus Branch, IReadOnlyList<FileChange> Changes);
