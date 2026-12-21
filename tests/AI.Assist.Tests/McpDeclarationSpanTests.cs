using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The span contract of a session: every answer that names a declaration reports the same span as a
/// line of <c>symbols.ndjson</c>, which is the span of the declaration itself and not the span of its
/// name. The card of <c>get_symbol</c> is the card of the compiled map of the same session, so it is
/// the reference the other tools are compared with.
/// </summary>
public class McpDeclarationSpanTests : IDisposable
{
    private const string Source =
        "namespace Fresh\n"
        + "{\n"
        + "    /// <summary>Contract.</summary>\n"
        + "    public interface IThing\n"
        + "    {\n"
        + "        /// <summary>Does it.</summary>\n"
        + "        string Do(string value);\n"
        + "    }\n"
        + "\n"
        + "    /// <summary>An implementation.</summary>\n"
        + "    public sealed class Thing : IThing\n"
        + "    {\n"
        + "        private int _first, _second;\n"
        + "\n"
        + "        /// <inheritdoc/>\n"
        + "        public string Do(string value)\n"
        + "        {\n"
        + "            var text = \"hi \" + value;\n"
        + "            return text;\n"
        + "        }\n"
        + "\n"
        + "        /// <summary>Runs it.</summary>\n"
        + "        public int Use()\n"
        + "        {\n"
        + "            var thing = new Thing();\n"
        + "            return thing.Do(\"x\").Length;\n"
        + "        }\n"
        + "\n"
        + "        /// <summary>A nested type.</summary>\n"
        + "        public sealed class Inner\n"
        + "        {\n"
        + "            /// <summary>Id.</summary>\n"
        + "            public int Id => 1;\n"
        + "        }\n"
        + "    }\n"
        + "}\n";

    private const string DoId = "M:Fresh.Thing.Do(System.String)~System.String";
    private const string ContractId = "M:Fresh.IThing.Do(System.String)~System.String";
    private const string ThingId = "T:Fresh.Thing";

    private readonly List<string> _roots = new();

    [Fact]
    public void ShouldReportTheDeclarationSpanInTheCardOfAPosition()
    {
        var (symbols, _, root) = Loaded();
        var line = LineOf(root, "public string Do(string value)");

        // The caret sits on the name Do of Thing, and the card is the declaration of Thing.Do: its
        // span is the whole method, exactly as a line of symbols.ndjson spells it.
        var at = symbols.At("Hello.cs", line, 23);

        at.Symbol.ShouldNotBeNull();
        at.Symbol!.Id.ShouldBe(DoId);
        at.Symbol.Span.ShouldBe(MapSpan(symbols, DoId));
        at.Symbol.Spans.ShouldBe([MapSpan(symbols, DoId)]);

        at.Enclosing.ShouldNotBeNull();
        at.Enclosing!.Id.ShouldBe(ThingId);
        at.Enclosing.Span.ShouldBe(MapSpan(symbols, ThingId));
    }

    [Fact]
    public void ShouldReportTheDeclarationSpanOfEveryMemberOfAType()
    {
        var (symbols, semantic, _) = Loaded();

        var members = semantic.Members(ThingId, 50);

        members.Tier.ShouldBe(SessionTiers.Compilation, members.Reason);
        members.Members.ShouldNotBeEmpty();
        foreach (var member in members.Members)
        {
            member.Span.ShouldBe(MapSpan(symbols, member.Id), member.Id);
        }

        // A field declaration of several variables carries the span of the declaration for each
        // variable, which is what the map records.
        members.Members.Single(member => member.Name == "_second").Span
            .ShouldBe(members.Members.Single(member => member.Name == "_first").Span);
    }

    [Fact]
    public void ShouldReportTheDeclarationSpanOfEveryEntryOfAnOutline()
    {
        var (symbols, _, _) = Loaded();

        var outline = symbols.Outline("Hello.cs", 50);

        outline.Tier.ShouldBe(SessionTiers.Compilation, outline.Reason);
        outline.Entries.ShouldNotBeEmpty();
        foreach (var entry in outline.Entries)
        {
            entry.Span.ShouldBe(MapSpan(symbols, entry.Id), entry.Id);
        }
    }

    [Fact]
    public void ShouldReportTheDeclarationSpanOfADerivedType()
    {
        var (symbols, _, _) = Loaded();

        var hierarchy = symbols.Hierarchy("T:Fresh.IThing", 50);

        var derived = hierarchy.DerivedTypes.Single(entry => entry.Id == ThingId);
        derived.Span.ShouldBe(MapSpan(symbols, ThingId));
    }

    [Fact]
    public void ShouldReportTheDeclarationSpanOfAnImplementation()
    {
        var (symbols, semantic, _) = Loaded();

        var overrides = semantic.Overrides(ContractId);

        var implementation = overrides.Entries.Single(entry => entry.Id == DoId);
        implementation.Span.ShouldBe(MapSpan(symbols, DoId));
    }

    [Fact]
    public void ShouldReportTheDeclarationSpanInAResolvedCardAndTheTypeOfAnExpression()
    {
        var (symbols, semantic, root) = Loaded();

        // The caret sits on IThing of the base list, and the symbol bound there is the type itself.
        var line = LineOf(root, "public sealed class Thing : IThing");
        var resolved = semantic.Resolve("Hello.cs", line, 36);
        resolved.Symbol.ShouldNotBeNull();
        resolved.Symbol!.Id.ShouldBe("T:Fresh.IThing");
        resolved.Symbol.Span.ShouldBe(MapSpan(symbols, "T:Fresh.IThing"));

        // The type of new Thing() is declared in this repository, so the answer names the span of the
        // declaration of that type, the same span the map carries.
        var use = LineOf(root, "var thing = new Thing();");
        var type = semantic.Type("Hello.cs", use, 25);
        type.TypeId.ShouldBe(ThingId);
        type.DeclaredAt.ShouldBe(MapSpan(symbols, ThingId));
    }

    private static string MapSpan(ISymbolQuery symbols, string id)
    {
        var card = symbols.Get(id);
        card.Tier.ShouldBe(SessionTiers.Compilation, card.Reason);
        card.Symbol.ShouldNotBeNull(id);
        return card.Symbol!.Span;
    }

    private static int LineOf(string root, string text)
    {
        var lines = File.ReadAllLines(Path.Combine(root, "Hello.cs"));
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].Contains(text, StringComparison.Ordinal))
            {
                return i + 1;
            }
        }

        throw new InvalidOperationException("The line was not found: " + text);
    }

    private (ISymbolQuery Symbols, IRoslynQuery Semantic, string Root) Loaded()
    {
        var root = Path.Combine(Path.GetTempPath(), "ai-assist-span-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        _roots.Add(root);
        File.WriteAllText(
            Path.Combine(root, "Fresh.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n"
            + "  <PropertyGroup>\n"
            + "    <TargetFramework>net11.0</TargetFramework>\n"
            + "    <Nullable>enable</Nullable>\n"
            + "    <ImplicitUsings>disable</ImplicitUsings>\n"
            + "  </PropertyGroup>\n"
            + "</Project>\n");
        File.WriteAllText(Path.Combine(root, "Hello.cs"), Source);

        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new ProjectQuery(new MsBuild()));
        var loaded = session.Load("Fresh", CancellationToken.None);
        loaded.Tier.ShouldBe(SessionTiers.Compilation, loaded.Reason);

        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));
        return (symbols, new RoslynQuery(services, session, symbols), root);
    }

    public void Dispose()
    {
        foreach (var root in _roots)
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
                // A compiled file may still be held on Windows; a leftover directory is harmless.
            }
        }

        _roots.Clear();
    }
}
