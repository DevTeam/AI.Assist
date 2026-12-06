using System;
using System.IO;
using System.Linq;
using AI.Assist.Abstractions;
using AI.Assist.Core;

namespace AI.Assist.Tests;

/// <summary>
/// The IDE builds a project after almost every keystroke. The map must therefore be cheap when nothing
/// changed, and must still update when something did: these tests pin both halves of that behaviour.
/// </summary>
public class IndexCacheTests
{
    private const string Version = "1.0.0";

    [Fact]
    public void ShouldReuseTheMapWhenNothingChanged()
    {
        using var repo = new TempRepo();
        var request = Request(repo, "namespace Sample.Core; public class Order { }");
        var work = MapWriter.WorkDirectory(repo.Root, "Sample.Core");

        var result = new ProjectIndexer(new FingerprintBuilder()).Index(request, default);
        new MapWriter().Write(work, result, Version);

        IndexCache.IsUpToDate(work, request, Version, new FingerprintBuilder(), out var manifest).ShouldBeTrue();
        manifest!.Fingerprint.ShouldBe(result.Fingerprint);
    }

    [Fact]
    public void ShouldRebuildWhenASourceChanged()
    {
        using var repo = new TempRepo();
        var work = MapWriter.WorkDirectory(repo.Root, "Sample.Core");
        var request = Request(repo, "namespace Sample.Core; public class Order { }");
        var result = new ProjectIndexer(new FingerprintBuilder()).Index(request, default);
        new MapWriter().Write(work, result, Version);

        var changed = Request(repo, "namespace Sample.Core; public class Order { public int Count => 0; }");
        IndexCache.IsUpToDate(work, changed, Version, new FingerprintBuilder(), out _).ShouldBeFalse();
    }

    [Fact]
    public void ShouldRebuildWhenTheConfigurationChanged()
    {
        using var repo = new TempRepo();
        var work = MapWriter.WorkDirectory(repo.Root, "Sample.Core");
        var request = Request(repo, "namespace Sample.Core; public class Order { }");
        var result = new ProjectIndexer(new FingerprintBuilder()).Index(request, default);
        new MapWriter().Write(work, result, Version);

        // A project file and the editor configuration decide how the sources are read, so a change
        // there makes the map describe a different compilation.
        var projectFile = Path.Combine(repo.Root, "src", "Sample.Core.csproj");
        File.WriteAllText(projectFile, "<Project Sdk=\"Microsoft.NET.Sdk\"/>");
        request.ConfigurationFiles.Add(projectFile);

        IndexCache.IsUpToDate(work, request, Version, new FingerprintBuilder(), out _).ShouldBeFalse();
    }

    [Fact]
    public void ShouldRebuildWhenASourceWasDeleted()
    {
        using var repo = new TempRepo();
        var work = MapWriter.WorkDirectory(repo.Root, "Sample.Core");
        var first = Request(repo, "namespace Sample.Core; public class Order { }");
        var result = new ProjectIndexer(new FingerprintBuilder()).Index(first, default);
        new MapWriter().Write(work, result, Version);

        // Removing a file from a project takes it out of the source list, and nothing else changes.
        // The fingerprint must still differ, otherwise a design-time build keeps the card of a file
        // that no longer exists.
        var deleted = repo.Write("src/Extra.cs", "namespace Sample.Core; public class Extra { }");
        first.SourceFiles.Add(deleted);
        var withExtra = new ProjectIndexer(new FingerprintBuilder()).Index(first, default);
        new MapWriter().Write(work, withExtra, Version);

        File.Delete(deleted);
        var afterDelete = Request(repo, "namespace Sample.Core; public class Order { }");

        IndexCache.IsUpToDate(work, afterDelete, Version, new FingerprintBuilder(), out _).ShouldBeFalse();
    }

