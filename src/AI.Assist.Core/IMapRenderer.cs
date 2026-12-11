using System.Collections.Generic;

namespace AI.Assist.Core;

/// <summary>
/// Renders <c>MAP.md</c>: the one file an agent reads before it searches sources. The budget is a
/// hard limit, so a large solution loses detail in a declared way instead of overflowing a prompt.
/// The budget is a parameter rather than a constructor value: it belongs to the command that was
/// asked for, not to the service that renders, and a composition never has to bind a bare number.
/// </summary>
public interface IMapRenderer
{
    RenderResult Render(SolutionMap map, int budget);
}

/// <summary>What the renderer wrote and how much of the map it could name.</summary>
public sealed class RenderResult
{
    public RenderResult(string text, int entries, bool truncated)
    {
        Text = text;
        Entries = entries;
        Truncated = truncated;
    }

    public string Text { get; }

    public int Entries { get; }

    public bool Truncated { get; }
}
