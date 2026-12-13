using System.Globalization;
using Branchy.Models;

namespace Branchy.ViewModels;

public class StashViewModel(Stash stash)
{
    public Stash Stash { get; } = stash;

    public string DateText { get; } = stash.CreatedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
}
