using System.Globalization;
using Branchy.Models;

namespace Branchy.ViewModels;

public sealed class StashViewModel(StashEntry entry)
{
    public StashEntry Entry { get; } = entry;

    public string Message => Entry.Message;

    /// <summary>
    /// The local time of the stash in the current culture's short date and short time.
    /// </summary>
    public string DateText { get; } = entry.CreatedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
}
