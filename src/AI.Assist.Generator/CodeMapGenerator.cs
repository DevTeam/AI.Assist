using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using AI.Assist.Abstractions;
using AI.Assist.Core;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace AI.Assist.Generator;

/// <summary>
/// Writes the code map of a project while a person edits it. An IDE runs this generator on the real
/// design-time compilation after every change, so <c>obj/ai/</c> follows the code without waiting for a
/// build, a second process or a file watcher.
/// </summary>
/// <remarks>
/// <para>
/// A source generator cannot add files to the disk by returning them, so this one writes them while the
/// compiler is generating and registers a tiny source of its own. Nobody reads that source: the map is
/// in <c>obj/ai/&lt;Project&gt;/</c>, in the same format the MSBuild task writes.
/// </para>
/// <para>
/// The generator composes the services of the map with the same Pure.DI setup the task and the command
/// line use, so a design-time build and a <c>dotnet build</c> produce the same bytes and no service is
/// ever reached through a static member. Before indexing it compares the fingerprint of the inputs with
/// the manifest on disk, so a compilation that changed nothing the map describes — an unrelated
/// reference, a second design-time pass of the same text — costs a hash and no binding. Even when it
/// does index, it writes only the files whose text differs from what is on disk, so a reader of the map
/// never sees a modification time move for nothing.
/// </para>
/// </remarks>
[Generator(LanguageNames.CSharp)]
public sealed class CodeMapGenerator : IIncrementalGenerator
{
    /// <summary>The single source the generator registers; its text is a comment, not code.</summary>
    public const string HintName = "AI.Assist.CodeMap.g.cs";

    /// <summary>The MSBuild property that carries the full path of the project file to the compiler.</summary>
    public const string ProjectPathProperty = "AI_AssistProjectPath";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // The services of the map are one object graph for this run of the compiler, and the setup of
        // the map is written once, in AI.Assist.Core, so a generator cannot invent a different one.
        var services = new Composition().Services;

        // The settings come from MSBuild properties, which an IDE passes before anything is parsed. A
        // project that does not carry the targets yields null here and the generator does nothing: the
        // same assembly also runs the MSBuild task, and such a project must compile exactly as before.
        var settings = context.AnalyzerConfigOptionsProvider
            .Select((provider, _) => ReadSettings(services, provider));

