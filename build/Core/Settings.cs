namespace AI.Assist.Build.Core;

/// <summary>Values that describe how the build runs. A command line flag or an environment variable wins.</summary>
class Settings
{
    public string Configuration => "Release";

    public string Version =>
        Environment.GetEnvironmentVariable("AI_ASSIST_VERSION") ?? "1.0.0";

    public bool Tests => true;
}
