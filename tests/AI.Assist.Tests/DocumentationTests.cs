using System;
using System.Linq;
using AI.Assist.Abstractions;
using AI.Assist.Core;

namespace AI.Assist.Tests;

/// <summary>
/// Checks what the map makes of an XML comment: the model never sees the XML of a comment, so the
/// comment has to become one description that names its parameters, its result and its exceptions, and
/// the declarations it points at have to become edges a reader can follow.
/// </summary>
public class DocumentationTests
{
    private const string Source = """
        namespace Sample.Core;

        /// <summary>A formatter that prints an order.</summary>
        /// <remarks>
        ///   Holds nothing between calls, so one instance serves the whole application.
        /// </remarks>
        public interface IOrderFormatter
        {
            /// <summary>Formats an order.</summary>
            /// <param name="order">The order to print.</param>
            /// <returns>The text of the order.</returns>
            /// <exception cref="System.ArgumentNullException">When <paramref name="order"/> is null.</exception>
            string Format(Order order);
        }

        /// <summary>An order: a set of lines and their total.</summary>
        public sealed class Order
        {
            /// <summary>The number of lines in the order.</summary>
            public int Count => 0;
        }

        /// <summary>Prints an order as plain text. See <see cref="Order"/> and <see cref="IOrderFormatter"/>.</summary>
        public sealed class TextOrderFormatter : IOrderFormatter
        {
            /// <inheritdoc/>
            public string Format(Order order) => string.Empty;
        }
        """;

    [Fact]
    public void ShouldDescribeAParameterAResultAndAThrownException()
    {
        using var repo = new TempRepo();
        var result = IndexerTests.Index(repo, Source);

        var format = IndexerTests.Find(result, "M:Sample.Core.IOrderFormatter.Format(Sample.Core.Order)~System.String");
        format.ShouldNotBeNull();
        format!.Documentation.ShouldStartWith("Formats an order.");
        format.Documentation.ShouldContain("Params: order — The order to print.");
        format.Documentation.ShouldContain("Returns: The text of the order.");
        format.Documentation.ShouldContain("Throws: ArgumentNullException — When order is null.");
    }

    [Fact]
    public void ShouldKeepTheSummaryOfAShortCommentShort()
    {
        using var repo = new TempRepo();
        var result = IndexerTests.Index(repo, Source);

        var count = IndexerTests.Find(result, "P:Sample.Core.Order.Count");
        count.ShouldNotBeNull();

        // A comment that says one thing renders as exactly that thing: a label would only add noise.
        count!.Documentation.ShouldBe("The number of lines in the order.");
    }

    [Fact]
    public void ShouldCollapseTheWhitespaceOfAMultiLineSection()
    {
        using var repo = new TempRepo();
        var result = IndexerTests.Index(repo, Source);

        var formatter = IndexerTests.Find(result, "T:Sample.Core.IOrderFormatter");
        formatter.ShouldNotBeNull();
        formatter!.Documentation.ShouldContain("Remarks: Holds nothing between calls, so one instance serves the whole application.");
        formatter.Documentation.ShouldNotContain("\n");
    }

    [Fact]
    public void ShouldTakeTheDocumentationOfTheMemberItOverrides()
    {
        using var repo = new TempRepo();
        var result = IndexerTests.Index(repo, Source);

        // The implementation says only <inheritdoc/>; left unresolved, the map would claim that a
        // documented contract is implemented by undocumented code.
        var inherited = IndexerTests.Find(result, "M:Sample.Core.TextOrderFormatter.Format(Sample.Core.Order)~System.String");
        inherited.ShouldNotBeNull();
        inherited!.Documentation.ShouldStartWith("Formats an order.");
        inherited.Documentation.ShouldContain("Returns: The text of the order.");
    }

