using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace AI.Assist.Build.Core.Targets;

/// <summary>
/// Generates <c>README.md</c> from <c>readme/*Template.md</c> and <c>Templates/Readme.cshtml</c>, the
/// way the rest of this repository generates everything it can: the prose a person writes is a
/// template, and every list that has to agree with the code is read from the code.
///
/// <para>
/// The commands of <c>ai-assist</c> come from the switch and the usage text of <c>CommandLine.cs</c>,
/// the steps of this build from the commands the targets register while the composition is created,
/// and the properties of the map from <c>AI.Assist.targets</c>, where their defaults are declared. A
/// command, a step or a property that is added, renamed or removed therefore changes the README of
/// the next <c>readme</c> run, and no template is the only place that remembers a name.
/// </para>
///
/// <para>
/// A template asks for a generated list with a marker of its own, so it chooses the place and the
/// sentence around it: <c>&lt;!-- ai-assist:commands --&gt;</c>, <c>:properties</c> or
/// <c>:build-steps</c>. A marker that no list answers, and a list that no marker asks for, both stop
/// the target instead of producing a README with a hole in it.
/// </para>
/// </summary>
class ReadmeTarget(
    Commands commands,
    Env env,
    RootCommand rootCommand,
    RazorTemplateEngine templateEngine)
    : IInitializable, ITarget<int>
{
    private const string ReadmeDirectoryName = "readme";
    private const string TemplateSuffix = "Template.md";
    private const string MarkerPrefix = "<!-- ai-assist:";

    /// <summary>
    /// The sections of the README in order. Each one is a template file of its own, so two people edit
    /// two parts of one document without meeting in the same file.
    /// </summary>
    private static readonly string[] Sections =
    [
        "QuickStart",
        "Packages",
        "Ways",
        "Task",
        "Generator",
        "Cli",
        "Mcp",
        "BuildOutput",
        "Properties",
        "Facts",
        "Demo",
        "Evidence",
        "Determinism",
        "Layout",
        "BuildAndPackages",
        "Footer"
    ];

    /// <summary>
    /// What a property means in the words of this README. The names and the defaults are read from the
    /// targets file; this map answers only "what does it do", so a property that is added there
    /// without a note stops the target instead of appearing in the table with an empty cell.
    /// </summary>
    private static readonly Dictionary<string, string> PropertyNotes = new(StringComparer.Ordinal)
    {
        ["AI_AssistEnabled"] = "turns the map off for one project",
        ["AI_AssistProjectRole"] = "_src_, _test_, _docs_ or _other_; a test project gets compact cards, no reverse edges and no type listing in `MAP.md`",
        ["AI_AssistRepositoryRoot"] = "the directory every path in the map is relative to; set it once in a repository to get one coordinate system for all projects",
        ["AI_AssistWorkDirectory"] = "where the map of this project lands",
        ["AI_AssistFactsPath"] = "where a container generator writes the facts of its compositions; also visible to every analyzer as `build_property.ai_assistfactspath`, set whenever the map is on",
        ["AI_AssistPublishOnBuild"] = "also refresh `.ai/` after a build, so a directory shared with an IDE always holds the snapshot of the code as it is now",
        ["AI_AssistContinueOnError"] = "a broken map never breaks the build",
        ["AI_AssistRevision"] = "value stored in `revision`, normally set by CI"
    };

    /// <summary>
    /// Properties of <c>AI.Assist.targets</c> that a person never sets: they carry what one target of
    /// the build computed for the task or the generator. They stay out of the README, and naming one
    /// here is the decision a new internal property needs before it is either documented or ignored.
    /// </summary>
    private static readonly HashSet<string> InternalProperties = new(StringComparer.Ordinal)
    {
        "AI_AssistConfigurationFile",
        "AI_AssistConfigurationFiles",
        "AI_AssistDesignTime",
        "AI_AssistFramework",
        "AI_AssistGeneratorAssembly",
        "AI_AssistGeneratorVersion",
        "AI_AssistIntermediateDirectory",
        "AI_AssistManifestPath",
        "AI_AssistProjectPath",
        "AI_AssistProjectReferences",
        "AI_AssistRepositoryLayout",
        "AI_AssistTasksAssembly",
        "AI_AssistUpToDate"
    };

    public Task InitializeAsync(CancellationToken cancellationToken) =>
        commands.RegisterAsync(this, "readme", "Generate README.md from readme/*Template.md", "r");

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var solutionDirectory = env.GetPath(PathType.SolutionDirectory);
        var readmeDirectory = Path.Combine(solutionDirectory, ReadmeDirectoryName);

        var tables = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["commands"] = CommandsTable(ReadCommands()),
            ["packages"] = PackagesTable(ReadPackages()),
            ["tools"] = ToolsTable(ReadTools()),
            ["properties"] = PropertiesTable(ReadProperties()),
            ["build-steps"] = BuildStepsBlock(ReadBuildSteps())
        };

        var sections = new List<ReadmeSection>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in Sections)
        {
            sections.Add(new ReadmeSection(Fill(
                await ReadTemplateAsync(readmeDirectory, name + TemplateSuffix, cancellationToken),
                tables,
                name,
                used)));
        }

        foreach (var name in tables.Keys)
        {
            if (!used.Contains(name))
            {
                throw new InvalidOperationException(
                    "No template of readme/ asks for the generated list '" + name + "'. Add the marker "
                    + MarkerPrefix + name + " --> to the section that needs it.");
            }
        }

        var model = new ReadmeModel(
            await ReadTemplateAsync(readmeDirectory, "HeaderTemplate.md", cancellationToken),
            await ReadTemplateAsync(readmeDirectory, "IntroductionTemplate.md", cancellationToken),
            sections);

        var readme = (await templateEngine.RenderAsync("/Templates/Readme.cshtml", model, cancellationToken)).TrimEnd() + "\n";
        await WriteAsync(Path.Combine(solutionDirectory, "README.md"), readme, cancellationToken);
        return 0;
    }

    /// <summary>Replaces every marker of one section with the list it names.</summary>
    private static string Fill(
        string text,
        IReadOnlyDictionary<string, string> tables,
        string section,
        HashSet<string> used)
    {
        var result = text;
        var start = result.IndexOf(MarkerPrefix, StringComparison.Ordinal);
        while (start >= 0)
        {
            var end = result.IndexOf("-->", start, StringComparison.Ordinal);
            if (end < 0)
            {
                throw new InvalidOperationException(
                    "The marker in readme/" + section + TemplateSuffix + " is not closed with -->.");
            }

            var name = result.Substring(start + MarkerPrefix.Length, end - start - MarkerPrefix.Length).Trim();
            string table;
            if (!tables.TryGetValue(name, out table!))
            {
                throw new InvalidOperationException(
                    "readme/" + section + TemplateSuffix + " asks for an unknown generated list '" + name
                    + "'. Known lists: " + string.Join(", ", tables.Keys) + ".");
            }

            result = result.Remove(start, end + "-->".Length - start).Insert(start, table);
            used.Add(name);
            start = result.IndexOf(MarkerPrefix, start + table.Length, StringComparison.Ordinal);
        }

        return result;
    }

    /// <summary>
    /// The commands of <c>ai-assist</c> as the tool itself describes them: the switch decides which
    /// commands exist, and the usage text supplies the wording. A command of the switch without a
    /// usage line, or a usage line without a command, stops the target: the README would otherwise
    /// claim a command that does not run or hide one that does.
    /// </summary>
    private IReadOnlyList<ReadmeCommand> ReadCommands()
    {
        var path = Path.Combine(env.GetPath(PathType.SourceDirectory), "AI.Assist.Cli", "CommandLine.cs");
        var source = File.ReadAllText(path);

        var usage = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in UsageLines(source))
        {
            var match = Regex.Match(line, @"^  (?<name>[a-z][a-z-]*)\s{2,}(?<description>\S.*?)\s*$");
            if (match.Success)
            {
                usage[match.Groups["name"].Value] = match.Groups["description"].Value;
            }
        }

        var found = new List<ReadmeCommand>();
        // A command is a case of the switch, or a branch named by an early check before it, as mcp
        // is: both spell out the name the usage text answers.
        foreach (Match match in Regex.Matches(source, "(?:case |if \\(command == )\"(?<name>[a-z][a-z-]*)\"(?::|\\))"))
        {
            var name = match.Groups["name"].Value;
            string description;
            if (!usage.TryGetValue(name, out description!) || found.Any(command => command.Name == name))
            {
                continue;
            }

            found.Add(new ReadmeCommand(name, description));
        }

        if (found.Count != usage.Count)
        {
            throw new InvalidOperationException(
                "The usage text of ai-assist and its switch disagree in " + path
                + ". Every command has to be one of both.");
        }

        return found.OrderBy(command => command.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The lines of the usage constant of the tool. They are read as text rather than by a regular
    /// expression over the whole file, because the last line carries no trailing <c>\n</c> escape and
    /// a pattern that expected one would silently hide the last command from the README.
    /// </summary>
    private static IEnumerable<string> UsageLines(string source)
    {
        const string start = "private const string Usage =";
        var index = source.IndexOf(start, StringComparison.Ordinal);
        if (index < 0)
        {
            yield break;
        }

        var end = source.IndexOf(";", index, StringComparison.Ordinal);
        var block = end < 0 ? source.Substring(index) : source.Substring(index, end - index);
        foreach (var raw in block.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith("\"", StringComparison.Ordinal))
            {
                continue;
            }
            yield return line.TrimStart('\"').TrimEnd('+', ' ', '\"').Replace("\\n", string.Empty, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The properties of the map as <c>AI.Assist.targets</c> declares them: the name and the default
    /// come from the file, the meaning from <see cref="PropertyNotes"/>.
    /// </summary>
    private IReadOnlyList<ReadmeProperty> ReadProperties()
    {
        var path = Path.Combine(env.GetPath(PathType.SourceDirectory), "AI.Assist.Tasks", "build", "AI.Assist.targets");
        var source = File.ReadAllText(path);
        var document = XDocument.Parse(source);

        // A property is either declared with a default or only consumed by a target. Both forms set
        // the map, so the table names both; the default of a consumed one is "unset".
        var declared = document
            .Descendants()
            .Where(element => element.Name.LocalName.StartsWith("AI_Assist", StringComparison.Ordinal) && !element.HasElements)
            .GroupBy(element => element.Name.LocalName, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => (XElement?)group.First(), StringComparer.Ordinal);

        var names = new SortedSet<string>(declared.Keys, StringComparer.Ordinal);
        foreach (Match match in Regex.Matches(source, @"\$\((?<name>AI_Assist[A-Za-z]+)\)"))
        {
            names.Add(match.Groups["name"].Value);
        }

        var properties = new List<ReadmeProperty>();
        var missing = new List<string>();
        foreach (var name in names)
        {
            if (InternalProperties.Contains(name))
            {
                continue;
            }

            string note;
            if (!PropertyNotes.TryGetValue(name, out note!))
            {
                missing.Add(name);
                continue;
            }

            XElement? element;
            properties.Add(new ReadmeProperty(
                name,
                declared.TryGetValue(name, out element) && element != null ? DefaultOf(element) : "empty",
                note));
        }

        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                "AI.Assist.targets declares properties the README does not describe: " + string.Join(", ", missing)
                + ". Add them to PropertyNotes in ReadmeTarget.cs.");
        }

        return properties;
    }

    /// <summary>
    /// The steps of this build in the order their targets registered them. Every step of the build is
    /// a command of the root, so a step that is added is one line of the README of the next run and no
    /// step is documented that no longer exists.
    /// </summary>
    private IReadOnlyList<ReadmeBuildStep> ReadBuildSteps()
    {
        var steps = new List<ReadmeBuildStep>();
        foreach (var command in rootCommand.Subcommands.OrderBy(command => command.Name, StringComparer.Ordinal))
        {
            steps.Add(new ReadmeBuildStep(
                command.Name,
                command.Description ?? string.Empty));
        }

        return steps;
    }

    private static string CommandsTable(IReadOnlyList<ReadmeCommand> commands)
    {
        var text = new StringBuilder();
        text.Append("| Command | What it does |\n|---|---|\n");
        foreach (var command in commands)
        {
            text.Append("| `dotnet ai-assist ").Append(command.Name).Append("` | ")
                .Append(Escape(command.Description)).Append(" |\n");
        }

        return text.ToString();
    }

    /// <summary>
    /// The packages this repository publishes, read from the step that packs them: the list of projects
    /// of <c>PackTarget</c> decides what a consumer can install, and the project file of each one supplies
    /// the id, the target framework, the way it is installed and the sentence that describes it.
    /// </summary>
    /// <remarks>
    /// A project that the step packs but that names no <c>PackageId</c>, no <c>TargetFramework</c> or
    /// <c>TargetFrameworks</c> or no <c>Description</c> stops the target: a package with an empty cell
    /// in the README is exactly the row a reader trusts and a release gets wrong. A package that
    /// targets several frameworks lists all of them in one cell.
    /// </remarks>
    private IReadOnlyList<ReadmePackage> ReadPackages()
    {
        var solutionDirectory = env.GetPath(PathType.SolutionDirectory);
        var properties = ReadBuildProperties(solutionDirectory);

        var packages = new List<ReadmePackage>();
        foreach (var project in ReadPackedProjects(solutionDirectory))
        {
            var path = Path.Combine(solutionDirectory, project);
            var document = XDocument.Parse(File.ReadAllText(path));

            var id = Value(document, "PackageId", properties, path);
            var frameworks = OptionalValue(document, "TargetFrameworks");
            if (frameworks.Length == 0)
            {
                frameworks = OptionalValue(document, "TargetFramework");
            }

            frameworks = Resolve(frameworks, properties);
            if (frameworks.Length == 0)
            {
                throw new InvalidOperationException(
                    path + " declares no TargetFramework or TargetFrameworks, so the README cannot describe the package it produces.");
            }

            var framework = string.Join(", ", frameworks.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            var description = Value(document, "Description", properties, path);
            var tool = string.Equals(OptionalValue(document, "PackAsTool"), "true", StringComparison.OrdinalIgnoreCase);

            packages.Add(new ReadmePackage(
                id,
                framework,
                (tool ? "dotnet tool install -g " : "dotnet add package ") + id,
                description));
        }

        if (packages.Count == 0)
        {
            throw new InvalidOperationException(
                "The pack step of build/Core/Targets/BuildTargets.cs names no project, so the README can list "
                + "no package. Every package a consumer installs is one entry of its Packages field.");
        }

        return packages;
    }

    /// <summary>
    /// The projects the pack step passes to <c>dotnet pack</c>, in the order it packs them. The field is
    /// read as text: this build must not construct the target to ask it, and the list is the one decision
    /// the step owns.
    /// </summary>
    private static IReadOnlyList<string> ReadPackedProjects(string solutionDirectory)
    {
        var path = Path.Combine(solutionDirectory, "build", "Core", "Targets", "BuildTargets.cs");
        var source = File.ReadAllText(path);

        const string start = "private readonly string[] _packages =";
        var index = source.IndexOf(start, StringComparison.Ordinal);
        if (index < 0)
        {
            throw new InvalidOperationException(
                "The pack step in " + path + " has no Packages field, so the README cannot list the packages "
                + "it creates. Keep one field that names every packed project.");
        }

        var end = source.IndexOf("};", index, StringComparison.Ordinal);
        var block = end < 0 ? source.Substring(index) : source.Substring(index, end - index);

        var projects = new List<string>();
        foreach (Match match in Regex.Matches(block, "\"(?<path>[^\"]+\\.csproj)\""))
        {
            projects.Add(match.Groups["path"].Value.Replace('\\', '/'));
        }

        return projects;
    }

    /// <summary>
    /// The properties a project file refers to and does not declare: the root file of the repository and
    /// the one of <c>src/</c>. They are read in that order, which is the order an import applies.
    /// </summary>
    private static IReadOnlyDictionary<string, string> ReadBuildProperties(string solutionDirectory)
    {
        var properties = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in new[] { "Directory.Build.props", "src/Directory.Build.props" })
        {
            var path = Path.Combine(solutionDirectory, file.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
            {
                continue;
            }

            foreach (var element in XDocument.Parse(File.ReadAllText(path)).Descendants()
                         .Where(element => element.Parent?.Name.LocalName == "PropertyGroup" && !element.HasElements))
            {
                properties[element.Name.LocalName] = element.Value.Trim();
            }
        }

        return properties;
    }

    /// <summary>
    /// The value of a property of a project file with the references to the repository properties resolved.
    /// A value that names nothing stop the target rather than shipping a package described by an empty cell.
    /// </summary>
    private static string Value(XDocument project, string name, IReadOnlyDictionary<string, string> properties, string path)
    {
        var value = OptionalValue(project, name);
        value = Resolve(value, properties);
        if (value.Length == 0)
        {
            throw new InvalidOperationException(
                path + " declares no " + name + ", so the README cannot describe the package it produces.");
        }

        return value;
    }

    /// <summary>The value of a property of a project file, or an empty string when it declares none.</summary>
    private static string OptionalValue(XDocument project, string name)
    {
        var element = project.Descendants().FirstOrDefault(candidate => candidate.Name.LocalName == name);
        return element == null ? string.Empty : element.Value.Trim();
    }

    /// <summary>
    /// Substitutes the references of a property value until it names none. A reference that no file of the
    /// repository declares is left as it is, so a mistake shows in the README instead of disappearing.
    /// </summary>
    private static string Resolve(string value, IReadOnlyDictionary<string, string> properties)
    {
        var result = value;
        for (var pass = 0; pass < 8; pass++)
        {
            var changed = false;
            foreach (Match match in Regex.Matches(result, @"\$\((?<name>[A-Za-z_][A-Za-z0-9_]*)\)"))
            {
                string replacement;
                if (!properties.TryGetValue(match.Groups["name"].Value, out replacement!))
                {
                    continue;
                }

                result = result.Replace(match.Value, replacement, StringComparison.Ordinal);
                changed = true;
            }

            if (!changed)
            {
                break;
            }
        }

        return result.Trim();
    }

    private static string PackagesTable(IReadOnlyList<ReadmePackage> packages)
    {
        var text = new StringBuilder();
        text.Append("| Package | Targets | Install | What it is |\n|---|---|---|---|\n");
        foreach (var package in packages)
        {
            text.Append("| `").Append(package.Id).Append("` | `").Append(package.Framework).Append("` | `")
                .Append(package.Install).Append("` | ").Append(Escape(package.Description)).Append(" |\n");
        }

        return text.ToString();
    }

    /// <summary>
    /// The tools the MCP server publishes, read from the source that creates them: every
    /// <c>McpServerToolCreateOptions</c> names its tool and its title, and a tool that is added there
    /// is one line of the README of the next run.
    /// </summary>
    /// <remarks>
    /// The list is read from the code and not from a running server, because a build of this repository
    /// must not start a session to describe one. A tool whose title is missing stops the target: the
    /// README would otherwise show a row with an empty cell and no reviewer would notice.
    /// </remarks>
    private IReadOnlyList<ReadmeTool> ReadTools()
    {
        var directory = Path.Combine(env.GetPath(PathType.SourceDirectory), "AI.Assist.Mcp");
        var tools = new List<ReadmeTool>();
        var names = new HashSet<string>(StringComparer.Ordinal);

        foreach (var path in Directory.GetFiles(directory, "*.cs").OrderBy(file => file, StringComparer.Ordinal))
        {
            var source = File.ReadAllText(path);
            foreach (Match match in Regex.Matches(
                         source,
                         "Name = \"(?<name>[a-z][a-z0-9_]*)\"\\s*,\\s*\n?\\s*Title = \"(?<title>[^\"]*)\""))
            {
                var name = match.Groups["name"].Value;
                var title = match.Groups["title"].Value;
                if (!names.Add(name))
                {
                    continue;
                }

                tools.Add(new ReadmeTool(name, title));
            }
        }

        if (tools.Count == 0)
        {
            throw new InvalidOperationException(
                "No MCP tool was found in " + directory + ". Every tool names itself with Name and Title in its "
                + "McpServerToolCreateOptions, and the README lists them from there.");
        }

        return tools.OrderBy(tool => tool.Name, StringComparer.Ordinal).ToList();
    }

    private static string ToolsTable(IReadOnlyList<ReadmeTool> tools)
    {
        var text = new StringBuilder();
        text.Append("| Tool | What it answers |\n|---|---|\n");
        foreach (var tool in tools)
        {
            text.Append("| `").Append(tool.Name).Append("` | ").Append(Escape(tool.Title)).Append(" |\n");
        }

        return text.ToString();
    }

    private static string PropertiesTable(IReadOnlyList<ReadmeProperty> properties)
    {
        var text = new StringBuilder();
        text.Append("| Property | Default | Meaning |\n|---|---|---|\n");
        foreach (var property in properties)
        {
            text.Append("| `").Append(property.Name).Append("` | `").Append(Escape(property.Default))
                .Append("` | ").Append(Escape(property.Description)).Append(" |\n");
        }

        return text.ToString();
    }

    /// <summary>
    /// The steps as a block a person can copy, each line aligned: the command of the build and the
    /// description the target registered for it.
    /// </summary>
    private static string BuildStepsBlock(IReadOnlyList<ReadmeBuildStep> steps)
    {
        var width = 0;
        foreach (var step in steps)
        {
            width = Math.Max(width, step.Name.Length);
        }

        var text = new StringBuilder("```bash\n");
        foreach (var step in steps)
        {
            text.Append("dotnet run --project ./build -- ").Append(step.Name);
            text.Append(new string(' ', Math.Max(3, width + 3 - step.Name.Length)));
            text.Append("# ").Append(step.Description).Append('\n');
        }

        return text.Append("```\n").ToString();
    }

    private static string Escape(string value) =>
        value
            .Replace("|", "\\|", StringComparison.Ordinal)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal);

    /// <summary>The default of a property: the value of its first definition, in the words of the map.</summary>
    private static string DefaultOf(XElement element)
    {
        var value = element.Value.Trim();
        if (value.Length == 0)
        {
            return "empty";
        }

        return value
            .Replace("|", "\\|", StringComparison.Ordinal)
            .Replace("$(MSBuildProjectDirectory)", "the project directory", StringComparison.Ordinal)
            .Replace("$(MSBuildProjectName)", "<Project>", StringComparison.Ordinal);
    }

    /// <summary>
    /// The text of a file with the line breaks the README always has. A generated file uses `\n` so
    /// that a diff of the repository shows what changed and not which machine wrote it.
    /// </summary>
    private static string Inherit(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static async Task<string> ReadTemplateAsync(string readmeDirectory, string file, CancellationToken cancellationToken)
    {
        var path = Path.Combine(readmeDirectory, file);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("The README template is missing: " + path, path);
        }

        return Inherit(await File.ReadAllTextAsync(path, cancellationToken));
    }

    /// <summary>
    /// Writes a generated file only when its text changed, so a run that changed nothing leaves every
    /// modification time alone and the work tree of the repository stays clean.
    /// </summary>
    private static async Task WriteAsync(string path, string content, CancellationToken cancellationToken)
    {
        var normalized = Inherit(content);
        if (File.Exists(path)
            && string.Equals(await File.ReadAllTextAsync(path, cancellationToken), normalized, StringComparison.Ordinal))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, normalized, new UTF8Encoding(false), cancellationToken);
        Console.WriteLine("Generated: " + path);
    }
}
