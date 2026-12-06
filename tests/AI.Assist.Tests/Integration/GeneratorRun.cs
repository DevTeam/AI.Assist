using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using AI.Assist.Abstractions;
using AI.Assist.Core;
using AI.Assist.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace AI.Assist.Tests.Integration;

/// <summary>
/// Runs the real source generator over a real compilation, the way an IDE does: a
/// <see cref="CSharpGeneratorDriver"/> over a set of syntax trees, with the MSBuild properties of a
/// project supplied as analyzer config options. The generator writes to <c>obj/ai/</c> while it runs,
/// so a test looks at the files on disk and at what the driver reports, not at a private copy of the
/// logic.
/// </summary>
internal sealed class GeneratorRun : IDisposable
{
    private GeneratorRun(TempRepo repo, MapSettings? settings, string workDirectory, GeneratorDriver driver, Compilation compilation)
    {
        Repo = repo;
        Settings = settings;
        _workDirectory = workDirectory;
        Driver = driver;
        Compilation = compilation;
    }

    private readonly string _workDirectory;

    public TempRepo Repo { get; }

    /// <summary>The settings of the project, or <c>null</c> when the project carries no targets.</summary>
    public MapSettings? Settings { get; }

    public GeneratorDriver Driver { get; private set; }

    public Compilation Compilation { get; private set; }

    /// <summary>The directory the generator writes the map to.</summary>
    public string WorkDirectory => _workDirectory;

    public GeneratorRunResult Result => Driver.GetRunResult().Results.Single();

    /// <summary>A project with the given files, the given role and the given build properties.</summary>
    public static GeneratorRun Create(
        IEnumerable<(string Path, string Text)> sources,
        string projectName = "Sample.Core",
        string role = "src",
        string? projectPath = null,
        bool designTime = true,
        IEnumerable<string>? extraProperties = null)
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
            ["AI_AssistIntermediateDirectory"] = repo.PathOf("obj/Debug/" + Framework.Name),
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

        var settings = MapSettings.TryRead(properties, repo.PathOf(project));
        var parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        var compilation = CompilationOf(repo, compileItems, projectName, parseOptions);
        var driver = DriverFor(properties).RunGenerators(compilation);
        return new GeneratorRun(repo, settings, repo.PathOf("obj/ai/" + projectName), driver, compilation);
    }

    /// <summary>
    /// A project that imports nothing from this package: no MSBuild property of the map is passed, which
    /// is the state of every project that never asked for a map.
    /// </summary>
    public static GeneratorRun CreateWithoutTargets(IEnumerable<(string Path, string Text)> sources)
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

        var parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        var compilation = CompilationOf(repo, files, "Sample.Core", parseOptions);
        var driver = DriverFor(properties).RunGenerators(compilation);
        return new GeneratorRun(repo, null, repo.PathOf("obj/ai/Sample.Core"), driver, compilation);
    }

    /// <summary>Runs the generator again on a compilation whose files changed, as an editor would.</summary>
    public GeneratorRun Update(Action<CompilationEditor> edit)
    {
        var editor = new CompilationEditor(Compilation, Repo.Root);
        edit(editor);
        Compilation = editor.ToCompilation();
        Driver = Driver.RunGenerators(Compilation);
        return this;
    }

    /// <summary>Runs the generator again on the same compilation, as a second design-time pass would.</summary>
    public GeneratorRun Rerun()
    {
        Driver = Driver.RunGenerators(Compilation);
        return this;
    }

    /// <summary>The text of the map file of a name inside the work directory.</summary>
    public string MapText(string name) => File.ReadAllText(Path.Combine(WorkDirectory, name));

    public bool MapExists(string name) => File.Exists(Path.Combine(WorkDirectory, name));

    /// <summary>The map of the project the MSBuild task would write for the same files.</summary>
    public IndexResult TaskMap()
    {
        if (Settings == null)
        {
            throw new InvalidOperationException("The project carries no map targets.");
        }

        var request = new IndexRequest
        {
            ProjectName = Settings.ProjectName,
            ProjectPath = Settings.RelativeProjectPath,
            BaseDirectory = Settings.RepositoryRoot,
            IntermediateDirectory = Settings.IntermediateDirectory,
            LanguageVersion = Settings.LanguageVersion,
            OutputType = Settings.OutputType,
            Revision = Settings.Revision,
            GeneratorVersion = Settings.GeneratorVersion,
            Role = Settings.Role,
            DesignTime = Settings.DesignTime
        };

        foreach (var tree in Compilation.SyntaxTrees)
        {
            request.SourceFiles.Add(tree.FilePath);
        }

        foreach (var reference in Compilation.References)
        {
            request.ReferencePaths.Add(reference.Display!);
        }

        foreach (var file in Settings.ConfigurationFiles.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            request.ConfigurationFiles.Add(file);
        }

        return new ProjectIndexer(new FingerprintBuilder()).Index(request, default);
    }

    /// <summary>The files the generator registered.</summary>
    public string GeneratedSource()
    {
        var sources = Result.GeneratedSources;
        return sources.Length == 0 ? string.Empty : sources[0].SourceText.ToString();
    }

    public void Dispose() => Repo.Dispose();

    private static Compilation CompilationOf(TempRepo repo, IEnumerable<string> files, string assemblyName, CSharpParseOptions parseOptions) =>
        CSharpCompilation.Create(
            assemblyName,
            files.Select(path => CSharpSyntaxTree.ParseText(File.ReadAllText(repo.PathOf(path)), parseOptions, repo.PathOf(path))),
            Framework.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    private static GeneratorDriver DriverFor(IReadOnlyDictionary<string, string> properties) =>
        CSharpGeneratorDriver.Create(
            new[] { new CodeMapGenerator().AsSourceGenerator() },
            parseOptions: CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview),
            optionsProvider: new OptionsProvider(properties),
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

    /// <summary>Supplies the MSBuild properties the way a design-time build does.</summary>
    private sealed class OptionsProvider : AnalyzerConfigOptionsProvider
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
}

