namespace AI.Assist.Core;

/// <summary>
/// The services of the map, as a consumer of this project sees them: the CLI, an MSBuild task and the
/// source generator take one of these and never construct a service themselves. It is the single root
/// of the composition, so adding a service is one binding and one property here and nothing else.
/// </summary>
public interface IServices
{
    Abstractions.IHashing Hashing { get; }

    Abstractions.IMapPaths Paths { get; }

    Abstractions.INdJson NdJson { get; }

    Abstractions.IRoleClassifier Roles { get; }

    /// <summary>Reads and writes the facts a container generator reports about the compositions of a project.</summary>
    Abstractions.IDiFactsWriter DiFactsWriter { get; }

    ISymbolFormat SymbolFormat { get; }

    IOutputKinds OutputKinds { get; }

    ILanguageVersionParser LanguageVersions { get; }

    ISymbolEdges SymbolEdges { get; }

    IXmlDocumentation XmlDocumentation { get; }

    IDocumentationReader DocumentationReader { get; }

    IMapSettingsReader SettingsReader { get; }

    IProjectCompiler Compiler { get; }

    IFingerprintBuilder FingerprintBuilder { get; }

    IIndexCache IndexCache { get; }

    IFileCards FileCards { get; }

    ICompilationIndexer CompilationIndexer { get; }

    /// <summary>The facts a container generator reported about the compositions of a project.</summary>
    IDiFactsProvider DiFacts { get; }

    IProjectIndexer ProjectIndexer { get; }

    IMapWriter MapWriter { get; }

    IMapRenderer Renderer { get; }

    ISolutionAggregator Aggregator { get; }

    ISnapshotWriter SnapshotWriter { get; }

    /// <summary>Compares a snapshot with the work directories it was published from.</summary>
    ISnapshotConsistency Consistency { get; }

    IAgentsInstallerFactory Installers { get; }

    IEmbeddedAssets Assets { get; }
}
