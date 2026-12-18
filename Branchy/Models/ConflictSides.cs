namespace Branchy.Models;

public enum ConflictSide
{
    Ours,
    Theirs
}

public record ConflictSides(bool HasOurs, bool HasTheirs)
{
    public static ConflictSides Of(ConflictKind kind) => kind switch
    {
        ConflictKind.BothModified or ConflictKind.BothAdded => new(HasOurs: true, HasTheirs: true),
        ConflictKind.AddedByUs or ConflictKind.DeletedByThem => new(HasOurs: true, HasTheirs: false),
        ConflictKind.AddedByThem or ConflictKind.DeletedByUs => new(HasOurs: false, HasTheirs: true),
        ConflictKind.BothDeleted => new(HasOurs: false, HasTheirs: false),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown conflict kind.")
    };

    public bool Has(ConflictSide side) => side switch
    {
        ConflictSide.Ours => HasOurs,
        ConflictSide.Theirs => HasTheirs,
        _ => throw new ArgumentOutOfRangeException(nameof(side), side, "Unknown conflict side.")
    };
}
