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
    }

    public string Name { get; }

    /// <summary>
    /// The name without the remote.
    /// A remote branch is listed by it under the remote section.
    /// </summary>
    public string LocalName { get; }

    [ObservableProperty]
    public partial bool IsCurrent { get; set; }
}
