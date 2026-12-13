using System.Globalization;
using Branchy.Models;

namespace Branchy.ViewModels;

public class HistoryRowViewModel(Commit commit, GraphRow graphRow)
{
    public Commit Commit { get; } = commit;

    public GraphRow GraphRow { get; } = graphRow;

    // The date is formatted only for the rows on screen.
    public string DateText => Commit.IsWorkingTree ? string.Empty : Commit.AuthorDate.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
}
