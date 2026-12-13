using Branchy.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Branchy.ViewModels;

public sealed partial class BranchViewModel : ObservableObject
{
    public BranchViewModel(Branch branch)
    {
        Name = branch.Name;
        LocalName = branch.LocalName;
        IsCurrent = branch.IsCurrent;
        IsRemote = branch.IsRemote;
    }

    public string Name { get; }

    /// <summary>
    /// The name without the remote.
    /// Switching to a remote branch switches to the local branch of this name.
    /// </summary>
    public string LocalName { get; }

    public bool IsRemote { get; }

    [ObservableProperty]
    public partial bool IsCurrent { get; set; }
}
