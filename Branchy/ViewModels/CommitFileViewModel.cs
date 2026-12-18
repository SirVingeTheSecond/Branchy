using Branchy.Models;

namespace Branchy.ViewModels;

public class CommitFileViewModel(CommitComparison comparison, CommitFileChange file) : FileRowViewModel(file.Path, LetterOf(file.Kind))
{
    public DiffSource Source { get; } = new DiffSource.CommitFile(comparison, file);
}
