using System.Text.Encodings.Web;
using System.Text.Json;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The answer budget of a session: <c>--budget</c> bounds the text of one answer, so the characters of
/// the envelope around the records count as well as the records themselves. An answer cut by the
/// budget is measured the way the tool serializes it for the client.
/// </summary>
public class McpAnswerBudgetTests : IDisposable
{
    private const string Source =
        "namespace Big\n"
        + "{\n"
        + "    public sealed class Many\n"
        + "    {\n"
        + "        public int First() => 1;\n"
        + "        public int Second() => 2;\n"
        + "        public int Third() => 3;\n"
        + "        public int Fourth() => 4;\n"
        + "        public int Fifth() => 5;\n"
        + "        public int Sixth() => 6;\n"
        + "        public int Seventh() => 7;\n"
        + "        public int Eighth() => 8;\n"
        + "    }\n"
        + "}\n";

    private const int Budget = ResponseBudget.Minimum;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly List<string> _roots = new();

    [Fact]
    public void ShouldBoundTheWholeAnswerOfASearchByItsBudget()
    {
        var (symbols, _, _) = Loaded(Budget);

        var result = symbols.Find("t", 50);

        result.Truncated.ShouldBeTrue();
        result.CutBy.ShouldBe("budget");
        Measure(result).ShouldBeLessThanOrEqualTo(Budget);
    }

    [Fact]
    public void ShouldBoundEveryPageOfASearchByItsBudgetWithoutLosingARecord()
    {
        var (symbols, _, _) = Loaded(Budget);
        var (all, _, _) = Loaded(1_000_000);
        var expected = all.Find("t", 50).Symbols.Select(symbol => symbol.Id).ToList();
        expected.Count.ShouldBeGreaterThan(1);

        var walked = new List<string>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = symbols.Find("t", 50, cursor);
            Measure(page).ShouldBeLessThanOrEqualTo(Budget);
            walked.AddRange(page.Symbols.Select(symbol => symbol.Id));
            cursor = page.NextCursor;
            pages++;
        }
        while (cursor != null);

        pages.ShouldBeGreaterThan(1);
        walked.ShouldBe(expected);
    }

    [Fact]
    public void ShouldBoundTheWholeAnswerOfTheMembersOfATypeByItsBudget()
    {
        var (_, semantic, _) = Loaded(Budget);

        var result = semantic.Members("T:Big.Many", 50);

        result.Truncated.ShouldBeTrue();
        result.CutBy.ShouldBe("budget");
        Measure(result).ShouldBeLessThanOrEqualTo(Budget);
    }

    private static int Measure<T>(T answer) => JsonSerializer.Serialize(answer, Json).Length;

    private (ISymbolQuery Symbols, IRoslynQuery Semantic, string Root) Loaded(int budget)
    {
        var root = Path.Combine(Path.GetTempPath(), "ai-assist-answer-budget-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        _roots.Add(root);
        File.WriteAllText(
            Path.Combine(root, "Big.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n"
            + "  <PropertyGroup>\n"
            + "    <TargetFramework>net11.0</TargetFramework>\n"
            + "    <Nullable>enable</Nullable>\n"
            + "    <ImplicitUsings>disable</ImplicitUsings>\n"
            + "  </PropertyGroup>\n"
            + "</Project>\n");
        File.WriteAllText(Path.Combine(root, "Many.cs"), Source);

        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new ProjectQuery(new MsBuild()));
        session.Load("Big", CancellationToken.None).Tier.ShouldBe(SessionTiers.Compilation);

        var symbols = new SymbolQuery(services, session, new MapIndex(root, services), new ResponseBudget(budget));
        return (symbols, new RoslynQuery(services, session, symbols, new ResponseBudget(budget)), root);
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
