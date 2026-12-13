using System.Globalization;
using Branchy.Models;

namespace Branchy.ViewModels;

/// <summary>
/// One row of the history list: a commit and its graph cell.
/// </summary>
public sealed class HistoryRowViewModel(Commit commit, GraphRow graph)
{
    public Commit Commit { get; } = commit;

    public GraphRow Graph { get; } = graph;

    /// <summary>
    /// The author date in local time in the current culture's short date and short time, or empty for the working tree.
    /// It is formatted only for the rows on screen.
    /// </summary>
    public string DateText => Commit.IsWorkingTree ? string.Empty : Commit.AuthorDate.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
}
