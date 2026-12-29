using System.Text;
using System.Text.Json;

namespace AI.Assist.Tests;

/// <summary>
/// Checks the workflow that gates the repository: the snapshot in <c>.ai/</c> is tracked, so a check
/// that never verifies it lets a stale snapshot into the history, and a tool that is an MSBuild task,
/// a command line and an MCP server for .NET developers has to be tested on Windows too. The file is
/// read as YAML without an external package, because a parser in a test would otherwise be a package
/// the product does not use.
/// </summary>
public class WorkflowTests
{
    private readonly RepositoryLocations _locations = new();

    private string Root => _locations.Root;

    private YamlMap Workflow() =>
        Yaml.Parse(File.ReadAllText(Path.Combine(Root, ".github", "workflows", "main.yml")));

    [Fact]
    public void ShouldTestTheSolutionOnWindowsBeforePacking()
    {
        var jobs = JobMap();
        var windows = jobs["check-windows"] as YamlMap;
        windows.ShouldNotBeNull("The workflow has no check-windows job, so the tests never run on Windows.");

        Scalar(windows, "runs-on").ShouldBe("windows-latest");
        Scalar(windows, "timeout-minutes").ShouldBe("25");

        var env = windows["env"] as YamlMap;
        env.ShouldNotBeNull("The check-windows job has no env that restricts the framework to one.");
        Scalar(env, "BaseTargetFramework").ShouldBe("net11.0");
        Scalar(env, "ToolTargetFrameworks").ShouldBe("net11.0");

        var runs = StepRuns(windows);
        runs.ShouldContain(run => run.EndsWith("-- compile", StringComparison.Ordinal),
            "The check-windows job does not build the solution the way the other jobs do.");
        runs.ShouldContain(run => run.EndsWith("-- test", StringComparison.Ordinal),
            "The check-windows job does not run the tests.");
    }

    [Fact]
    public void ShouldWaitForBothTheLinuxAndWindowsChecksBeforePacking()
    {
        var jobs = JobMap();
        var packages = jobs["packages"] as YamlMap;
        packages.ShouldNotBeNull();

        var needs = Strings(packages["needs"]);
        needs.ShouldContain("check");
        needs.ShouldContain("check-windows",
            "The packages job does not wait for check-windows, so a failing Windows check still packs.");
    }

    [Fact]
    public void ShouldVerifyTheSnapshotOnOneFrameworkInTheCheckJob()
    {
        JobMap()["check"].ShouldBeOfType<YamlMap>();
        var check = (YamlMap)JobMap()["check"]!;

        var verify = Steps(check)
            .Select(step => (step, run: Text(step, "run")))
            .SingleOrDefault(pair => pair.run.Contains("-- verify", StringComparison.Ordinal));
        verify.run.ShouldNotBeNull(
            "The check job never runs the verify command, so a stale snapshot in .ai/ passes CI.");

        Scalar(verify.step, "if").ShouldContain("matrix.tool");
        Scalar(verify.step, "if").ShouldContain("net11.0");
    }

