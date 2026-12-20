namespace AI.Assist.Build.Core;

/// <summary>Values that describe how the build runs. A command line flag or an environment variable wins.</summary>
class Settings
{
    public string Configuration => "Release";

    /// <summary>
    /// The version stamped into the packages. CI sets it from a version tag; a local build leaves it
    /// empty, so the repository version in Directory.Build.props applies.
    /// </summary>
    public string Version => Environment.GetEnvironmentVariable("AI_ASSIST_VERSION") ?? string.Empty;

    public bool Tests => true;

    /// <summary>
    /// The framework of the command line that this repository runs itself. The tool targets several
    /// frameworks, so <c>dotnet run</c> cannot pick one on its own: a step that starts the command line
    /// names the framework the repository builds for, and the matrix of CI restricts the list of the
    /// tool through <c>ToolTargetFrameworks</c> instead.
    /// </summary>
    public string ToolFramework => "net11.0";

    /// <summary>
    /// The version reaches the artifacts as MSBuild properties: the packages take the package version,
    /// the map takes the generator version, because a stale map of another generator is rebuilt.
    /// </summary>
    public string[] VersionProperties()
    {
        if (Version.Length == 0)
        {
            return Array.Empty<string>();
        }

        return new[]
        {
            "-p:Version=" + Version,
            "-p:AI_AssistGeneratorVersion=" + Version
        };
    }
}
