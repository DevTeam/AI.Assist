using AI.Assist.Abstractions;

namespace AI.Assist.Core;

/// <summary>
/// The services of the map, as a consumer of this project sees them: the CLI, an MSBuild task and the
/// source generator take one of these and never construct a service themselves. It is the single root
/// of the composition, so adding a service is one constructor parameter, one binding and nothing else.
/// </summary>
public sealed class Services : IServices
{
    public Services(
        IHashing hashing,
        IMapPaths paths,
        INdJson ndJson,
        IRoleClassifier roles,
        IDiFactsWriter diFactsWriter,
        ISymbolFormat symbolFormat,
        IOutputKinds outputKinds,
        ILanguageVersionParser languageVersions,
        ISymbolEdges symbolEdges,
        IXmlDocumentation xmlDocumentation,
        IDocumentationReader documentationReader,
        IMapSettingsReader settingsReader,
        IProjectCompiler compiler,
        IFingerprintBuilder fingerprintBuilder,
        IIndexCache indexCache,
        IFileCards fileCards,
        ICompilationIndexer compilationIndexer,
        IDiFactsProvider diFacts,
        IProjectIndexer projectIndexer,
        IMapWriter mapWriter,
        IMapRenderer renderer,
        ISolutionAggregator aggregator,
        ISnapshotWriter snapshotWriter,
        ISnapshotConsistency consistency,
        IAgentsInstallerFactory installers,
        IEmbeddedAssets assets)
    {
        Hashing = hashing;
        Paths = paths;
        NdJson = ndJson;
        Roles = roles;
        DiFactsWriter = diFactsWriter;
        SymbolFormat = symbolFormat;
        OutputKinds = outputKinds;
        LanguageVersions = languageVersions;
        SymbolEdges = symbolEdges;
        XmlDocumentation = xmlDocumentation;
        DocumentationReader = documentationReader;
        SettingsReader = settingsReader;
        Compiler = compiler;
        FingerprintBuilder = fingerprintBuilder;
        IndexCache = indexCache;
        FileCards = fileCards;
        CompilationIndexer = compilationIndexer;
        DiFacts = diFacts;
        ProjectIndexer = projectIndexer;
        MapWriter = mapWriter;
        Renderer = renderer;
        Aggregator = aggregator;
        SnapshotWriter = snapshotWriter;
        Consistency = consistency;
        Installers = installers;
        Assets = assets;
    }

    public IHashing Hashing { get; }

    public IMapPaths Paths { get; }

    public INdJson NdJson { get; }

    public IRoleClassifier Roles { get; }

    public IDiFactsWriter DiFactsWriter { get; }

    public ISymbolFormat SymbolFormat { get; }

    public IOutputKinds OutputKinds { get; }

    public ILanguageVersionParser LanguageVersions { get; }

    public ISymbolEdges SymbolEdges { get; }

    public IXmlDocumentation XmlDocumentation { get; }

    public IDocumentationReader DocumentationReader { get; }

    public IMapSettingsReader SettingsReader { get; }

    public IProjectCompiler Compiler { get; }

    public IFingerprintBuilder FingerprintBuilder { get; }

    public IIndexCache IndexCache { get; }

    public IFileCards FileCards { get; }

    public ICompilationIndexer CompilationIndexer { get; }

    public IDiFactsProvider DiFacts { get; }

    public IProjectIndexer ProjectIndexer { get; }

    public IMapWriter MapWriter { get; }

    public IMapRenderer Renderer { get; }

    public ISolutionAggregator Aggregator { get; }

    public ISnapshotWriter SnapshotWriter { get; }

    public ISnapshotConsistency Consistency { get; }

    public IAgentsInstallerFactory Installers { get; }

    public IEmbeddedAssets Assets { get; }
}
