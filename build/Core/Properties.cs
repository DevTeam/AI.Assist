namespace AI.Assist.Build.Core;

/// <summary>Named values passed to the build as <c>-p:name=value</c>, kept out of a target.</summary>
class Properties
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    public string this[string name] =>
        _values.TryGetValue(name, out var value) ? value : string.Empty;

    public void ReadFrom(IEnumerable<string> arguments)
    {
        foreach (var argument in arguments)
        {
            if (!argument.StartsWith("-p:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var body = argument.Substring(3);
            var separator = body.IndexOf("=", StringComparison.Ordinal);
            if (separator <= 0)
            {
                continue;
            }

            _values[body.Substring(0, separator)] = body.Substring(separator + 1);
        }
    }
}
