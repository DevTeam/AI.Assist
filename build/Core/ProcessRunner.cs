namespace AI.Assist.Build.Core;

/// <summary>Runs an external program and returns its exit code and output, without a shell.</summary>
class ProcessRunner
{
    public ProcessResult Run(string executable, IEnumerable<string> arguments, string workingDirectory)
    {
        var startInfo = new System.Diagnostics.ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = System.Diagnostics.Process.Start(startInfo)
                            ?? throw new InvalidOperationException("Could not start " + executable);

        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return new ProcessResult(process.ExitCode, output, error);
    }

    /// <summary>
    /// Runs a program that a person watches, such as a watcher: its output is not captured, so the
    /// console keeps the colours and Ctrl+C reaches the child. Returns a task that completes with the
    /// exit code of the program.
    /// </summary>
    public Task<int> RunInteractive(string executable, IEnumerable<string> arguments, string workingDirectory)
    {
        var startInfo = new System.Diagnostics.ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = System.Diagnostics.Process.Start(startInfo)
                            ?? throw new InvalidOperationException("Could not start " + executable);

        process.WaitForExit();
        return Task.FromResult(process.ExitCode);
    }
}

readonly struct ProcessResult
{
    public ProcessResult(int exitCode, string output, string error)
    {
        ExitCode = exitCode;
        Output = output;
        Error = error;
    }

    public int ExitCode { get; }

    public string Output { get; }

    public string Error { get; }

    public void EnsureSuccess(string what)
    {
        if (ExitCode == 0)
        {
            return;
        }

        throw new InvalidOperationException(what + " failed with exit code " + ExitCode + ":\n" + Error);
    }
}
