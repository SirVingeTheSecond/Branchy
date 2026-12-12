namespace Branchy.Models;

/// <summary>
/// The name of the operation that runs, such as "Pushing", and the newest step git reported for it.
/// The step is null until git reports one.
/// </summary>
public sealed record OperationProgress(string OperationName, GitProgress? Step);
