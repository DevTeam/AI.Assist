using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The error stream of the server, recorded instead of written. A test that opens and drops sessions
/// asserts on what the server says about them, and the console of a test runner is not a place for it.
/// </summary>
public sealed class RecordingStdErr : IStdErr
{
    private readonly System.Collections.Generic.List<string> _lines = new();

    public System.Collections.Generic.IReadOnlyList<string> Lines => _lines;

    public void Write(string text) => _lines.Add(text);
}
