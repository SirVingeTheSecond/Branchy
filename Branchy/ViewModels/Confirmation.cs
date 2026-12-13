namespace Branchy.ViewModels;

/// <summary>
/// A question before an action that loses work.
/// </summary>
/// <param name="Question">The question, such as "Delete the branch topic?".</param>
/// <param name="Action">The label of the button that does it, such as "Delete".</param>
public sealed record Confirmation(string Question, string Action);
