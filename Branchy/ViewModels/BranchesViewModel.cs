using System.Collections.ObjectModel;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

/// <summary>
/// Lists the branches in the order git gives them.
/// Git sorts them by their full name and so lists the local branches before the remote branches.
/// </summary>
public sealed partial class BranchesViewModel : ViewModelBase
{
    private readonly Repository _repository;
    private readonly Func<Confirmation, Task<bool>> _confirm;
    private readonly Func<BranchNameRequest, Func<BranchNameAnswer, Task<string?>>, Task> _askBranchName;

    /// <param name="confirm">Shows a question and returns whether the user confirms the action.</param>
    /// <param name="askBranchName">
    /// Shows the request and passes each name the user enters to the submit function.
    /// The submit function returns why it refused the name.
    /// It returns null when it used the name and the window closes.
    /// </param>
    public BranchesViewModel(
        Repository repository,
        Func<Confirmation, Task<bool>> confirm,
        Func<BranchNameRequest, Func<BranchNameAnswer, Task<string?>>, Task> askBranchName,
        ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        _confirm = confirm;
        _askBranchName = askBranchName;
        SwitchCommand = CreateCommand(
            () => repository.RunAsync(GitOperation.Switch(SelectedBranch!.LocalName)),
            CanSwitch);
        NewBranchCommand = CreateCommand(
            () => CreateBranchAsync(Repository.HeadRevision, repository.Snapshot.Head.BranchName ?? Repository.HeadRevision),
            () => repository.Snapshot.Head.CommitId is not null);
        NewBranchFromSelectedCommand = CreateCommand(
            () => CreateBranchAsync(SelectedBranch!.FullName, SelectedBranch.Name),
            () => SelectedBranch is not null);
        RenameCommand = CreateCommand(RenameAsync, () => SelectedBranch is { IsRemote: false });
        DeleteCommand = CreateCommand(DeleteAsync, () => SelectedBranch is { IsCurrent: false });
        DeleteRemoteBranchCommand = CreateCommand<BranchViewModel>((branch, cancellationToken) =>
            repository.RunAsync(GitOperation.DeleteRemoteBranch(branch.RemoteName!, branch.LocalName), cancellationToken));

        Update();
        repository.SnapshotChanged += Update;
    }

    public ObservableCollection<BranchViewModel> Branches { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SwitchCommand), nameof(NewBranchFromSelectedCommand), nameof(RenameCommand), nameof(DeleteCommand))]
    public partial BranchViewModel? SelectedBranch { get; set; }

    public IAsyncRelayCommand SwitchCommand { get; }

    /// <summary>
    /// Creates a branch at HEAD.
    /// </summary>
    public IAsyncRelayCommand NewBranchCommand { get; }

    /// <summary>
    /// Creates a branch at the selected branch.
    /// </summary>
    public IAsyncRelayCommand NewBranchFromSelectedCommand { get; }

    /// <summary>
    /// Renames the selected local branch.
    /// </summary>
    public IAsyncRelayCommand RenameCommand { get; }

    /// <summary>
    /// Deletes the selected branch after a question.
    /// Git refuses to delete the current branch and the command is disabled on it.
    /// </summary>
    public IAsyncRelayCommand DeleteCommand { get; }

    /// <summary>
    /// Deletes the remote branch of the parameter on its remote.
    /// <see cref="DeleteCommand"/> runs it after its question so that Cancel stops only the network part.
    /// </summary>
    public IAsyncRelayCommand<BranchViewModel> DeleteRemoteBranchCommand { get; }

    public override void Dispose() => _repository.SnapshotChanged -= Update;

    // The remote branch of the current branch switches to the current branch and would do nothing.
    private bool CanSwitch() =>
        SelectedBranch is { } selected && selected.LocalName != Branches.FirstOrDefault(branch => branch.IsCurrent)?.LocalName;

    private Task CreateBranchAsync(string startPoint, string shownStartPoint) =>
        _askBranchName(
            new BranchNameRequest("New branch", "Create", InitialName: string.Empty, shownStartPoint, OffersSwitch: true),
            async answer =>
            {
                var refusal = await _repository.ValidateBranchNameAsync(answer.Name);
                if (refusal is not null)
                {
                    return refusal;
                }

                return await RunOrRefuseAsync(answer.SwitchToBranch
                    ? GitOperation.SwitchToNewBranch(answer.Name, startPoint)
                    : GitOperation.CreateBranch(answer.Name, startPoint));
            });

    // The branch is read before the window opens because a refresh can change the selection while the user types.
    private Task RenameAsync()
    {
        var localName = SelectedBranch!.LocalName;
        return _askBranchName(
            new BranchNameRequest("Rename branch", "Rename", localName, StartPoint: null, OffersSwitch: false),
            async answer =>
            {
                var refusal = await _repository.ValidateBranchNameAsync(answer.Name, renamedLocalName: localName);
                return refusal ?? await RunOrRefuseAsync(GitOperation.RenameBranch(localName, answer.Name));
            });
    }

    // Git decides whether the branch is merged.
    // lazygit asks the same second question before it forces the delete.
    private async Task DeleteAsync()
    {
        var branch = SelectedBranch!;
        if (branch.IsRemote)
        {
            await DeleteRemoteAsync(branch);
            return;
        }

        var localName = branch.LocalName;
        if (!await _confirm(new Confirmation($"Delete the branch {localName}?", "Delete")))
        {
            return;
        }

        try
        {
            await _repository.RunAsync(GitOperation.DeleteBranch(localName));
        }
        catch (GitException exception) when (exception.Kind == GitErrorKind.BranchNotFullyMerged)
        {
            var forceQuestion = new Confirmation(
                $"{localName} has commits that no other branch has. Delete it and those commits anyway?", "Delete anyway");
            if (await _confirm(forceQuestion))
            {
                await _repository.RunAsync(GitOperation.ForceDeleteBranch(localName));
            }
        }
    }

    private async Task DeleteRemoteAsync(BranchViewModel branch)
    {
        var question = new Confirmation(
            $"Delete the branch {branch.LocalName} on {branch.RemoteName}? Everyone who uses {branch.RemoteName} loses it.", "Delete");
        if (await _confirm(question))
        {
            await DeleteRemoteBranchCommand.ExecuteAsync(branch);
        }
    }

    // Git's refusal goes to the name window so that the user can correct the typed name.
    private async Task<string?> RunOrRefuseAsync(GitOperation operation)
    {
        try
        {
            await _repository.RunAsync(operation);
            return null;
        }
        catch (GitException exception)
        {
            return exception.Message;
        }
    }

    // A refresh after a switch lists the same branches.
    // Only the current marker moves then and the list keeps its scroll position and selection.
    // A local branch and a remote branch can have the same short name and the full name tells them apart.
    private void Update()
    {
        var branches = _repository.Snapshot.Branches;
        if (Branches.Select(branch => branch.FullName).SequenceEqual(branches.Select(branch => branch.FullName)))
        {
            foreach (var (shownBranch, branch) in Branches.Zip(branches))
            {
                shownBranch.IsCurrent = branch.IsCurrent;
            }
        }
        else
        {
            var selectedFullName = SelectedBranch?.FullName;
            Branches.Clear();
            foreach (var branch in branches)
            {
                Branches.Add(new BranchViewModel(branch));
            }

            SelectedBranch = Branches.FirstOrDefault(branch => branch.FullName == selectedFullName);
        }

        SwitchCommand.NotifyCanExecuteChanged();
        NewBranchCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }
}
