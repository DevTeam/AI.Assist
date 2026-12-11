using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using AI.Assist.Abstractions;
using AI.Assist.Core;
using Microsoft.CodeAnalysis;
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
                properties[name] = value!;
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
            files = Render(services, compilation, settings, context.CancellationToken);

            // The map goes to the disk here and only when its bytes differ from what is already there.
            // A failed write never fails the compilation: the map is a convenience, the code is the
            // product, and the MSBuild task writes the same map again after the build.
            if (files != null && !files.IsOnDisk(settings.WorkDirectory, services.NdJson))
            {
                services.MapWriter.WriteFiles(settings.WorkDirectory, files);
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
        System.Threading.CancellationToken cancellationToken)
    {
        var request = settings.ToRequest();
        foreach (var tree in compilation.SyntaxTrees)
        {
            var path = services.Paths.Canonicalize(tree.FilePath);
            if (path.Length > 0 && request.IsMapped(path) && !request.SourceFiles.Contains(path))
            {
                request.SourceFiles.Add(path);
            }
        }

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
        return services.MapWriter.Render(result, settings.GeneratorVersion);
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
