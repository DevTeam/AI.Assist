using System;

namespace AI.Assist.Mcp;

/// <summary>
/// How large an answer of this session may be, in characters of its text.
/// </summary>
/// <remarks>
/// A record limit is not an answer limit: fifty diagnostics of a long line and fifty names of a type are
/// the same count and nothing like the same cost, and a client pays for the characters. The budget is a
/// second bound beside the count, and the answer that hit it says so through the same cursor that
/// continues a cut list — a caller narrows the query or continues, and never receives a page it cannot
/// read.
/// </remarks>
public interface IResponseBudget
{
    /// <summary>The upper bound of the records of one answer, in characters.</summary>
    int Characters { get; }

    /// <summary>
    /// How many of <paramref name="records"/> fit into the budget, from the first one, measuring each of
    /// them with <paramref name="measure"/>. The first record always fits: an answer that held nothing
    /// because its one record was long would have no way to say what its text is.
    /// </summary>
    int Fit<T>(System.Collections.Generic.IReadOnlyList<T> records, Func<T, int> measure);
}

/// <summary>The budget of one run, as the command line decided it.</summary>
public sealed class ResponseBudget : IResponseBudget
{
    /// <summary>
    /// What an answer may spend when the command line names no budget. It is below the one of the map,
    /// because an answer travels into a conversation that has to read it and the map does not.
    /// </summary>
    public const int Default = 12000;

    /// <summary>
    /// The smallest budget the command accepts. Below it no answer could carry a useful page, and a
    /// budget of one character per page would cost a caller more calls than the query it narrows.
    /// </summary>
    public const int Minimum = 1000;

    public ResponseBudget(int characters)
    {
        Characters = characters < Minimum ? Default : characters;
    }

    public int Characters { get; }

    public int Fit<T>(System.Collections.Generic.IReadOnlyList<T> records, Func<T, int> measure)
    {
        var used = 0;
        for (var i = 0; i < records.Count; i++)
        {
            used += measure(records[i]);
            if (used > Characters && i > 0)
            {
                return i;
            }
        }

        return records.Count;
    }
}
