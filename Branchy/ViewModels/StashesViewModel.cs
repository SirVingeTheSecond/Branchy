using System.Collections.ObjectModel;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Branchy.ViewModels;

public partial class StashesViewModel : ViewModelBase
{
    private readonly Repository _repository;

    public StashesViewModel(Repository repository, ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        OnSnapshotChanged();
        repository.SnapshotChanged += OnSnapshotChanged;
    }

    public ObservableCollection<StashViewModel> Stashes { get; } = [];

    [ObservableProperty]
    public partial StashViewModel? SelectedStash { get; set; }

    public override void Dispose() => _repository.SnapshotChanged -= OnSnapshotChanged;

    // A refresh that lists the same stashes keeps the list and its scroll position.
    // A new stash moves every older one down a row and the selection follows the stash by its id.
    private void OnSnapshotChanged()
    {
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
