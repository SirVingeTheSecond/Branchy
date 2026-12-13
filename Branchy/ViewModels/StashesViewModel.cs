using System.Collections.ObjectModel;
using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

public partial class StashesViewModel : ViewModelBase
{
    private const string StashKeptAfterConflict = "The stash is kept. Drop it once the conflicts are resolved.";

    private readonly Repository _repository;
    private readonly Func<Confirmation, Task<bool>> _confirm;
    private readonly Func<Task<StashRequest?>> _askStash;

    public StashesViewModel(
        Repository repository,
        Func<Confirmation, Task<bool>> confirm,
        Func<Task<StashRequest?>> askStash,
        ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        _confirm = confirm;
        _askStash = askStash;
        StashCommand = CreateCommand(StashAsync, () => repository.Snapshot.Status.Changes.Count > 0);
        ApplyCommand = CreateCommand(() => repository.RunAsync(GitOperation.ApplyStash(SelectedStash!.Stash)), () => SelectedStash is not null);
        PopCommand = CreateCommand(PopAsync, () => SelectedStash is not null);
        DropCommand = CreateCommand(DropAsync, () => SelectedStash is not null);
        OnSnapshotChanged();
        repository.SnapshotChanged += OnSnapshotChanged;
    }

    public ObservableCollection<StashViewModel> Stashes { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand), nameof(PopCommand), nameof(DropCommand))]
    public partial StashViewModel? SelectedStash { get; set; }

    public IAsyncRelayCommand StashCommand { get; }

    public IAsyncRelayCommand ApplyCommand { get; }

    public IAsyncRelayCommand PopCommand { get; }

    public IAsyncRelayCommand DropCommand { get; }

    public override void Dispose() => _repository.SnapshotChanged -= OnSnapshotChanged;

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

    private async Task PopAsync()
    {
        try
        {
            await _repository.RunAsync(GitOperation.PopStash(SelectedStash!.Stash));
        }
        catch (GitException exception) when (exception.Kind == GitErrorKind.Conflict)
        {
            ErrorBanner.Show($"{exception.Message}\n{StashKeptAfterConflict}");
        }
    }

    // The stash is read before the question because a refresh can change the selection while the user decides.
    // A dropped stash stays in the object store until git prunes it but Branchy offers no way to find it again.
    private async Task DropAsync()
    {
        var stash = SelectedStash!.Stash;
        if (await _confirm(new Confirmation($"Drop the stash \"{stash.Message}\"? Branchy cannot restore it.", "Drop")))
        {
            await _repository.RunAsync(GitOperation.DropStash(stash));
        }
    }

    // A refresh that lists the same stashes keeps the list and its scroll position.
    // A new stash moves every older one down a row and the selection follows the stash by its id.
    private void OnSnapshotChanged()
    {
        StashCommand.NotifyCanExecuteChanged();
        var stashes = _repository.Snapshot.Stashes;
        if (Stashes.Select(stash => stash.Stash.Id).SequenceEqual(stashes.Select(stash => stash.Id)))
        {
            return;
        }

        var selectedId = SelectedStash?.Stash.Id;
        Stashes.Clear();
        foreach (var stash in stashes)
        {
            Stashes.Add(new StashViewModel(stash));
        }

        SelectedStash = Stashes.FirstOrDefault(stash => stash.Stash.Id == selectedId);
    }
}