    [Fact]
    public void ShouldRebuildWhenAnEditorConfigAppearsInASubdirectory()
    {
        using var repo = new TempRepo();
        var work = MapWriter.WorkDirectory(repo.Root, "Sample.Core");
        var request = Request(repo, "namespace Sample.Core; public class Order { }");

        // The task discovers the configuration files itself. A .editorconfig that appears after the
        // map was written changes how the sources are read, so the map is not trusted any more.
        var projectDirectory = Path.Combine(repo.Root, "src");
        foreach (var file in FingerprintBuilder.ConfigurationFiles(projectDirectory, repo.Root))
        {
            request.ConfigurationFiles.Add(file);
        }

        var result = new ProjectIndexer(new FingerprintBuilder()).Index(request, default);
        new MapWriter().Write(work, result, Version);
        IndexCache.IsUpToDate(work, request, Version, new FingerprintBuilder(), out _).ShouldBeTrue();

        repo.Write("src/.editorconfig", "root = true\n[*.cs]\nindent_style = space\n");
        var withEditorConfig = Request(repo, "namespace Sample.Core; public class Order { }");
        foreach (var file in FingerprintBuilder.ConfigurationFiles(projectDirectory, repo.Root))
        {
            withEditorConfig.ConfigurationFiles.Add(file);
        }

        IndexCache.IsUpToDate(work, withEditorConfig, Version, new FingerprintBuilder(), out _).ShouldBeFalse();
    }

    [Fact]
    public void ShouldRebuildTheMapOfAnotherGeneratorVersion()
    {
        using var repo = new TempRepo();
        var work = MapWriter.WorkDirectory(repo.Root, "Sample.Core");
        var request = Request(repo, "namespace Sample.Core; public class Order { }");
        var result = new ProjectIndexer(new FingerprintBuilder()).Index(request, default);
        new MapWriter().Write(work, result, Version);

        // An upgrade may change the meaning of a field, so an old file is never trusted as it is.
        IndexCache.IsUpToDate(work, request, "1.0.1", new FingerprintBuilder(), out _).ShouldBeFalse();
    }

    [Fact]
    public void ShouldRebuildWithoutAManifest()
    {
        using var repo = new TempRepo();
        var work = MapWriter.WorkDirectory(repo.Root, "Sample.Core");
        var request = Request(repo, "namespace Sample.Core; public class Order { }");

        IndexCache.IsUpToDate(work, request, Version, new FingerprintBuilder(), out _).ShouldBeFalse();
    }

    [Fact]
    public void ShouldSkipAGeneratedFileButStillCompileIt()
    {
        using var repo = new TempRepo();
        var request = Request(repo, "namespace Sample.Core; public class Order { public System.Collections.Generic.List<int> Items { get; } = []; }");

        // The SDK writes the global usings into the intermediate directory. Without the file the
        // sources would not compile, but a map of it would describe the SDK instead of the code.
        var generated = repo.Write("obj/Debug/net11.0/Sample.Core.GlobalUsings.g.cs", "global using System;");
        request.SourceFiles.Add(generated);
        request.IntermediateDirectory = Path.Combine(repo.Root, "obj");

        var result = new ProjectIndexer(new FingerprintBuilder()).Index(request, default);

        // The file still takes part in the compilation, so the code binds; it just has no card.
        result.Diagnostics.ShouldBeEmpty();
        result.Files.Select(card => card.Path).ShouldContain("src/Order.cs");
        result.Files.ShouldAllBe(card => !card.Path.Contains("GlobalUsings", StringComparison.Ordinal));
    }

    private static IndexRequest Request(TempRepo repo, string source)
    {
        var file = repo.Write("src/Order.cs", source);
        var request = new IndexRequest
        {
            ProjectName = "Sample.Core",
            ProjectPath = "src/Sample.Core.csproj",
            BaseDirectory = repo.Root,
            LanguageVersion = "latest",
            OutputType = "Library",
            Role = "src"
        };

        request.SourceFiles.Add(file);
        foreach (var reference in Framework())
        {
            request.ReferencePaths.Add(reference);
        }

        return request;
    }

    private static string[] Framework()
    {
        var trusted = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
        if (string.IsNullOrEmpty(trusted))
        {
            return Array.Empty<string>();
        }

        return trusted!.Split(Path.PathSeparator)
            .Where(path => path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
            .ToArray();
    }
}
