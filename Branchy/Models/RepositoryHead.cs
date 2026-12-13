namespace Branchy.Models;

public record RepositoryHead(string? BranchName, string? CommitId, OperationInProgress OperationInProgress);
