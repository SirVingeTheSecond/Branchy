using System.Collections.ObjectModel;
using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

public partial class StashesViewModel : ViewModelBase
{
    private readonly Repository _repository;
    private readonly Func<Task<StashRequest?>> _askStash;

    public StashesViewModel(Repository repository, Func<Task<StashRequest?>> askStash, ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        _askStash = askStash;
        StashCommand = CreateCommand(StashAsync, () => repository.Snapshot.Status.Changes.Count > 0);
        OnSnapshotChanged();
        repository.SnapshotChanged += OnSnapshotChanged;
    }

    public ObservableCollection<StashViewModel> Stashes { get; } = [];

    [ObservableProperty]
    public partial StashViewModel? SelectedStash { get; set; }

    public IAsyncRelayCommand StashCommand { get; }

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
