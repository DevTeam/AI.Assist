namespace AI.Assist.Tests;

/// <summary>
/// The executable of the command line built with the tests. Windows names it with the .exe suffix; a
/// Unix build has no suffix, because the executable bit on the file is what marks it as a program.
/// </summary>
public static class CliExecutable
{
    public static string File { get; } = System.IO.Path.Combine(
        AppContext.BaseDirectory,
        OperatingSystem.IsWindows() ? "AI.Assist.Cli.exe" : "AI.Assist.Cli");
}
