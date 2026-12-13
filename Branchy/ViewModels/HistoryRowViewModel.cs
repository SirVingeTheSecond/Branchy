using System.Globalization;
using Branchy.Models;

namespace Branchy.ViewModels;

public class HistoryRowViewModel(Commit commit, GraphRow graphRow)
{
    public Commit Commit { get; } = commit;

    public GraphRow GraphRow { get; } = graphRow;

    public string DateText => Commit.AuthorDate.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
}
