
namespace Branchy.Models;

// LocalName is "main" for both "main" and "origin/main".
// Every git command that names a local branch uses LocalName because git can shorten "main" to "heads/main".
public record Branch(string Name, string LocalName, bool IsCurrent, bool IsRemote);
