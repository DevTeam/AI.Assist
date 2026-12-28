using System;
using System.Collections.Generic;

namespace AI.Assist.Mcp;

/// <summary>
/// One change of a plan: the text a range of a file holds now and the text it should hold after.
/// The range is carried as an offset and a length, because that is what applying it needs, and as a
/// span a reader can open.
/// </summary>
public sealed class PlannedEdit
{
    /// <summary>The file relative to the root of the session, with forward slashes.</summary>
    public string File { get; init; } = string.Empty;

    /// <summary>The offset of the range in the file, as the session compiled it.</summary>
    public int Start { get; init; }

    public int Length { get; init; }

    /// <summary>The text of the range when the plan was made, which is what applying it verifies.</summary>
    public string Before { get; init; } = string.Empty;

    public string After { get; init; } = string.Empty;

    /// <summary>1-based <c>line:column-line:column</c> of the range.</summary>
    public string Span { get; init; } = string.Empty;
}

/// <summary>A change that was previewed and can be applied by its identifier.</summary>
public sealed class ChangePlan
{
    public int? Generation { get; init; }

    public string PlanId { get; init; } = string.Empty;

    /// <summary>The declaration a rename is about, or the file a format is about.</summary>
    public string Id { get; init; } = string.Empty;

    public string Old { get; init; } = string.Empty;

    public string New { get; init; } = string.Empty;

    public List<PlannedEdit> Edits { get; } = new List<PlannedEdit>();

    /// <summary>
    /// The state of every file the plan touches, taken when the plan was made. Applying compares these
    /// with the files as they are: a file that changed makes the offsets of the plan meaningless, and
    /// the ranges alone would not notice a change that kept their text intact.
    /// </summary>
    public Dictionary<string, FileStamp> Stamps { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>
/// The plans this session holds. A plan is kept so that applying one applies exactly what was
/// previewed: a caller cannot describe a change to <c>apply_change</c> that it never saw.
/// </summary>
public interface IChangePlans
{
    void Add(ChangePlan plan);

    ChangePlan? Find(string planId);

    bool Used(string planId);
    bool Evicted(string planId);

    /// <summary>
    /// Drops a plan that was applied, so a second call with the same id cannot write the same edits
    /// again: applying an applied plan twice is not a harmless repetition.
    /// </summary>
    void Remove(string planId);

    /// <summary>How many plans the store holds, which is what a caller sees of its bound.</summary>
    int Count { get; }
}

/// <summary>
/// A bounded store of plans. The bound matters: a long session of previews must not grow without end,
/// and a plan that fell out of the store is reported as unknown rather than applied from memory.
/// </summary>
public sealed class ChangePlans : IChangePlans
{
    private const int Capacity = 32;

    private readonly object _gate = new();
    private readonly List<ChangePlan> _plans = new();

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _plans.Count;
            }
        }
    }

    public void Add(ChangePlan plan)
    {
        lock (_gate)
        {
            _plans.Add(plan);
            if (_plans.Count > Capacity)
            {
                _evicted.Enqueue(_plans[0].PlanId);
                if (_evicted.Count > Capacity) _evicted.Dequeue();
                _plans.RemoveAt(0);
            }
        }
    }

    public ChangePlan? Find(string planId)
    {
        if (string.IsNullOrEmpty(planId))
        {
            return null;
        }

        lock (_gate)
        {
            foreach (var plan in _plans)
            {
                if (string.Equals(plan.PlanId, planId, StringComparison.Ordinal))
                {
                    return plan;
                }
            }
        }

        return null;
    }

    private readonly Queue<string> _evicted = new();

    public bool Evicted(string planId)
    {
        lock (_gate) return _evicted.Contains(planId);
    }

    private readonly Queue<string> _used = new();

    public bool Used(string planId)
    {
        lock (_gate) return _used.Contains(planId);
    }

    public void Remove(string planId)
    {
        lock (_gate)
        {
            for (var i = 0; i < _plans.Count; i++)
            {
                if (string.Equals(_plans[i].PlanId, planId, StringComparison.Ordinal))
                {
                    _used.Enqueue(planId);
                    if (_used.Count > Capacity) _used.Dequeue();
                    _plans.RemoveAt(i);
                    return;
                }
            }
        }
    }
}
