using System;
using System.Collections.Generic;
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
    private readonly string _workDirectory;
    private readonly TestServices _services;

    public GeneratorRun(
        TestServices services,
        TempRepo repo,
        MapSettings? settings,
        string workDirectory,
        GeneratorDriver driver,
        Compilation compilation)
    {
        _services = services;
        Repo = repo;
        Settings = settings;
        _workDirectory = workDirectory;
        Driver = driver;
        Compilation = compilation;
    }

    public TempRepo Repo { get; }

    /// <summary>The settings of the project, or <c>null</c> when the project carries no targets.</summary>
    public MapSettings? Settings { get; }

    public GeneratorDriver Driver { get; private set; }

    public Compilation Compilation { get; private set; }

    /// <summary>The directory the generator writes the map to.</summary>
    public string WorkDirectory => _workDirectory;

    public GeneratorRunResult Result => Driver.GetRunResult().Results.Single();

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

        var request = new IndexRequest(_services.Paths)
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

        return _services.ProjectIndexer.Index(request, default);
    }

    /// <summary>The files the generator registered.</summary>
    public string GeneratedSource()
    {
        var sources = Result.GeneratedSources;
        return sources.Length == 0 ? string.Empty : sources[0].SourceText.ToString();
    }

    public void Dispose() => Repo.Dispose();
}
