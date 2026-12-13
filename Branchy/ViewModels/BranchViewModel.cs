using Branchy.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Branchy.ViewModels;

public sealed partial class BranchViewModel : ObservableObject
{
    public BranchViewModel(Branch branch)
    {
        Name = branch.Name;
        LocalName = branch.LocalName;
        FullName = branch.FullName;
        RemoteName = branch.RemoteName;
        IsCurrent = branch.IsCurrent;
        IsRemote = branch.IsRemote;
    }

    public string Name { get; }

    /// <summary>
    /// The name without the remote.
    /// Switching to a remote branch switches to the local branch of this name.
    /// </summary>
    public string LocalName { get; }

    /// <summary>
    /// The full name such as "refs/remotes/origin/main" that tells every branch apart.
    /// </summary>
    public string FullName { get; }

    /// <summary>
    /// The remote of a remote branch such as "origin", and null for a local branch.
    /// </summary>
    public string? RemoteName { get; }

    public bool IsRemote { get; }

    [ObservableProperty]
    public partial bool IsCurrent { get; set; }
}