/// <summary>Edits a compilation the way an IDE does: the edited tree replaces its old version.</summary>
internal sealed class CompilationEditor
{
    private Compilation _compilation;
    private readonly Dictionary<string, SyntaxTree> _trees;
    private readonly string _baseDirectory;

    /// <summary>
    /// A path a test writes is relative to the repository root, the way a reader of the map knows a
    /// file; a syntax tree is keyed by its full path, the way the compiler knows it.
    /// </summary>
    public CompilationEditor(Compilation compilation, string baseDirectory)
    {
        _compilation = compilation;
        _baseDirectory = baseDirectory;
        _trees = new Dictionary<string, SyntaxTree>(StringComparer.OrdinalIgnoreCase);
        foreach (var tree in compilation.SyntaxTrees)
        {
            _trees[tree.FilePath] = tree;
        }
    }

    private string Full(string path) =>
        System.IO.Path.IsPathRooted(path)
            ? path
            : System.IO.Path.Combine(_baseDirectory, path.Replace('/', System.IO.Path.DirectorySeparatorChar));

    public CompilationEditor Replace(string path, string oldText, string newText)
    {
        var full = Full(path);
        var tree = _trees[full];
        var text = tree.GetText().ToString();
        var position = text.IndexOf(oldText, StringComparison.Ordinal);
        if (position < 0)
        {
            throw new InvalidOperationException($"'{oldText}' is not in {path}.");
        }

        var changed = tree.GetText().WithChanges(new TextChange(new TextSpan(position, oldText.Length), newText));
        _trees[full] = tree.WithChangedText(changed);
        return this;
    }

    public CompilationEditor SetText(string path, string content)
    {
        var full = Full(path);
        var tree = _trees[full];
        _trees[full] = tree.WithChangedText(SourceText.From(content));
        return this;
    }

    public CompilationEditor AddFile(string path, string content)
    {
        var full = Full(path);
        _trees[full] = CSharpSyntaxTree.ParseText(content, (CSharpParseOptions)_compilation.SyntaxTrees.First().Options, full);
        return this;
    }

    public CompilationEditor RemoveFile(string path)
    {
        _trees.Remove(Full(path));
        return this;
    }

    public Compilation ToCompilation()
    {
        var trees = new List<SyntaxTree>(_compilation.SyntaxTrees);
        foreach (var tree in trees)
        {
            if (_trees.TryGetValue(tree.FilePath, out var replacement) && !ReferenceEquals(replacement, tree))
            {
                _compilation = _compilation.ReplaceSyntaxTree(tree, replacement);
            }
        }

        foreach (var pair in _trees)
        {
            if (!_compilation.SyntaxTrees.Any(tree => string.Equals(tree.FilePath, pair.Key, StringComparison.OrdinalIgnoreCase)))
            {
                _compilation = _compilation.AddSyntaxTrees(pair.Value);
            }
        }

        var removed = _compilation.SyntaxTrees
            .Where(tree => !_trees.ContainsKey(tree.FilePath))
            .ToImmutableArray();
        if (removed.Length > 0)
        {
            _compilation = _compilation.RemoveSyntaxTrees(removed);
        }

        return _compilation;
    }
}

/// <summary>The reference assemblies of the running framework, so a test needs no SDK probe.</summary>
internal static class Framework
{
    public static readonly Lazy<ImmutableArray<MetadataReference>> References = new(() =>
    {
        var result = ImmutableArray.CreateBuilder<MetadataReference>();
        var trusted = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
        if (!string.IsNullOrEmpty(trusted))
        {
            foreach (var path in trusted!.Split(Path.PathSeparator))
            {
                if (path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                {
                    result.Add(MetadataReference.CreateFromFile(path));
                }
            }
        }

        return result.ToImmutable();
    });

    public static string Name => "net" + Environment.Version.Major.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".0";
}
