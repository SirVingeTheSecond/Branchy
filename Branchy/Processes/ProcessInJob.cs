using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Branchy.Processes;

// Every process that a process in a job starts joins the same job.
// Process.Start cannot start a process in a job.
// A process that git starts before git is added to a job stays outside it and survives a cancellation.
// Closing the job without ending it leaves the processes running.
public class ProcessInJob : IDisposable
{
    private const uint ExitCodeOfKilledProcesses = 1;

    private static readonly Encoding Utf8WithoutByteOrderMark = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly nint _job;
    private readonly AnonymousPipeServerStream _input = new(PipeDirection.Out, HandleInheritability.Inheritable);
    private readonly AnonymousPipeServerStream _output = new(PipeDirection.In, HandleInheritability.Inheritable);
    private readonly AnonymousPipeServerStream _error = new(PipeDirection.In, HandleInheritability.Inheritable);
    private readonly ProcessWaitHandle _process;

    public ProcessInJob(string fileName, IReadOnlyList<string> arguments, string workingDirectory, IDictionary<string, string?> environment)
    {
        // Without AutoFlush closing the writer sends the rest and blocks the caller until the process reads it.
        StandardInput = new StreamWriter(_input, Utf8WithoutByteOrderMark) { AutoFlush = true };
        StandardOutput = new StreamReader(_output, Encoding.UTF8);
        StandardError = new StreamReader(_error, Encoding.UTF8);
        _job = Kernel32.CreateJobObject(0, null);
        try
        {
            ThrowIfFailed(_job != 0);
            nint[] pipes = [_input.ClientSafePipeHandle.DangerousGetHandle(), _output.ClientSafePipeHandle.DangerousGetHandle(), _error.ClientSafePipeHandle.DangerousGetHandle()];
            _process = new ProcessWaitHandle(Start(fileName, arguments, workingDirectory, EnvironmentBlockOf(environment), pipes));
        }
        catch
        {
            DisposePipesAndJob();
            throw;
        }
        finally
        {
            // The pipes end only when no copy of the ends of the process is open.
            _input.DisposeLocalCopyOfClientHandle();
            _output.DisposeLocalCopyOfClientHandle();
            _error.DisposeLocalCopyOfClientHandle();
        }
    }

    public StreamWriter StandardInput { get; }

    public StreamReader StandardOutput { get; }

    public StreamReader StandardError { get; }

    public async Task<int> WaitForExitAsync(CancellationToken cancellationToken)
    {
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var wait = ThreadPool.RegisterWaitForSingleObject(_process, (_, _) => exited.TrySetResult(), null, Timeout.Infinite, executeOnlyOnce: true);
        try
        {
            await exited.Task.WaitAsync(cancellationToken);
        }
        finally
        {
            wait.Unregister(null);
        }

        ThrowIfFailed(Kernel32.GetExitCodeProcess(_process.SafeWaitHandle.DangerousGetHandle(), out var exitCode));
        return exitCode;
    }

    // A job whose processes have all exited is ended already.
    // Its failure to end again is therefore ignored.
    public void Kill() => Kernel32.TerminateJobObject(_job, ExitCodeOfKilledProcesses);

    public void Dispose()
    {
        _process.Dispose();
        DisposePipesAndJob();
    }

    private void DisposePipesAndJob()
    {
        _input.Dispose();
        _output.Dispose();
        _error.Dispose();
        if (_job != 0)
        {
            Kernel32.CloseHandle(_job);
        }
    }

    // The handle list keeps the process from inheriting the pipes of another process that starts at the same time.
    private unsafe nint Start(string fileName, IReadOnlyList<string> arguments, string workingDirectory, string environment, nint[] pipes)
    {
        const int AttributeCount = 2;
        nint size = 0;
        Kernel32.InitializeProcThreadAttributeList(0, AttributeCount, 0, ref size);
        var attributes = Marshal.AllocHGlobal(size);
        try
        {
            ThrowIfFailed(Kernel32.InitializeProcThreadAttributeList(attributes, AttributeCount, 0, ref size));
            try
            {
                var job = _job;
                fixed (nint* pipeList = pipes)
                {
                    ThrowIfFailed(Kernel32.UpdateProcThreadAttribute(attributes, 0, Kernel32.JobListAttribute, (nint)(&job), sizeof(nint), 0, 0));
                    ThrowIfFailed(Kernel32.UpdateProcThreadAttribute(attributes, 0, Kernel32.HandleListAttribute, (nint)pipeList, pipes.Length * sizeof(nint), 0, 0));
                    var startupInfo = new Kernel32.StartupInfo
                    {
                        Size = sizeof(Kernel32.StartupInfo),
                        Flags = Kernel32.UseStandardHandles,
                        StandardInput = pipes[0],
                        StandardOutput = pipes[1],
                        StandardError = pipes[2],
                        Attributes = attributes
                    };
                    const uint Flags = Kernel32.CreateNoWindow | Kernel32.CreateUnicodeEnvironment | Kernel32.ExtendedStartupInfoPresent;
                    var commandLine = (CommandLine.Of(fileName, arguments) + '\0').ToCharArray();
                    if (!Kernel32.CreateProcess(null, commandLine, 0, 0, true, Flags, environment, workingDirectory, startupInfo, out var started))
                    {
                        var error = Marshal.GetLastPInvokeError();
                        throw new Win32Exception(error, $"Could not start {fileName} in {workingDirectory}. {Marshal.GetPInvokeErrorMessage(error)}");
                    }

                    Kernel32.CloseHandle(started.Thread);
                    return started.Process;
                }
            }
            finally
            {
                Kernel32.DeleteProcThreadAttributeList(attributes);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(attributes);
        }
    }

    private static string EnvironmentBlockOf(IDictionary<string, string?> environment) =>
        string.Concat(environment.OrderBy(variable => variable.Key, StringComparer.OrdinalIgnoreCase).Select(variable => $"{variable.Key}={variable.Value}\0")) + '\0';

    private static void ThrowIfFailed(bool succeeded)
    {
        if (!succeeded)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    private class ProcessWaitHandle : WaitHandle
    {
        public ProcessWaitHandle(nint process)
        {
            SafeWaitHandle = new SafeWaitHandle(process, ownsHandle: true);
        }
    }
}
