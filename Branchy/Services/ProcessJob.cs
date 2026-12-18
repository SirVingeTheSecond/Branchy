using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Branchy.Services;

// Process.Kill(true) finds child processes by their parent id.
// It misses a process that Git for Windows' shell starts, such as the command in core.sshCommand.
// A process started by a process in a job joins the same job.
// Closing the job without ending it leaves the processes running.
public partial class ProcessJob : IDisposable
{
    private const uint ExitCodeOfKilledProcesses = 1;

    private readonly IntPtr _handle;

    private ProcessJob(Process process)
    {
        _handle = CreateJobObject(IntPtr.Zero, null);
        if (_handle == IntPtr.Zero || !AssignProcessToJobObject(_handle, process.Handle))
        {
            var error = new Win32Exception(Marshal.GetLastPInvokeError());
            Dispose();
            throw error;
        }
    }

    // On other systems killing the process tree already reaches every child.
    // When Windows refuses the job a cancellation kills only the process tree that Process.Kill finds.
    // A process that git started before it joined the job stays outside it.
    public static ProcessJob? TryCreate(Process process)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            return new ProcessJob(process);
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    public void Kill()
    {
        // A job whose processes have all exited is ended already.
        // Its failure to end again is therefore ignored.
        TerminateJobObject(_handle, ExitCodeOfKilledProcesses);
    }

    public void Dispose()
    {
        if (_handle != IntPtr.Zero)
        {
            CloseHandle(_handle);
        }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateJobObjectW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr CreateJobObject(IntPtr attributes, string? name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateJobObject(IntPtr job, uint exitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);
}
