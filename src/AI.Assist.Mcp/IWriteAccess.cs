using System;

namespace AI.Assist.Mcp;

/// <summary>
/// Whether this server may change a file of the repository.
/// </summary>
/// <remarks>
/// The server is read-only unless the person who started it said otherwise on the command line. The
/// decision is a value of the run and not a setting of the tool: a client cannot talk its way into
/// writing, and an answer that cannot write says which flag would allow it instead of failing silently.
/// </remarks>
public interface IWriteAccess
{
    /// <summary>True when <c>--allow-writes</c> was given to the command that started this server.</summary>
    bool Allowed { get; }
}

/// <summary>The answer of the run: writes are allowed or they are not.</summary>
public sealed class WriteAccess : IWriteAccess
{
    public WriteAccess(bool allowWrites)
    {
        Allowed = allowWrites;
    }

    public bool Allowed { get; }
}
