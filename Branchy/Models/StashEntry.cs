namespace Branchy.Models;

public record StashEntry(int Index, string Id, DateTimeOffset CreatedAt, string Message);
