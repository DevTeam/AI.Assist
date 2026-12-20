using AI.Assist.Abstractions;
using AI.Assist.Common;
using AI.Assist.Core;

namespace AI.Assist.Tests;

/// <summary>
/// The services of the map, assembled by hand for a test. A test builds the objects it exercises
/// explicitly, because it is asserting on one of them: a composed graph would hide which implementation
/// answered, and a failure would point at a binding instead of at the code under test. The properties
/// mirror <see cref="IServices"/> so a test names a dependency exactly as the composition does, and
/// the interface is declared rather than restated, so a service added to the map stops this file from
/// compiling instead of leaving a test with a stale graph.
/// </summary>
public sealed class TestServices : IServices
{
    public TestServices()
    {
        Hashing = new Hashing();
        Paths = new MapPaths();
        NdJson = new NdJson();
        Roles = new RoleClassifier(Paths);
        SymbolFormat = new SymbolFormat();
        OutputKinds = new OutputKinds();
        LanguageVersions = new LanguageVersionParser();
        SymbolEdges = new SymbolEdges();
        XmlDocumentation = new XmlDocumentation(SymbolEdges);
        DocumentationReader = new DocumentationReader(XmlDocumentation);
        SettingsReader = new MapSettingsReader(Paths, Roles);
        Compiler = new ProjectCompiler(LanguageVersions, OutputKinds);
        FingerprintBuilder = new FingerprintBuilder(Hashing, Paths, NdJson);
        IndexCache = new IndexCache(FingerprintBuilder, NdJson);
        FileCards = new FileCards(Hashing, Paths, Roles);
        DiFactsWriter = new DiFactsWriter(NdJson, Hashing);
        DiFacts = new DiFactsProvider(NdJson, Paths, DiFactsWriter);
        CompilationIndexer = new CompilationIndexer(
            FingerprintBuilder,
            DocumentationReader,
            SymbolEdges,
            SymbolFormat,
            FileCards,
            Paths,
            Hashing,
            DiFacts);
        ProjectIndexer = new ProjectIndexer(Compiler, CompilationIndexer);
        MapWriter = new MapWriter(NdJson, Paths, DiFactsWriter);
        Renderer = new MapRenderer(Paths, XmlDocumentation);
        Aggregator = new SolutionAggregator(Hashing);
        SnapshotWriter = new SnapshotWriter(NdJson, Paths, Renderer, MapWriter);
        Consistency = new SnapshotConsistency();
        Installers = new AgentsInstallerFactory(Paths, Hashing, NdJson);
        Assets = new EmbeddedAssets();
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