    [Fact]
    public void ShouldNotClaimToKnowWhatAnEmptyCommentSays()
    {
        using var repo = new TempRepo();
        var result = IndexerTests.Index(repo, Source + "\npublic sealed class Undocumented { public void Run() { } }\n");

        var run = IndexerTests.Find(result, "M:Sample.Core.Undocumented.Run");
        run.ShouldNotBeNull();
        run!.Documentation.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldLinkTheDeclarationsACommentNames()
    {
        using var repo = new TempRepo();
        var result = IndexerTests.Index(repo, Source);

        // The comment of a fully documented contract names two types that the body of the file may not
        // mention at all; a reader of the map has to be able to follow them.
        var formatter = IndexerTests.Find(result, "T:Sample.Core.TextOrderFormatter");
        formatter.ShouldNotBeNull();
        formatter!.Documentation.ShouldContain("See Order and IOrderFormatter.");
        formatter.Documentation.ShouldNotContain("T:Sample.Core.Order");

        formatter.Dependencies.ShouldContain("T:Sample.Core.Order");
        formatter.Dependencies.ShouldContain("T:Sample.Core.IOrderFormatter");
    }

    [Fact]
    public void ShouldNotLinkATypeTheMapCannotDescribe()
    {
        using var repo = new TempRepo();
        var result = IndexerTests.Index(repo, Source);

        // ArgumentNullException is a framework type: it is not a declaration of any map, so an edge to
        // it would promise a neighbouring entry that does not exist.
        var format = IndexerTests.Find(result, "M:Sample.Core.IOrderFormatter.Format(Sample.Core.Order)~System.String");
        format.ShouldNotBeNull();
        format!.Dependencies.ShouldNotContain("T:System.ArgumentNullException");
    }

    [Fact]
    public void ShouldDescribeTheFileByItsDocumentedType()
    {
        using var repo = new TempRepo();
        var result = IndexerTests.Index(repo, Source + "\n/// <summary>An internal helper.</summary>\ninternal sealed class Helper { }\n");

        var card = result.Files.Single();
        card.Summary.ShouldBe("A formatter that prints an order.");
    }

    [Fact]
    public void ShouldSurviveAMalformedComment()
    {
        // A comment is code a person types: half a tag must not take the map of the whole project down.
        var documentation = XmlDocumentation.Read("<member name=\"T:Demo.Broken\"><summary>Half a <see cref=\"T:Demo\"");

        documentation.Summary.ShouldBe("Half a");
        documentation.References.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldReadThePartsOfACommentWithoutATypeSymbol()
    {
        var documentation = XmlDocumentation.Read(
            "<member name=\"M:Demo.Run(System.Int32)\">\n"
            + "  <summary>Runs &lt;it&gt; &amp; returns a value.</summary>\n"
            + "  <typeparam name=\"T\">The item.</typeparam>\n"
            + "  <param name=\"count\">How many.</param>\n"
            + "  <value>Unused here.</value>\n"
            + "  <example><code>Run(1);</code></example>\n"
            + "</member>");

        documentation.Summary.ShouldBe("Runs <it> & returns a value.");
        documentation.Parameters.Single().Name.ShouldBe("count");
        documentation.Parameters.Single().Text.ShouldBe("How many.");
        documentation.TypeParameters.Single().Name.ShouldBe("T");
        documentation.Example.ShouldBe("Run(1);");

        var rendered = documentation.Render();
        rendered.ShouldStartWith("Runs <it> & returns a value.");
        rendered.ShouldContain("Type params: T — The item.");
        rendered.ShouldContain("Example: Run(1);");
    }

    [Fact]
    public void ShouldNameACrefByItsSimpleName()
    {
        XmlDocumentation.DisplayName("T:Sample.Core.Order`1").ShouldBe("Order");
        XmlDocumentation.DisplayName("M:Sample.Core.Order.Add(Sample.Core.Line)").ShouldBe("Add");
        XmlDocumentation.DisplayName("!:Nope").ShouldBeEmpty();
        XmlDocumentation.DisplayName(string.Empty).ShouldBeEmpty();
    }

    [Fact]
    public void ShouldBoundTheLengthOfOneDescription()
    {
        // The map is read in a prompt: one long comment may not crowd out the rest of the project.
        var text = new string('x', DocumentationInfo.MaxLength * 2);
        var documentation = XmlDocumentation.Read("<member name=\"T:Demo.Long\"><summary>" + text + "</summary></member>");

        var rendered = documentation.Render();
        rendered.Length.ShouldBe(DocumentationInfo.MaxLength);
        rendered.ShouldEndWith("...");
    }

    [Fact]
    public void ShouldPutTheDescriptionOfATypeIntoTheRenderedMap()
    {
        using var repo = new TempRepo();
        var result = IndexerTests.Index(repo, Source);
        var map = new SolutionMap { Revision = "local" };
        map.Projects.Add(result);
        foreach (var symbol in result.Symbols)
        {
            map.Symbols.Add(new SolutionSymbol(
                symbol.Id,
                symbol.Project,
                symbol.File,
                symbol.Signature,
                symbol.Kind,
                symbol.Span,
                symbol.Documentation,
                new[] { symbol.Project },
                symbol.UsedBy));
        }

        var rendered = new MapRenderer(MapSchema.MapBudget).Render(map);
        var line = rendered.Text.Split('\n').Single(text => text.Contains("T:Sample.Core.TextOrderFormatter", StringComparison.Ordinal));
        line.ShouldContain("Prints an order as plain text.");
    }
}
