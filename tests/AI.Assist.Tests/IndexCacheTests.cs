using System.Text;
using AI.Assist.Core;
using AI.Assist.Tests.Integration;

namespace AI.Assist.Tests;

/// <summary>
/// The IDE builds a project after almost every keystroke. The map must therefore be cheap when nothing
/// changed, and must still update when something did: these tests pin both halves of that behaviour.
/// </summary>
public class IndexCacheTests
{
    private const string Version = "1.0.0";

    private readonly TestServices _services = new TestServices();
    private readonly FrameworkReferences _framework = new FrameworkReferences();

    [Fact]
    public void ShouldReuseTheMapWhenNothingChanged()
    {
        using var repo = new TempRepo();
        var request = Request(repo, "namespace Sample.Core; public class Order { }");
        var work = _services.MapWriter.WorkDirectory(repo.Root, "Sample.Core");

        var result = _services.ProjectIndexer.Index(request, default);
        _services.MapWriter.Write(work, result, Version);

        _services.IndexCache.IsUpToDate(work, request, Version, out var manifest).ShouldBeTrue();
        manifest!.Fingerprint.ShouldBe(result.Fingerprint);
    }

    [Fact]
    public void ShouldHashASourceWithABomAsTheGeneratorDoes()
    {
        using var repo = new TempRepo();
        var request = Request(repo, "namespace Sample.Core; public class Order { }");
        var file = request.SourceFiles[0];

        // A file saved with a byte order mark: the task reads the file and the generator hashes the
        // text of a syntax tree, which has no mark. Hashing the raw bytes made the task see a change
        // after every build and rebuild a map that had not changed.
        var text = File.ReadAllText(file);
        var bytes = new List<byte>(new UTF8Encoding(true).GetPreamble());
        bytes.AddRange(new UTF8Encoding(false).GetBytes(text));
        File.WriteAllBytes(file, bytes.ToArray());

        _services.FingerprintBuilder.Build(request)
            .ShouldBe(_services.FingerprintBuilder.Build(request, _ => text));
    }

    [Fact]
    public void ShouldNotHashAGeneratedFileOfTheIntermediateDirectory()
    {
        using var repo = new TempRepo();
        var request = Request(repo, "namespace Sample.Core; public class Order { }");

        // The SDK writes the commit hash into obj/.../AssemblyInfo.cs. A file the build generates is
        // not described by the map, so its text must not enter the fingerprint either: hashing it
        // made every map differ after every commit and a snapshot published and committed at once
        // read as stale.
        var generated = repo.Write(
            "obj/Debug/net11.0/Sample.Core.AssemblyInfo.cs",
            "[assembly: System.Reflection.AssemblyInformationalVersionAttribute(\"1.0.0+1111111111111111111111111111111111111111\")]");
        request.SourceFiles.Add(generated);
        request.IntermediateDirectory = Path.Combine(repo.Root, "obj");

        var before = _services.FingerprintBuilder.Build(request);

        repo.Write(
            "obj/Debug/net11.0/Sample.Core.AssemblyInfo.cs",
            "[assembly: System.Reflection.AssemblyInformationalVersionAttribute(\"1.0.0+2222222222222222222222222222222222222222\")]");

        _services.FingerprintBuilder.Build(request).ShouldBe(before);
    }

    [Fact]
    public void ShouldRebuildWhenASourceChanged()
    {
        using var repo = new TempRepo();
        var work = _services.MapWriter.WorkDirectory(repo.Root, "Sample.Core");
        var request = Request(repo, "namespace Sample.Core; public class Order { }");
        var result = _services.ProjectIndexer.Index(request, default);
        _services.MapWriter.Write(work, result, Version);

        var changed = Request(repo, "namespace Sample.Core; public class Order { public int Count => 0; }");
        _services.IndexCache.IsUpToDate(work, changed, Version, out _).ShouldBeFalse();
    }

    [Fact]
    public void ShouldRebuildWhenTheConfigurationChanged()
    {
        using var repo = new TempRepo();
        var work = _services.MapWriter.WorkDirectory(repo.Root, "Sample.Core");
        var request = Request(repo, "namespace Sample.Core; public class Order { }");
        var result = _services.ProjectIndexer.Index(request, default);
        _services.MapWriter.Write(work, result, Version);

        // A project file and the editor configuration decide how the sources are read, so a change
        // there makes the map describe a different compilation.
        var projectFile = Path.Combine(repo.Root, "src", "Sample.Core.csproj");
        File.WriteAllText(projectFile, "<Project Sdk=\"Microsoft.NET.Sdk\"/>");
        request.ConfigurationFiles.Add(projectFile);

        _services.IndexCache.IsUpToDate(work, request, Version, out _).ShouldBeFalse();
    }

