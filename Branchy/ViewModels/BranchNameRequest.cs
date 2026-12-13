namespace Branchy.ViewModels;

/// <summary>
/// What the window that asks for a branch name shows.
/// </summary>
/// <param name="Title">The title such as "New branch".</param>
/// <param name="Action">The label of the button that uses the name, such as "Create".</param>
/// <param name="InitialName">The name in the box when the window opens.</param>
/// <param name="StartPoint">The branch or commit a new branch starts from, shown as "From: origin/feature", and null for a rename.</param>
/// <param name="OffersSwitch">Whether the window shows the check box "Switch to the new branch".</param>
public sealed record BranchNameRequest(string Title, string Action, string InitialName, string? StartPoint, bool OffersSwitch);
