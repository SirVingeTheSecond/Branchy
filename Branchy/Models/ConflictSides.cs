namespace Branchy.Models;

/// <summary>
/// The side of a conflict whose version of a file the user keeps.
/// </summary>
public enum ConflictSide
{
    Ours,
    Theirs
}

/// <summary>
/// Whether the index has our version and their version of a conflicted path.
/// Git keeps our version as stage 2 and theirs as stage 3.
/// A side without a version deleted the path or never had it.
/// </summary>
public sealed record ConflictSides(bool HasOurs, bool HasTheirs)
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
