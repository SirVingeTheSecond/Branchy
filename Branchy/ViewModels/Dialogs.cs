using Branchy.Models;

namespace Branchy.ViewModels;

// The submit function of AskBranchName returns why it refused the name, or null when it used the name and the window closes.
public record Dialogs(
    Func<Confirmation, Task<bool>> Confirm,
    Func<BranchNameRequest, Func<BranchNameAnswer, Task<string?>>, Task> AskBranchName,
    Func<string, Task> OpenFile,
    Func<Task<StashRequest?>> AskStash,
    Func<Task<string?>> PickFolder);
