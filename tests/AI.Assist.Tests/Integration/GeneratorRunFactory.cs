using AI.Assist.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AI.Assist.Tests.Integration;

/// <summary>
/// Creates a <see cref="GeneratorRun"/>: the repository it writes to, the build properties of the
/// project and the compilation the driver sees. It is an object rather than a set of static factories
/// because each run owns a repository and a driver that the test disposes, and nothing of one run may
/// be shared with the next.
/// </summary>
internal sealed class GeneratorRunFactory
{
    private readonly TestServices _services;
    private readonly FrameworkReferences _framework = new();

    public GeneratorRunFactory(TestServices services)
    {
        _services = services;
    }

    /// <summary>A project with the given files, the given role and the given build properties.</summary>
    public GeneratorRun Create(
        IEnumerable<(string Path, string Text)> sources,
        string projectName = "Sample.Core",
        string role = "src",
        string? projectPath = null,
        bool designTime = true,
        IEnumerable<string>? extraProperties = null,
        DocumentationMode documentationMode = DocumentationMode.Parse)
    {
        var repo = new TempRepo();
        var project = projectPath ?? "src/Sample.Core/Sample.Core.csproj";
        var compileItems = new List<string>();
        foreach (var (path, text) in sources)
        {
            repo.Write(path, text);
            compileItems.Add(path);
        }

        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["MSBuildProjectName"] = projectName,
            ["MSBuildProjectFullPath"] = repo.PathOf(project),
            ["AI_AssistProjectPath"] = repo.PathOf(project),
            ["AI_AssistRepositoryRoot"] = repo.Root,
            ["AI_AssistWorkDirectory"] = repo.PathOf("obj/ai/" + projectName),
            ["AI_AssistIntermediateDirectory"] = repo.PathOf("obj/Debug/" + _framework.Name),
            ["AI_AssistProjectRole"] = role,
            ["AI_AssistGeneratorVersion"] = "1.0.0",
            ["AI_AssistRevision"] = "local",
            ["AI_AssistConfigurationFiles"] = repo.Write("src/.editorconfig", "root = true\n"),
            ["LangVersion"] = "latest",
            ["OutputType"] = "Library"
        };

        if (designTime)
        {
            properties["DesignTimeBuild"] = "true";
        }

        if (extraProperties != null)
        {
            foreach (var pair in extraProperties)
            {
                var index = pair.IndexOf("=", StringComparison.Ordinal);
                properties[pair.Substring(0, index)] = pair.Substring(index + 1);
            }
        }

        var settings = _services.SettingsReader.TryRead(properties, repo.PathOf(project));
        var compilation = CompilationOf(repo, compileItems, projectName, documentationMode);
        var driver = DriverFor(properties).RunGenerators(compilation);
        return new GeneratorRun(_services, repo, settings, repo.PathOf("obj/ai/" + projectName), driver, compilation);
    }

    /// <summary>
    /// A project that imports nothing from this package: no MSBuild property of the map is passed, which
    /// is the state of every project that never asked for a map.
    /// </summary>
    public GeneratorRun CreateWithoutTargets(IEnumerable<(string Path, string Text)> sources)
    {
        var repo = new TempRepo();
        var files = new List<string>();
        foreach (var (path, text) in sources)
        {
            repo.Write(path, text);
            files.Add(path);
        }

        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["MSBuildProjectName"] = "Sample.Core",
            ["MSBuildProjectFullPath"] = repo.PathOf("src/Sample.Core/Sample.Core.csproj"),
            ["LangVersion"] = "latest",
            ["OutputType"] = "Library"
        };

        var compilation = CompilationOf(repo, files, "Sample.Core");
        var driver = DriverFor(properties).RunGenerators(compilation);
        return new GeneratorRun(_services, repo, null, repo.PathOf("obj/ai/Sample.Core"), driver, compilation);
    }

    private Compilation CompilationOf(
        TempRepo repo,
        IEnumerable<string> files,
        string assemblyName,
        DocumentationMode documentationMode = DocumentationMode.Parse)
    {
        var parseOptions = CSharpParseOptions.Default
            .WithLanguageVersion(LanguageVersion.Preview)
            .WithDocumentationMode(documentationMode);
        return CSharpCompilation.Create(
            assemblyName,
            files.Select(path => CSharpSyntaxTree.ParseText(File.ReadAllText(repo.PathOf(path)), parseOptions, repo.PathOf(path))),
            _framework.References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private GeneratorDriver DriverFor(IReadOnlyDictionary<string, string> properties) =>
        CSharpGeneratorDriver.Create(
            new[] { new CodeMapGenerator().AsSourceGenerator() },
            parseOptions: CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview),
            optionsProvider: new OptionsProvider(properties),
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
}
