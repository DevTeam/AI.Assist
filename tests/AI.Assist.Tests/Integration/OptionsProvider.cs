using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AI.Assist.Tests.Integration;

/// <summary>Supplies the MSBuild properties the way a design-time build does.</summary>
internal sealed class OptionsProvider : AnalyzerConfigOptionsProvider
{
    private readonly Options _global;

    public OptionsProvider(IReadOnlyDictionary<string, string> properties)
    {
        Properties = properties;
        _global = new Options(properties);
    }

    public IReadOnlyDictionary<string, string> Properties { get; }

    public override AnalyzerConfigOptions GlobalOptions => _global;

    public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _global;

    public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _global;

    private sealed class Options : AnalyzerConfigOptions
    {
        private readonly IReadOnlyDictionary<string, string> _properties;

        public Options(IReadOnlyDictionary<string, string> properties)
        {
            _properties = properties;
        }

        public override bool TryGetValue(string key, out string value)
        {
            if (key.StartsWith("build_property.", StringComparison.Ordinal))
            {
                return _properties.TryGetValue(key.Substring("build_property.".Length), out value!);
            }

            value = string.Empty;
            return false;
        }
    }
}
