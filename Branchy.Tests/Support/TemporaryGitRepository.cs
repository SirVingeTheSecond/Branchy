using System.Diagnostics;
using System.Text;
using FluentAssertions;

namespace Branchy.Tests.Support;

/// <summary>
/// A real git repository in a temporary folder.
/// The folder and every linked worktree are deleted when the test ends.
/// It sets its own user name and email so a commit never depends on the machine's global git config.
/// </summary>
public class TemporaryGitRepository : IDisposable
{
    public TemporaryGitRepository(bool isBare = false)
    {
        Path = Directory.CreateTempSubdirectory("branchy-test-").FullName;
        RunGit(isBare ? ["init", "--bare", "-b", "main"] : ["init", "-b", "main"]);
        RunGit(["config", "user.email", "test@branchy.local"]);
        RunGit(["config", "user.name", "Branchy Test"]);
    }

    private const int DeleteAttempts = 20;
    private static readonly TimeSpan DeleteRetryDelay = TimeSpan.FromMilliseconds(100);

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
    /// Commits file.txt and then a different line of it on main and on a new branch "other".
    /// A merge, rebase or cherry-pick of other into main then stops on a conflict.
    /// </summary>
    public void CommitConflictingBranches()
    {
        CommitFile("file.txt", "base");
        RunGit(["switch", "-c", "other"]);
        CommitFile("file.txt", "other");
        RunGit(["switch", "main"]);
        CommitFile("file.txt", "main");
    }

    /// <summary>
    /// Makes the commit of other the main of the bare remote as origin and deletes the local branch other.
    /// The fetch also creates origin/HEAD at that commit.
    /// Only the remote branches then point at the commit a pull of main merges.
    /// </summary>
    public void MoveOtherToOriginMain(TemporaryGitRepository remote)
    {
        RunGit(["push", "--quiet", remote.Path, "other:main"]);
        RunGit(["remote", "add", "origin", remote.Path]);
        RunGit(["fetch", "--quiet", "origin"]);
        RunGit(["branch", "--quiet", "--delete", "--force", "other"]);
        RunGit(["branch", "--quiet", "--set-upstream-to=origin/main"]);
    }

    /// <summary>
    /// Runs a git command in the folder that is expected to stop on a conflict.
    /// Git then exits with 1.
    /// </summary>
    public void StopOnConflict(string folder, params string[] arguments)
    {
        var run = () => RunGit(["-C", folder, .. arguments]);
        run.Should().Throw<InvalidOperationException>();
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

    // Branchy reads in the background and a git it started can still run in the folder for a moment after the test ends.
    // Windows refuses to delete a folder that a running process works in.
    private static void DeleteFolder(string folder)
    {
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            file.Attributes = FileAttributes.Normal;
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
                return;
            }
            catch (IOException) when (attempt < DeleteAttempts)
            {
                Thread.Sleep(DeleteRetryDelay);
            }
        }
    }
}