    [Fact]
    public void ShouldBuildMcpBundleThroughTheBuildTool()
    {
        var checkRuns = StepRuns(JobMap()["packages"] as YamlMap ?? throw new InvalidOperationException("There is no packages job."));
        var release = Yaml.Parse(File.ReadAllText(Path.Combine(Root, ".github", "workflows", "packages.yml")));
        var releaseJobs = release["jobs"] as YamlMap ?? throw new InvalidOperationException("The release workflow has no jobs mapping.");
        var packRuns = StepRuns((YamlMap)releaseJobs["pack"]!);

        foreach (var runs in new[] { checkRuns, packRuns })
        {
            runs.ShouldContain(
                run => run.EndsWith("-- mcpb", StringComparison.Ordinal),
                "The MCP Bundle must be built and validated through the build target.");
            runs.ShouldNotContain(
                run => run.Contains("Test-McpBundle", StringComparison.Ordinal),
                "The retired PowerShell MCP Bundle script must not be called by CI.");
        }

        var metadata = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "server.json"))).RootElement;
        metadata.GetProperty("name").GetString().ShouldBe("io.github.DevTeam/ai-assist");
        var package = metadata.GetProperty("packages").EnumerateArray().Single();
        package.GetProperty("registryType").GetString().ShouldBe("mcpb");
        package.GetProperty("identifier").GetString().ShouldEndWith(".mcpb");
        package.GetProperty("fileSha256").GetString().ShouldNotBeNullOrWhiteSpace();

        var releaseJob = releaseJobs["mcpb-release"] as YamlMap;
        releaseJob.ShouldNotBeNull("The release workflow has no MCPB release job.");
        Scalar(releaseJob, "if").ShouldContain("inputs.registry_publish");
        var releaseRuns = StepRuns(releaseJob);
        releaseRuns.ShouldContain(run => run.Contains("@(Get-ChildItem", StringComparison.Ordinal)
            && run.Contains("-Recurse", StringComparison.Ordinal)
            && run.Contains("-Force", StringComparison.Ordinal),
            "MCP Bundle artifacts must be found below the hidden download directory and counted as an array.");
        releaseRuns.ShouldContain(run => run.Contains("gh", StringComparison.Ordinal)
            && run.Contains("release", StringComparison.Ordinal));
        releaseRuns.ShouldContain(run => run.Contains("--prerelease", StringComparison.Ordinal));
        releaseRuns.ShouldNotContain(run => run.Contains("mcp-publisher publish", StringComparison.Ordinal));

        var registryJob = releaseJobs["mcp-registry-publish"] as YamlMap;
        registryJob.ShouldNotBeNull("The release workflow has no MCP Registry publish job.");
        Scalar(registryJob, "environment").ShouldBe("mcp-registry-publish");
        Scalar(registryJob, "if").ShouldContain("registry_publish");
        var registryRuns = StepRuns(registryJob);
        registryRuns.ShouldContain(run => run.Contains("mcp-publisher publish", StringComparison.Ordinal));
        var registryEnvironment = registryJob["env"] as YamlMap;
        registryEnvironment.ShouldNotBeNull("The registry publish job has no environment for GH_TOKEN.");
        Text(registryEnvironment, "GH_TOKEN").ShouldBe("${{ github.token }}");
    }

    private YamlMap JobMap()
    {
        var jobs = Workflow()["jobs"] as YamlMap;
        jobs.ShouldNotBeNull("The workflow has no jobs mapping.");
        return jobs;
    }

    private static List<YamlMap> Steps(YamlMap job)
    {
        var steps = job["steps"] as YamlList;
        steps.ShouldNotBeNull("The job has no steps list.");
        var result = new List<YamlMap>();
        foreach (var item in steps.Items)
        {
            item.ShouldBeOfType<YamlMap>();
            result.Add((YamlMap)item);
        }

        return result;
    }

    private static List<string> StepRuns(YamlMap job) =>
        Steps(job).Select(step => Text(step, "run")).Where(run => run.Length > 0).ToList();

    /// <summary>The scalar of a key, or an empty string when the mapping has no such key (a <c>uses</c> step has no <c>run</c>).</summary>
    private static string Text(YamlMap map, string key)
    {
        var value = map[key];
        return value is YamlScalar scalar ? scalar.Text : string.Empty;
    }

    private static string Scalar(YamlMap map, string key)
    {
        var value = map[key];
        value.ShouldNotBeNull("The mapping has no key '" + key + "'.");
        value.ShouldBeOfType<YamlScalar>("The value of '" + key + "' is not a scalar.");
        return ((YamlScalar)value).Text;
    }

    /// <summary>A list of names, written either as a block sequence or as an inline <c>[a, b]</c>.</summary>
    private static List<string> Strings(YamlNode? node)
    {
        node.ShouldNotBeNull();
        if (node is YamlList list)
        {
            return list.Items.Select(item => item is YamlScalar scalar ? scalar.Text : string.Empty).ToList();
        }

        var text = ((YamlScalar)node).Text.Trim();
        if (text.StartsWith("[", StringComparison.Ordinal) && text.EndsWith("]", StringComparison.Ordinal))
        {
            text = text.Substring(1, text.Length - 2);
        }

        return text.Split(',').Select(item => item.Trim().Trim('\'', '"')).Where(item => item.Length > 0).ToList();
    }
}

/// <summary>A value of the workflow YAML: a mapping, a sequence or a scalar.</summary>
public abstract class YamlNode
{
}

public sealed class YamlMap : YamlNode
{
    private readonly Dictionary<string, YamlNode> _entries = new(StringComparer.Ordinal);

    public YamlNode? this[string key] => _entries.TryGetValue(key, out var node) ? node : null;

    public IReadOnlyDictionary<string, YamlNode> Entries => _entries;

    public void Add(string key, YamlNode node) => _entries[key] = node;
}

public sealed class YamlList : YamlNode
{
    private readonly List<YamlNode> _items = new();

    public IReadOnlyList<YamlNode> Items => _items;

    public void Add(YamlNode node) => _items.Add(node);
}

public sealed class YamlScalar : YamlNode
{
    public YamlScalar(string text)
    {
        Text = text;
    }

    public string Text { get; }
}

/// <summary>
/// The subset of YAML a GitHub Actions workflow uses: block mappings and sequences, inline sequences
/// read as one scalar, anchors and aliases, and the literal block scalar of a <c>run</c> script.
/// Comments and blank lines are dropped, which is all the workflow tests read.
/// </summary>
public sealed class Yaml
{
    private readonly List<Line> _lines;
    private int _index;

    private Yaml(IEnumerable<Line> lines)
    {
        _lines = lines.ToList();
    }

