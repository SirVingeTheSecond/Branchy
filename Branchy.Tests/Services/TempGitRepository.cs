using System.Diagnostics;
using System.Text;

namespace Branchy.Tests.Services;

/// <summary>
/// A real git repository in a temporary folder.
/// The folder and every linked worktree are deleted when the test ends.
/// It sets its own user name and email so a commit never depends on the machine's global git config.
/// </summary>
public sealed class TempGitRepository : IDisposable
{
    public TempGitRepository(bool isBare = false)
    {
        Path = Directory.CreateTempSubdirectory("branchy-test-").FullName;
        RunGit(isBare ? ["init", "--bare", "-b", "main"] : ["init", "-b", "main"]);
        RunGit(["config", "user.email", "test@branchy.local"]);
        RunGit(["config", "user.name", "Branchy Test"]);
    }

    private readonly List<string> _linkedWorktrees = [];

    public string Path { get; }

    public string FullPath(string relativePath) => System.IO.Path.Combine(Path, relativePath);

    public void WriteFile(string relativePath, string content)
    {
        var fullPath = FullPath(relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }

    public void CommitFile(string relativePath, string content)
    {
        WriteFile(relativePath, content);
        RunGit(["add", "--", relativePath]);
        RunGit(["commit", "-m", $"Adding {relativePath}"]);
    }

    /// <summary>
    /// Adds a linked worktree on a new branch in another temporary folder and returns that folder.
    /// </summary>
    public string AddLinkedWorktree()
    {
        var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"branchy-linked-{Guid.NewGuid():N}");
        RunGit(["worktree", "add", "-b", System.IO.Path.GetFileName(folder), folder]);
        _linkedWorktrees.Add(folder);
        return folder;
    }

    public string RunGit(IReadOnlyList<string> arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = Path,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)!;
        var errorTask = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        return process.ExitCode == 0
            ? output
            : throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {errorTask.Result}");
    }

    // Git marks its object files read-only.
    // Directory.Delete refuses to delete a read-only file.
    public void Dispose()
    {
        foreach (var folder in _linkedWorktrees.Append(Path))
        {
            DeleteFolder(folder);
        }
    }

    private static void DeleteFolder(string folder)
    {
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            file.Attributes = FileAttributes.Normal;
        }

        Directory.Delete(folder, recursive: true);
    }
}