    [Fact]
    public void ShouldRebuildWhenASourceWasDeleted()
    {
        using var repo = new TempRepo();
        var work = _services.MapWriter.WorkDirectory(repo.Root, "Sample.Core");
        var first = Request(repo, "namespace Sample.Core; public class Order { }");
        var result = _services.ProjectIndexer.Index(first, default);
        _services.MapWriter.Write(work, result, Version);

        // Removing a file from a project takes it out of the source list, and nothing else changes.
        // The fingerprint must still differ, otherwise a design-time build keeps the card of a file
        // that no longer exists.
        var deleted = repo.Write("src/Extra.cs", "namespace Sample.Core; public class Extra { }");
        first.SourceFiles.Add(deleted);
        var withExtra = _services.ProjectIndexer.Index(first, default);
        _services.MapWriter.Write(work, withExtra, Version);

        File.Delete(deleted);
        var afterDelete = Request(repo, "namespace Sample.Core; public class Order { }");

        _services.IndexCache.IsUpToDate(work, afterDelete, Version, out _).ShouldBeFalse();
    }

    [Fact]
    public void ShouldRebuildWhenAnEditorConfigAppearsInASubdirectory()
    {
        using var repo = new TempRepo();
        var work = _services.MapWriter.WorkDirectory(repo.Root, "Sample.Core");
        var request = Request(repo, "namespace Sample.Core; public class Order { }");

        // The task discovers the configuration files itself. A .editorconfig that appears after the
        // map was written changes how the sources are read, so the map is not trusted any more.
        var projectDirectory = Path.Combine(repo.Root, "src");
        foreach (var file in _services.FingerprintBuilder.ConfigurationFiles(projectDirectory, repo.Root))
        {
            request.ConfigurationFiles.Add(file);
        }

        var result = _services.ProjectIndexer.Index(request, default);
        _services.MapWriter.Write(work, result, Version);
        _services.IndexCache.IsUpToDate(work, request, Version, out _).ShouldBeTrue();

        repo.Write("src/.editorconfig", "root = true\n[*.cs]\nindent_style = space\n");
        var withEditorConfig = Request(repo, "namespace Sample.Core; public class Order { }");
        foreach (var file in _services.FingerprintBuilder.ConfigurationFiles(projectDirectory, repo.Root))
        {
            withEditorConfig.ConfigurationFiles.Add(file);
        }

        _services.IndexCache.IsUpToDate(work, withEditorConfig, Version, out _).ShouldBeFalse();
    }

    [Fact]
    public void ShouldRebuildTheMapOfAnotherGeneratorVersion()
    {
        using var repo = new TempRepo();
        var work = _services.MapWriter.WorkDirectory(repo.Root, "Sample.Core");
        var request = Request(repo, "namespace Sample.Core; public class Order { }");
        var result = _services.ProjectIndexer.Index(request, default);
        _services.MapWriter.Write(work, result, Version);

        // An upgrade may change the meaning of a field, so an old file is never trusted as it is.
        _services.IndexCache.IsUpToDate(work, request, "1.0.1", out _).ShouldBeFalse();
    }

    [Fact]
    public void ShouldRebuildWithoutAManifest()
    {
        using var repo = new TempRepo();
        var work = _services.MapWriter.WorkDirectory(repo.Root, "Sample.Core");
        var request = Request(repo, "namespace Sample.Core; public class Order { }");

        _services.IndexCache.IsUpToDate(work, request, Version, out _).ShouldBeFalse();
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

        var result = _services.ProjectIndexer.Index(request, default);

        // The file still takes part in the compilation, so the code binds; it just has no card.
        result.Diagnostics.ShouldBeEmpty();
        result.Files.Select(card => card.Path).ShouldContain("src/Order.cs");
        result.Files.ShouldAllBe(card => !card.Path.Contains("GlobalUsings", StringComparison.Ordinal));
    }

    private IndexRequest Request(TempRepo repo, string source)
    {
        var file = repo.Write("src/Order.cs", source);
        var request = new IndexRequest(_services.Paths)
        {
            ProjectName = "Sample.Core",
            ProjectPath = "src/Sample.Core.csproj",
            BaseDirectory = repo.Root,
            LanguageVersion = "latest",
            OutputType = "Library",
            Role = "src"
        };

        request.SourceFiles.Add(file);
        foreach (var reference in _framework.Paths())
        {
            request.ReferencePaths.Add(reference);
        }

        return request;
    }
}
