using Branchy.Models;

namespace Branchy.ViewModels;

public sealed class CommitFileViewModel(Commit commit, CommitFileChange file) : FileRowViewModel(file.Path, file.Kind)
{
    public DiffSource Source { get; } = new DiffSource.CommitFile(commit, file);
}
