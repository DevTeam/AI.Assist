using System;
using System.IO;
using System.Linq;
using System.Threading;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The answer budget: how many characters of one answer, and what an answer says when that is what cut
/// it. The count of records and the size of the text are two different bounds, and an answer that only
/// honoured the first one would still be able to spend the context of a client on a page it cannot read.
/// </summary>
public class ResponseBudgetTests : IDisposable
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

    private readonly System.Collections.Generic.List<string> _roots = new();

    [Fact]
    public void ShouldCutAPageByItsCharactersAndNotOnlyByItsCount()
    {
        // A limit of fifty records would return every member of the type; the budget cuts the page
        // before it, and the answer names the budget as the reason.
        var query = Loaded(new ResponseBudget(1000));

        var result = query.Outline("Many.cs", 50);

        result.Entries.Length.ShouldBeLessThan(9);
        result.Entries.ShouldNotBeEmpty();
        result.Truncated.ShouldBeTrue();
        result.CutBy.ShouldBe("budget");
        result.NextCursor.ShouldNotBeNull();
    }

    [Fact]
    public void ShouldSayThatTheCountCutTheAnswerWhenTheBudgetIsGenerous()
    {
        var query = Loaded(new ResponseBudget(1_000_000));

        var result = query.Outline("Many.cs", 3);

        result.Entries.Length.ShouldBe(3);
        result.Truncated.ShouldBeTrue();
        result.CutBy.ShouldBe("count");
    }

    [Fact]
    public void ShouldSayNothingWasCutWhenTheAnswerFits()
    {
        var query = Loaded(new ResponseBudget(1_000_000));

        var result = query.Outline("Many.cs", 50);

        result.Truncated.ShouldBeFalse();
        result.CutBy.ShouldBeEmpty();
        result.NextCursor.ShouldBeNull();
    }

    [Fact]
    public void ShouldContinueABudgetCutAnswerWithoutRepeatingOrSkipping()
    {
        var query = Loaded(new ResponseBudget(1000));

        var first = query.Outline("Many.cs", 50);
        var seen = first.Entries.Select(entry => entry.Name).ToList();
        var cursor = first.NextCursor;

        // Every page continues after the last record received, so the pages together name the file
        // exactly once, whatever cut each of them.
        while (cursor != null)
        {
            var next = query.Outline("Many.cs", 50, cursor);
            seen.AddRange(next.Entries.Select(entry => entry.Name));
            cursor = next.NextCursor;
        }

        seen.Count.ShouldBe(9);
        seen.Distinct(StringComparer.Ordinal).Count().ShouldBe(9);
    }

    [Fact]
    public void ShouldAlwaysFitTheFirstRecordOfAnAnswer()
    {
        // A budget smaller than one record would otherwise produce a page that holds nothing and a
        // cursor that continues from nowhere: the answer would be unreadable and endless at once.
        var budget = new ResponseBudget(ResponseBudget.Minimum);

        var query = Loaded(budget);

        var result = query.Outline("Many.cs", 50);
        result.Entries.ShouldNotBeEmpty();
        result.NextCursor.ShouldNotBeNull();
    }

    [Fact]
    public void ShouldUseTheDefaultForABudgetBelowTheMinimum()
    {
        new ResponseBudget(10).Characters.ShouldBe(ResponseBudget.Default);
        new ResponseBudget(ResponseBudget.Minimum).Characters.ShouldBe(ResponseBudget.Minimum);
    }

    [Fact]
    public void ShouldMeasureWhatEachRecordCosts()
    {
        // The budget is never below the minimum, so a case has to be sized against that minimum: three
        // short records fit, and a record of six hundred characters lets only one of its kind in.
        var budget = new ResponseBudget(ResponseBudget.Minimum);

        budget.Fit(new[] { "aaaa", "bbbb", "cccc" }, text => text.Length).ShouldBe(3);
        budget.Fit(new[] { new string('a', 600), new string('b', 600) }, text => text.Length).ShouldBe(1);
        budget.Fit(Array.Empty<string>(), text => text.Length).ShouldBe(0);
    }

    private ISymbolQuery Loaded(IResponseBudget budget)
    {
        var root = Path.Combine(Path.GetTempPath(), "ai-assist-budget-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(root);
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
        var loaded = session.Load("Big", CancellationToken.None);
        loaded.Tier.ShouldBe(SessionTiers.Compilation, loaded.Reason);

        return new SymbolQuery(services, session, new MapIndex(root, services), budget);
    }

    public void Dispose()
    {
        foreach (var root in _roots)
        {
            try
            {
                System.IO.Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
                // A compiled file may still be held on Windows; a leftover directory is harmless.
            }
        }

        _roots.Clear();
    }
}
