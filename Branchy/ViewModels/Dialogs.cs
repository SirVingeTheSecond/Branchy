using Branchy.Models;

namespace Branchy.ViewModels;

/// <summary>
/// The windows and apps the view models open.
/// The app creates them once and the main window's view model passes them on.
/// Each view model below the workspace takes only the functions it uses.
/// </summary>
/// <param name="Confirm">Shows a question and returns whether the user confirms its action.</param>
/// <param name="AskBranchName">
/// Shows the request and passes each name the user enters to the submit function.
/// The submit function returns why it refused the name.
/// It returns null when it used the name and the window closes.
/// </param>
/// <param name="OpenFile">Opens the file at the full path with the operating system's default app.</param>
/// <param name="AskStash">Asks for the message of a new stash and returns null when the user cancels.</param>
/// <param name="PickFolder">Asks for a folder and returns its full path, or null when the user cancels.</param>
public record Dialogs(
    Func<Confirmation, Task<bool>> Confirm,
    Func<BranchNameRequest, Func<BranchNameAnswer, Task<string?>>, Task> AskBranchName,
    Func<string, Task> OpenFile,
    Func<Task<StashRequest?>> AskStash,
    Func<Task<string?>> PickFolder);
