using System.Collections.ObjectModel;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Branchy.ViewModels;

/// <summary>
/// Lists the stashes newest first.
/// </summary>
public sealed partial class StashesViewModel : ViewModelBase
{
    private readonly Repository _repository;

    public StashesViewModel(Repository repository, ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        Update();
        repository.SnapshotChanged += Update;
    }

    public ObservableCollection<StashViewModel> Stashes { get; } = [];

    [ObservableProperty]
    public partial StashViewModel? SelectedStash { get; set; }

    public int Count => Stashes.Count;

    public override void Dispose() => _repository.SnapshotChanged -= Update;

    // A refresh that lists the same stashes keeps the list and its scroll position.
    // A new stash moves every older one down a row and the selection follows the stash by its id.
    private void Update()
    {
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
