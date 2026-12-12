using Branchy.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Branchy.ViewModels;

public partial class BranchViewModel : ObservableObject
{
    public BranchViewModel(Branch branch) => Branch = branch;

    [ObservableProperty]
    public partial Branch Branch { get; set; }
}
