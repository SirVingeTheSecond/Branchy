using System.Collections.ObjectModel;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

// Git sorts the branches by their full name and lists the local branches before the remote branches.
public partial class BranchesViewModel : ViewModelBase
{
    private readonly Repository _repository;

    public BranchesViewModel(Repository repository, ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        SwitchCommand = CreateCommand(
            () => repository.RunAsync(GitOperation.Switch(SelectedBranch!.Branch.LocalName)),
            CanSwitch);

        OnSnapshotChanged();
        repository.SnapshotChanged += OnSnapshotChanged;
    }

    public ObservableCollection<BranchViewModel> Branches { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SwitchCommand))]
    public partial BranchViewModel? SelectedBranch { get; set; }

    public IAsyncRelayCommand SwitchCommand { get; }

    public override void Dispose() => _repository.SnapshotChanged -= OnSnapshotChanged;

    // The remote branch of the current branch switches to the current branch and would do nothing.
    private bool CanSwitch() =>
        SelectedBranch is { } selected && selected.Branch.LocalName != Branches.FirstOrDefault(row => row.Branch.IsCurrent)?.Branch.LocalName;

    // A refresh after a switch lists the same branches.
    // Only the current marker moves then and the list keeps its scroll position and selection.
    private void OnSnapshotChanged()
    {
        var branches = _repository.Snapshot.Branches;
        if (Branches.Select(row => row.Branch.Name).SequenceEqual(branches.Select(branch => branch.Name)))
        {
            foreach (var (shownBranch, branch) in Branches.Zip(branches))
            {
                shownBranch.Branch = branch;
            }
        }
        else
        {
            var selectedName = SelectedBranch?.Branch.Name;
            Branches.Clear();
            foreach (var branch in branches)
            {
                Branches.Add(new BranchViewModel(branch));
            }

            SelectedBranch = Branches.FirstOrDefault(row => row.Branch.Name == selectedName);
        }

        SwitchCommand.NotifyCanExecuteChanged();
    }
}
