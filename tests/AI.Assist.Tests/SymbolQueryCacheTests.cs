using System.Collections;
using System.Reflection;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The index cache of a session over declarations. A session lives as long as its MCP client, and every
/// reload of a project changes the generation; an index built from the text as it was is unreachable
/// from that moment on and must not stay in the cache, or a long session grows with every write.
/// </summary>
public class SymbolQueryCacheTests : IDisposable
{
    private const string Source =
        "namespace Fresh\n"
        + "{\n"
        + "    public sealed class Hello\n"
        + "    {\n"
        + "        public string Text() => \"hi\";\n"
        + "    }\n"
        + "}\n";

    [Fact]
    public void ShouldKeepOneIndexPerProjectAcrossReloads()
    {
        var directory = new FreshDirectory("Fresh", Source);
        _directories.Add(directory);
        var (session, symbols) = Open(directory);

        symbols.Find("Hello", 50).Symbols.ShouldNotBeEmpty();
        CacheCount(symbols).ShouldBe(1);

        for (var generation = 1; generation <= 3; generation++)
        {
            Write(directory, Source + "\n// edited " + generation + "\n", generation);

            var reloaded = session.Load("Fresh", CancellationToken.None);
            reloaded.Tier.ShouldBe(SessionTiers.Compilation, reloaded.Reason);

            symbols.Find("Hello", 50).Symbols.ShouldNotBeEmpty();
            CacheCount(symbols).ShouldBeLessThanOrEqualTo(1);
        }

        CacheCount(symbols).ShouldBe(1);
    }

    [Fact]
    public void ShouldAnswerFromTheNewCompilationAfterAReload()
    {
        var directory = new FreshDirectory("Fresh", Source);
        _directories.Add(directory);
        var (session, symbols) = Open(directory);

        symbols.Find("Hello", 50).Symbols.ShouldNotBeEmpty();

        // The code gains a declaration, which an index of the previous text cannot know about. A cache
        // key that ignored the generation would keep answering with the old index.
        var closing = Source.LastIndexOf("}", StringComparison.Ordinal);
        var changed = Source.Substring(0, closing)
            + "    public sealed class Second\n"
            + "    {\n"
            + "    }\n"
            + Source.Substring(closing);
        Write(directory, changed, 1);

        var reloaded = session.Load("Fresh", CancellationToken.None);
        reloaded.Tier.ShouldBe(SessionTiers.Compilation, reloaded.Reason);

        var found = symbols.Find("Second", 50);

        found.Tier.ShouldBe(SessionTiers.Compilation, found.Reason);
        found.Symbols.Select(symbol => symbol.Id).ShouldContain("T:Fresh.Second");
        CacheCount(symbols).ShouldBe(1);
    }

    private static (WorkspaceSession Session, SymbolQuery Symbols) Open(FreshDirectory directory)
    {
        var services = new TestServices();
        var session = new WorkspaceSession(directory.Root, services, new ProjectQuery(new MsBuild()));
        var loaded = session.Load("Fresh", CancellationToken.None);
        loaded.Tier.ShouldBe(SessionTiers.Compilation, loaded.Reason);

        return (session, new SymbolQuery(services, session, new MapIndex(directory.Root, services)));
    }

    private static void Write(FreshDirectory directory, string source, int revision)
    {
        var path = Path.Combine(directory.Root, "Hello.cs");
        File.WriteAllText(path, source);

        // The length already changed; the time is set explicitly as well, so two writes of the same
        // length in one second still read as a change for the session.
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(revision));
    }

    /// <summary>
    /// The number of entries in the private cache of the query, read by reflection because the
    /// contract is about the memory it holds and not about a public member.
    /// </summary>
    private static int CacheCount(SymbolQuery symbols)
    {
        var field = typeof(SymbolQuery).GetField("_indexes", BindingFlags.Instance | BindingFlags.NonPublic);
        field.ShouldNotBeNull("SymbolQuery no longer holds the index cache field _indexes this test guards.");
        var cache = field!.GetValue(symbols);
        cache.ShouldNotBeNull();
        return ((ICollection)cache!).Count;
    }

    /// <summary>The directories this test created, removed when it is done with them.</summary>
    private readonly List<FreshDirectory> _directories = new();

    public void Dispose()
    {
        foreach (var directory in _directories)
        {
            directory.Dispose();
        }

        _directories.Clear();
    }

    /// <summary>A project of one source file, in a directory of its own.</summary>
    private sealed class FreshDirectory : IDisposable
    {
        private readonly string _root;

        public FreshDirectory(string name, string source)
        {
            _root = Path.Combine(Path.GetTempPath(), "ai-assist-cache-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            File.WriteAllText(
                Path.Combine(_root, name + ".csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\">\n"
                + "  <PropertyGroup>\n"
                + "    <TargetFramework>net11.0</TargetFramework>\n"
                + "    <Nullable>enable</Nullable>\n"
                + "    <ImplicitUsings>disable</ImplicitUsings>\n"
                + "  </PropertyGroup>\n"
                + "</Project>\n");
            File.WriteAllText(Path.Combine(_root, "Hello.cs"), source);
        }

        public string Root => _root;

        public void Dispose()
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (IOException)
            {
                // The compiler may still hold a file on Windows; a leftover directory is harmless.
            }
        }
    }
}
