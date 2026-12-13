using System.Collections.ObjectModel;
using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

/// <summary>
/// Lists the stashes newest first.
/// </summary>
public sealed partial class StashesViewModel : ViewModelBase
{
    private readonly Repository _repository;
    private readonly Func<Task<StashRequest?>> _askStash;
    private readonly Func<Confirmation, Task<bool>> _confirm;

    /// <param name="askStash">Asks for the message of a new stash and returns null when the user cancels.</param>
    /// <param name="confirm">Shows a question and returns whether the user confirms its action.</param>
    public StashesViewModel(
        Repository repository,
        Func<Task<StashRequest?>> askStash,
        Func<Confirmation, Task<bool>> confirm,
        ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        _askStash = askStash;
        _confirm = confirm;
        StashCommand = CreateCommand(StashAsync, () => repository.Snapshot.Status.Changes.Count > 0);
        ApplyCommand = CreateCommand(() => repository.RunAsync(GitOperation.ApplyStash(SelectedStash!.Entry)), () => SelectedStash is not null);
        PopCommand = CreateCommand(() => repository.RunAsync(GitOperation.PopStash(SelectedStash!.Entry)), () => SelectedStash is not null);
        DropCommand = CreateCommand(DropAsync, () => SelectedStash is not null);
        Update();
        repository.SnapshotChanged += Update;
    }

    public ObservableCollection<StashViewModel> Stashes { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand), nameof(PopCommand), nameof(DropCommand))]
    public partial StashViewModel? SelectedStash { get; set; }

    public int Count => Stashes.Count;

    /// <summary>
    /// Stashes the changes of the working tree.
    /// Git would do nothing in a clean working tree and the command is disabled then.
    /// </summary>
    public IAsyncRelayCommand StashCommand { get; }

    public IAsyncRelayCommand ApplyCommand { get; }

    public IAsyncRelayCommand PopCommand { get; }

    /// <summary>
    /// Asks first and then drops the selected stash.
    /// </summary>
    public IAsyncRelayCommand DropCommand { get; }

    public override void Dispose() => _repository.SnapshotChanged -= Update;

    // Without the untracked files a tree with only untracked changes has nothing to stash.
    // Git would exit with 0 and the user would see nothing happen.
    private async Task StashAsync()
    {
        if (await _askStash() is not { } request)
        {
            return;
        }

        var hasTrackedChange = _repository.Snapshot.Status.Changes.Any(change => change.Kind != FileChangeKind.Untracked);
        if (!request.IncludeUntracked && !hasTrackedChange)
        {
            ErrorBanner.Show("Only untracked files changed. Include them to stash them.");
            return;
        }

        await _repository.RunAsync(GitOperation.Stash(request));
    }

    // The stash is read before the question because a refresh can change the selection while the user decides.
    // A dropped stash stays in the object store until git prunes it but Branchy offers no way to find it again.
    private async Task DropAsync()
    {
        var stash = SelectedStash!.Entry;
        if (await _confirm(new Confirmation($"Drop the stash \"{stash.Message}\"? Branchy cannot restore it.", "Drop")))
        {
            await _repository.RunAsync(GitOperation.DropStash(stash));
        }
    }

    // A refresh that lists the same stashes keeps the list and its scroll position.
    // A new stash moves every older one down a row and the selection follows the stash by its id.
    private void Update()
    {
        StashCommand.NotifyCanExecuteChanged();
        var stashes = _repository.Snapshot.Stashes;
        if (Stashes.Select(stash => stash.Entry.Id).SequenceEqual(stashes.Select(stash => stash.Id)))
        {
            return;
        }

        var selectedId = SelectedStash?.Entry.Id;
        Stashes.Clear();
        foreach (var stash in stashes)
        {
            Stashes.Add(new StashViewModel(stash));
        }

        SelectedStash = Stashes.FirstOrDefault(stash => stash.Entry.Id == selectedId);
        OnPropertyChanged(nameof(Count));
    }
}
