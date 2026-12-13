namespace Branchy.ViewModels;

/// <param name="Name">The name the user typed.</param>
/// <param name="SwitchToBranch">Whether the check box "Switch to the new branch" was checked.</param>
public sealed record BranchNameAnswer(string Name, bool SwitchToBranch);