        var input = context.CompilationProvider.Combine(settings);
        context.RegisterSourceOutput(input, (output, pair) => Generate(services, output, pair.Left, pair.Right));
    }

    /// <summary>
    /// Reads the settings of the project from the MSBuild properties the targets pass to the compiler
    /// through <c>CompilerVisibleProperty</c>. Only the properties the map needs are copied, so an
    /// unrelated property of the build never changes the result.
    /// </summary>
    private MapSettings? ReadSettings(IServices services, AnalyzerConfigOptionsProvider provider)
    {
        var options = provider.GlobalOptions;
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in services.SettingsReader.PropertyNames)
        {
            string? value;
            if (options.TryGetValue("build_property." + name, out value) && !string.IsNullOrEmpty(value))
            {
                properties[name] = value;
            }
        }

        string? projectPath;
        if (!properties.TryGetValue(ProjectPathProperty, out projectPath) || string.IsNullOrEmpty(projectPath))
        {
            return null;
        }

        return services.SettingsReader.TryRead(properties, projectPath!);
    }

    private void Generate(IServices services, SourceProductionContext context, Compilation compilation, MapSettings? settings)
    {
        if (settings == null)
        {
            // A project without the targets is not a consumer of the map and compiles exactly as before.
            return;
        }

        MapFiles? files = null;
        try
        {
            var factsSource = string.Empty;
            files = Render(services, compilation, settings, context.CancellationToken, out factsSource);

            // The map goes to the disk here and only when its bytes differ from what is already there.
            // A failed write never fails the compilation: the map is a convenience, the code is the
            // product, and the MSBuild task writes the same map again after the build.
            if (files != null)
            {
                WriteChanged(services, settings.WorkDirectory, files, factsSource);
            }
        }
        catch (OperationCanceledException)
        {
            // The editor canceled this run because the code changed again; the next one writes the map.
            return;
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            // The disk is busy or read-only: the map stays as it is, and the next run tries again.
        }

        context.AddSource(HintName, SourceText.From(Describe(files), Encoding.UTF8));
    }

    /// <summary>
    /// The files of the map, or <c>null</c> when the disk already holds a map of exactly these inputs.
    /// The check is a fingerprint of the sources, the references and the configuration files, so the
    /// expensive part — parsing and binding every file — runs only when something the map cares about
    /// has changed.
    /// </summary>
    private MapFiles? Render(
        IServices services,
        Compilation compilation,
        MapSettings settings,
        System.Threading.CancellationToken cancellationToken,
        out string factsSource)
    {
        factsSource = string.Empty;
        var request = settings.ToRequest();

        // A compiler that does not emit an XML documentation file hands every tree over with
        // DocumentationMode.None, and GetDocumentationCommentXml of a symbol of such a tree is
        // always empty. The map promises the same descriptions the task writes, and the task parses
        // the same files with documentation enabled, so the trees that carry documentation comments
        // are parsed again before anything is extracted from them.
        compilation = WithDocumentationParsed(compilation, cancellationToken);

        foreach (var tree in compilation.SyntaxTrees)
        {
            // The task receives every @(Compile) item, so the generator adds every tree of the
            // compilation to the list as well. The fingerprint builder ignores files of the
            // intermediate directory, the same way IsMapped keeps them out of the map: they are
            // generated by the build and change for reasons the map must not see.
            var path = services.Paths.Canonicalize(tree.FilePath);
            if (path.Length > 0 && !ContainsPath(request.SourceFiles, path))
            {
                request.SourceFiles.Add(path);
            }

            // The compiler already parsed the symbols of the project, including the ones the SDK adds
            // (NET8_0_OR_GREATER and the rest). The task splits DefineConstants the same way, so
            // reading them from the parse options gives the generator the identical set.
            var parseOptions = tree.Options as CSharpParseOptions;
            if (parseOptions != null)
            {
                foreach (var symbol in parseOptions.PreprocessorSymbolNames)
                {
                    if (!request.PreprocessorSymbols.Contains(symbol))
                    {
                        request.PreprocessorSymbols.Add(symbol);
                    }
                }
            }
        }

        AddConfigurationFiles(services, request, settings);

        foreach (var reference in compilation.References)
        {
            var path = reference.Display;
            if (!string.IsNullOrEmpty(path) && !request.ReferencePaths.Contains(path!))
            {
                request.ReferencePaths.Add(path!);
            }
        }

        var fingerprint = services.FingerprintBuilder.Build(request, file => TextOf(services, compilation, file));
        var existing = services.IndexCache.ReadManifest(settings.WorkDirectory);
        if (existing != null
            && existing.SchemaVersion == IMapSchema.SchemaVersion
            && string.Equals(existing.GeneratorVersion, settings.GeneratorVersion, StringComparison.Ordinal)
            && string.Equals(existing.Fingerprint, fingerprint, StringComparison.Ordinal))
        {
            return null;
        }

        var result = services.CompilationIndexer.Index(compilation, request, cancellationToken);
        result.Fingerprint = fingerprint;
        result.Revision = request.Revision;
        factsSource = result.DiFacts.SourcePath;
        return services.MapWriter.Render(result, settings.GeneratorVersion);
    }

    /// <summary>
    /// Writes a map file only when its bytes differ from the file already in the work directory, so
    /// an edit that changes the fingerprint of a project without changing a declaration — a comment
    /// in <c>.editorconfig</c>, a fact of another tool — moves the modification time of the manifest
    /// alone and leaves the symbol and card files untouched.
    /// </summary>
    private void WriteChanged(IServices services, string workDirectory, MapFiles files, string factsSource)
    {
        for (var i = 0; i < files.Names.Count; i++)
        {
            var name = files.Names[i];
            var path = Path.Combine(workDirectory, name);
            try
            {
                if (File.Exists(path) && string.Equals(services.NdJson.ReadText(path), files.Contents[i], StringComparison.Ordinal))
                {
                    continue;
                }
            }
            catch (IOException)
            {
                // A busy file is written again below; a failed write is still swallowed by the caller.
            }
            catch (UnauthorizedAccessException)
            {
            }

            services.MapWriter.WriteFiles(workDirectory, new MapFiles(new[] { name }, new[] { files.Contents[i] }));
        }

        // A map without facts keeps exactly the three files it had: the copy of an earlier build in the
        // work directory is removed when the container refused its own file or no longer reports one,
        // or a reader would trust a statement that no longer holds. A file the container writes into
        // the work directory itself is its own and stays as it is: the source path of the facts tells
        // the two apart.
        for (var i = 0; i < files.Names.Count; i++)
        {
            if (string.Equals(files.Names[i], IDiFactsSchema.FileName, StringComparison.Ordinal))
            {
                return;
            }
        }

        var stale = Path.Combine(workDirectory, IDiFactsSchema.FileName);
        if (!File.Exists(stale))
        {
            return;
        }

        var canonical = services.Paths.Canonicalize(stale);
        var source = services.Paths.Canonicalize(factsSource);
        if (string.Equals(canonical, source, StringComparison.OrdinalIgnoreCase))
        {
            // The container wrote its facts into the work directory itself; the map did not make it.
            return;
        }

        File.Delete(stale);
    }

    /// <summary>
    /// Adds the files that decide how the sources are read, the same set the task hashes: the project
    /// file and every <c>.editorconfig</c>, <c>.globalconfig</c>, <c>Directory.Build.props</c> and
    /// <c>Directory.Build.targets</c> from the project directory up to the repository root. The
    /// targets pass such a list as a property, but the generator may run on a compilation whose
    /// analyzer config predates the property, and the editor needs the fingerprint to change as soon
    /// as the file does; so the generator discovers the files itself and adds them to the settings.
    /// </summary>
    private void AddConfigurationFiles(IServices services, IndexRequest request, MapSettings settings)
    {
        AddConfigurationFile(services, request, settings.ProjectPath);

        var repositoryRoot = services.Paths.Canonicalize(settings.RepositoryRoot);
        var project = services.Paths.Canonicalize(settings.ProjectPath);
        var directory = project.Length == 0 ? string.Empty : services.Paths.DirectoryOf(project);
        if (repositoryRoot.Length == 0 || directory.Length == 0)
        {
            return;
        }

        foreach (var file in services.FingerprintBuilder.ConfigurationFiles(directory, repositoryRoot))
        {
            AddConfigurationFile(services, request, file);
        }
    }

    private void AddConfigurationFile(IServices services, IndexRequest request, string file)
    {
        if (string.IsNullOrEmpty(file))
        {
            return;
        }

        var canonical = services.Paths.Canonicalize(file);
        if (canonical.Length == 0 || !File.Exists(canonical))
        {
            return;
        }

        // One file must appear once: the fingerprint hashes one line per configuration file, so a
        // path spelled twice would make the generator hash a different set than the task.
        foreach (var existing in request.ConfigurationFiles)
        {
            if (string.Equals(services.Paths.Canonicalize(existing), canonical, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        request.ConfigurationFiles.Add(canonical);
    }

    /// <summary>
    /// Returns a compilation whose syntax trees parse documentation comments. A tree keeps its
    /// language version, preprocessor symbols and path; only the documentation mode changes, and only
    /// for a tree that has a documentation comment and was parsed without one. A tree without such a
    /// comment describes the same symbols in either mode and is left as it is.
    /// </summary>
    private Compilation WithDocumentationParsed(Compilation compilation, System.Threading.CancellationToken cancellationToken)
    {
        var originals = new List<SyntaxTree>();
        var replacements = new List<SyntaxTree>();
        foreach (var tree in compilation.SyntaxTrees)
        {
            var parseOptions = tree.Options as CSharpParseOptions;
            if (parseOptions == null || parseOptions.DocumentationMode != DocumentationMode.None)
            {
                continue;
            }

            var text = tree.GetText(cancellationToken);
            if (!HasDocumentationComment(text))
            {
                continue;
            }

            originals.Add(tree);
            replacements.Add(CSharpSyntaxTree.ParseText(
                text,
                parseOptions.WithDocumentationMode(DocumentationMode.Parse),
                tree.FilePath,
                cancellationToken: cancellationToken));
        }

        if (originals.Count == 0)
        {
            return compilation;
        }

        var result = compilation;
        for (var i = 0; i < originals.Count; i++)
        {
            result = result.ReplaceSyntaxTree(originals[i], replacements[i]);
        }

        return result;
    }

    /// <summary>
    /// Whether a text holds a documentation comment. A tree parsed in DocumentationMode.None keeps
    /// the comment as ordinary trivia, so the check looks at the text and not at the trivia kind.
    /// </summary>
    private bool HasDocumentationComment(SourceText text)
    {
        var content = text.ToString();
        return content.IndexOf("///", StringComparison.Ordinal) >= 0
            || content.IndexOf("/**", StringComparison.Ordinal) >= 0;
    }

    private bool ContainsPath(List<string> paths, string path)
    {
        foreach (var existing in paths)
        {
            if (string.Equals(existing, path, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The text of a source as the compilation holds it. An editor passes the buffer a person is
    /// typing, which is not on disk yet, so neither the map nor its fingerprint may read the file. The
    /// comparison uses the canonical path: a syntax tree keeps the spelling the compiler received, and a
    /// request keeps the forward-slash form of the map.
    /// </summary>
    private string? TextOf(IServices services, Compilation compilation, string path)
    {
        var canonical = services.Paths.Canonicalize(path);
        foreach (var tree in compilation.SyntaxTrees)
        {
            if (string.Equals(services.Paths.Canonicalize(tree.FilePath), canonical, StringComparison.OrdinalIgnoreCase))
            {
                return tree.GetText().ToString();
            }
        }

        return null;
    }

    /// <summary>
    /// The registered source. It carries no code, only a marker and the names of the map files, so a
    /// rebuild of an unchanged project produces the same text and the compiler has nothing to redo.
    /// </summary>
    private string Describe(MapFiles? files)
    {
        var text = new StringBuilder();
        text.Append("// <auto-generated/>\n");
        text.Append("// AI.Assist: the code map of this project is in ").Append(IMapSchema.WorkDirectory).Append(".\n");
        text.Append("// Read it instead of searching the sources; it never contains method bodies.\n");
        if (files != null)
        {
            foreach (var name in files.Names)
            {
                text.Append("// ").Append(name).Append('\n');
            }
        }

        return text.ToString();
    }
}