    public static YamlMap Parse(string text)
    {
        var lines = new List<Line>();
        foreach (var raw in text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var trimmed = raw.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("#", StringComparison.Ordinal))
            {
                continue;
            }

            var indent = 0;
            while (indent < raw.Length && raw[indent] == ' ')
            {
                indent++;
            }

            lines.Add(new Line(indent, raw.Substring(indent)));
        }

        if (lines.Count == 0)
        {
            throw new InvalidOperationException("The workflow is empty.");
        }

        var parser = new Yaml(lines);
        var node = parser.ParseBlock(lines[0].Indent);
        return node as YamlMap ?? throw new InvalidOperationException("The root of the workflow is not a mapping.");
    }

    private YamlNode ParseBlock(int indent)
    {
        if (_index < _lines.Count && IsListItem(_lines[_index].Content))
        {
            return ParseList(indent);
        }

        return ParseMap(indent, null);
    }

    private YamlList ParseList(int indent)
    {
        var list = new YamlList();
        while (_index < _lines.Count)
        {
            var line = _lines[_index];
            if (line.Indent != indent || !IsListItem(line.Content))
            {
                break;
            }

            var rest = line.Content.Length > 1 ? line.Content.Substring(1).TrimStart() : string.Empty;
            _index++;
            if (rest.Length == 0)
            {
                list.Add(_index < _lines.Count && _lines[_index].Indent > indent
                    ? ParseBlock(_lines[_index].Indent)
                    : new YamlScalar(string.Empty));
            }
            else if (IsBlockScalar(rest))
            {
                list.Add(new YamlScalar(ParseBlockScalar(indent)));
            }
            else if (TrySplitKey(rest, out _, out _))
            {
                list.Add(ParseMap(indent + 2, rest));
            }
            else
            {
                list.Add(new YamlScalar(Clean(rest)));
            }
        }

        return list;
    }

    private YamlMap ParseMap(int indent, string? firstContent)
    {
        var map = new YamlMap();
        string? pending = firstContent;
        while (true)
        {
            string content;
            if (pending != null)
            {
                content = pending;
                pending = null;
            }
            else
            {
                if (_index >= _lines.Count)
                {
                    break;
                }

                var line = _lines[_index];
                if (line.Indent != indent || IsListItem(line.Content))
                {
                    break;
                }

                _index++;
                content = line.Content;
            }

            if (!TrySplitKey(content, out var key, out var rest))
            {
                continue;
            }

            YamlNode value;
            if (rest.Length == 0 || rest.StartsWith("&", StringComparison.Ordinal))
            {
                // A key with children, or an anchor that names the children that follow.
                value = _index < _lines.Count && _lines[_index].Indent > indent
                    ? ParseBlock(_lines[_index].Indent)
                    : new YamlScalar(string.Empty);
            }
            else if (IsBlockScalar(rest))
            {
                value = new YamlScalar(ParseBlockScalar(indent));
            }
            else
            {
                value = new YamlScalar(Clean(rest));
            }

            map.Add(key, value);
        }

        return map;
    }

    private string ParseBlockScalar(int indent)
    {
        var builder = new StringBuilder();
        while (_index < _lines.Count && _lines[_index].Indent > indent)
        {
            if (builder.Length > 0)
            {
                builder.Append('\n');
            }

            builder.Append(_lines[_index].Content);
            _index++;
        }

        return builder.ToString();
    }

    private static bool IsListItem(string content) =>
        content == "-" || content.StartsWith("- ", StringComparison.Ordinal);

    private static bool IsBlockScalar(string rest) =>
        rest == "|" || rest == ">" || rest == "|-" || rest == ">-" || rest == "|+" || rest == ">+";

    /// <summary>Splits <c>key: value</c> at the first colon that is followed by a space or ends the text.</summary>
    private static bool TrySplitKey(string content, out string key, out string rest)
    {
        for (var i = 0; i < content.Length; i++)
        {
            if (content[i] != ':' || (i + 1 < content.Length && content[i + 1] != ' '))
            {
                continue;
            }

            key = Clean(content.Substring(0, i));
            rest = i + 1 < content.Length ? content.Substring(i + 1).Trim() : string.Empty;
            return true;
        }

        key = string.Empty;
        rest = string.Empty;
        return false;
    }

    /// <summary>Strips quotes, an alias or an inline comment from a scalar.</summary>
    private static string Clean(string text)
    {
        var value = text.Trim();
        if (value.Length >= 2 && ((value[0] == '\'' && value[value.Length - 1] == '\'') || (value[0] == '"' && value[value.Length - 1] == '"')))
        {
            return value.Substring(1, value.Length - 2);
        }

        var comment = value.IndexOf(" #", StringComparison.Ordinal);
        if (comment >= 0)
        {
            value = value.Substring(0, comment).Trim();
        }

        return value;
    }

    private readonly record struct Line(int Indent, string Content);
}
