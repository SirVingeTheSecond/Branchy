using System.Globalization;
using Branchy.Models;

namespace Branchy.ViewModels;

/// <summary>
/// One row of the history list: a commit and its graph cell.
/// </summary>
public class HistoryRowViewModel(Commit commit, GraphRow graph)
{
    public Commit Commit { get; } = commit;

    public GraphRow Graph { get; } = graph;

    // The date is formatted only for the rows on screen.
    public string DateText => Commit.IsWorkingTree ? string.Empty : Commit.AuthorDate.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
}
