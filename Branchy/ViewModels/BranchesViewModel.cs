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

    public BranchesViewModel(Repository repository, ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        SwitchCommand = CreateCommand(
            () => repository.RunAsync(GitOperation.Switch(SelectedBranch!.LocalName)),
            CanSwitch);

        Update();
        repository.SnapshotChanged += Update;
    }

    public ObservableCollection<BranchViewModel> Branches { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SwitchCommand))]
    public partial BranchViewModel? SelectedBranch { get; set; }

    public IAsyncRelayCommand SwitchCommand { get; }

    public override void Dispose() => _repository.SnapshotChanged -= Update;

    // The remote branch of the current branch switches to the current branch and would do nothing.
    private bool CanSwitch() =>
        SelectedBranch is { } selected && selected.LocalName != Branches.FirstOrDefault(branch => branch.IsCurrent)?.LocalName;

    // A refresh after a switch lists the same branches.
    // Only the current marker moves then and the list keeps its scroll position and selection.
    private void Update()
    {
        var branches = _repository.Snapshot.Branches;
        if (Branches.Select(branch => branch.Name).SequenceEqual(branches.Select(branch => branch.Name)))
        {
            foreach (var (shownBranch, branch) in Branches.Zip(branches))
            {
                shownBranch.IsCurrent = branch.IsCurrent;
            }
        }
        else
        {
            var selectedName = SelectedBranch?.Name;
            Branches.Clear();
            foreach (var branch in branches)
            {
                Branches.Add(new BranchViewModel(branch));
            }

            SelectedBranch = Branches.FirstOrDefault(branch => branch.Name == selectedName);
        }

        SwitchCommand.NotifyCanExecuteChanged();
    }
}
