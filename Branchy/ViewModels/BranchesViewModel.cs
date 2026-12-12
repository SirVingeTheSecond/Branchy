using System.Collections.ObjectModel;
using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

public sealed class BranchesViewModel : ViewModelBase
{
    private readonly Repository _repository;

    public BranchesViewModel(Repository repository, ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        SwitchCommand = CreateCommand<BranchViewModel>(branch =>
            branch.IsCurrent ? Task.CompletedTask : repository.RunAsync(GitOperation.Switch(branch.LocalName)));

        Update();
        repository.SnapshotChanged += Update;
    }

    public ObservableCollection<BranchViewModel> LocalBranches { get; } = [];

    public ObservableCollection<BranchViewModel> RemoteBranches { get; } = [];

    public bool HasLocalBranches => LocalBranches.Count > 0;

    public bool HasRemoteBranches => RemoteBranches.Count > 0;

    public IAsyncRelayCommand<BranchViewModel> SwitchCommand { get; }

    public override void Dispose() => _repository.SnapshotChanged -= Update;

    private void Update()
    {
        var branches = _repository.Snapshot.Branches;
        Replace(LocalBranches, branches.Where(branch => !branch.IsRemote).ToList());
        Replace(RemoteBranches, branches.Where(branch => branch.IsRemote).ToList());

        OnPropertyChanged(nameof(HasLocalBranches));
        OnPropertyChanged(nameof(HasRemoteBranches));
    }

    // A refresh after a checkout lists the same branches.
    // Only the current marker moves then and the lists keep their scroll position.
    private static void Replace(ObservableCollection<BranchViewModel> shown, List<Branch> branches)
    {
        if (shown.Select(branch => branch.Name).SequenceEqual(branches.Select(branch => branch.Name)))
        {
            foreach (var (shownBranch, branch) in shown.Zip(branches))
            {
                shownBranch.IsCurrent = branch.IsCurrent;
            }

            return;
        }

        shown.Clear();
        foreach (var branch in branches)
        {
            shown.Add(new BranchViewModel(branch));
        }
    }
}
