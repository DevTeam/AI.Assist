using System.Text.RegularExpressions;

namespace AI.Assist.Tests;

/// <summary>
/// Checks that the steps of the console build name the packages of the tool the way a feed and a
/// consumer do. The local tool step passed the command name <c>ai-assist</c> to
/// <c>dotnet tool update</c>, and a feed resolves a package id: the step failed on every run while
/// the README listed it as a working command.
/// </summary>
public class BuildTargetsTests
{
    private readonly RepositoryLocations _locations = new();

    private string Root => _locations.Root;

    [Fact]
    public void ShouldInstallTheLocalToolByItsPackageId()
    {
        var project = File.ReadAllText(Path.Combine(Root, "src", "AI.Assist.Cli", "AI.Assist.Cli.csproj"));
        var packageId = Resolve(Value(project, "PackageId"));
        var commandName = Value(project, "ToolCommandName");
        var source = File.ReadAllText(Path.Combine(Root, "build", "Core", "Targets", "BuildTargets.cs"));

        // The two names differ on purpose: the package is installed by its id, the command it gives
        // a user is the shorter one. A test that only checked one of them would not see a mix-up.
        packageId.ShouldBe("AI.Assist.Cli");
        commandName.ShouldBe("ai-assist");
        Value(project, "PackAsTool").ToLowerInvariant().ShouldBe("true");

        var match = Regex.Match(source, "\"update\",\\s*\"(?<name>[^\"]+)\"");
        match.Success.ShouldBeTrue("The tool step of the build no longer calls dotnet tool update with a package argument.");
        var name = match.Groups["name"].Value;

        name.ShouldBe(packageId);
        name.ShouldNotBe(commandName);
    }

    private static string Value(string project, string name)
    {
        var match = Regex.Match(project, "<" + name + ">(?<value>[^<]*)</" + name + ">");
        match.Success.ShouldBeTrue("The project declares no " + name + ".");
        return match.Groups["value"].Value.Trim();
    }

    /// <summary>Substitutes the properties of the repository the project refers to, as MSBuild does.</summary>
    private string Resolve(string value)
    {
        var props = File.ReadAllText(Path.Combine(Root, "Directory.Build.props"));
        var result = value;
        for (var pass = 0; pass < 8; pass++)
        {
            var match = Regex.Match(result, @"\$\((?<name>[A-Za-z_][A-Za-z0-9_]*)\)");
            if (!match.Success)
            {
                break;
            }

            var name = match.Groups["name"].Value;
            var declared = Regex.Match(props, "<" + name + "(?:\\s[^>]*)?>(?<value>[^<]*)</" + name + ">");
            if (!declared.Success)
            {
                break;
            }

            result = result.Replace(match.Value, declared.Groups["value"].Value.Trim(), StringComparison.Ordinal);
        }

        return result;
    }
}
