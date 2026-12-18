using Branchy.Models;

namespace Branchy.ViewModels;

public class CommitFileViewModel(Commit commit, CommitFileChange file) : FileRowViewModel(file.Path, LetterOf(file.Kind))
{
    public DiffSource Source { get; } = new DiffSource.CommitFile(commit, file);
}
