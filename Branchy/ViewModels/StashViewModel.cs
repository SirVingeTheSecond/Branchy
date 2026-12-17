using System.Globalization;
using Branchy.Models;

namespace Branchy.ViewModels;

public class StashViewModel(StashEntry entry)
{
    public StashEntry Entry { get; } = entry;

    public string DateText { get; } = entry.CreatedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
}
