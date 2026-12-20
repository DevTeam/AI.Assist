using System.Text;
using AI.Assist.Abstractions;
using AI.Assist.Common;

namespace AI.Assist.Tests;

/// <summary>
/// The format a container generator writes and the map reads. The tests pin the bytes, because the
/// format is a contract between two repositories: a reader built from these tests must accept what a
/// writer built from them produced, down to the order of the lines.
/// </summary>
public class DiFactsTests
{
    private readonly TestServices _services = new TestServices();

    private DiFactsWriter Writer => new DiFactsWriter(_services.NdJson, _services.Hashing);

    /// <summary>The example of the contract: one composition, one root, one binding, one edge.</summary>
    private static DiFacts Example()
    {
        var facts = new DiFacts
        {
            GeneratorVersion = "2.5.11",
            Assembly = "Sample.App"
        };

        facts.Setups.Add(new DiSetup { Composition = "Sample.App.Composition" });
        facts.Roots.Add(new DiRoot
        {
            Composition = "Sample.App.Composition",
            Name = "Root",
            Type = "Sample.App.IFoo",
            IsPublic = true,
            Args = 0
        });
        facts.Bindings.Add(new DiBinding
        {
            Composition = "Sample.App.Composition",
            Id = 1,
            Contracts = new[] { "Sample.App.IFoo" },
            Tag = null,
            Lifetime = "Singleton",
            Implementation = "Sample.App.Foo",
            Source = "constructor"
        });
        facts.Edges.Add(new DiEdge
        {
            Composition = "Sample.App.Composition",
            Consumer = "Sample.App.Foo",
            Injection = "Sample.App.IBar",
            Tag = null,
            Dependency = "Sample.App.Bar",
            Position = 0
        });

        return facts;
    }

    [Fact]
    public void ShouldWriteTheRecordsOfTheContractInOrdinalOrder()
    {
        // When
        var text = Writer.Render(Example());

        // Then
        var lines = text.Split('\n');
        lines.Length.ShouldBe(6);
        lines[0].ShouldStartWith("{\"kind\":\"meta\",\"schema\":1,\"generator\":\"Pure.DI\"");
        lines[1].ShouldBe("{\"kind\":\"binding\",\"composition\":\"Sample.App.Composition\",\"id\":1,\"contracts\":[\"Sample.App.IFoo\"],\"tag\":null,\"lifetime\":\"Singleton\",\"implementation\":\"Sample.App.Foo\",\"source\":\"constructor\"}");
        lines[2].ShouldBe("{\"kind\":\"edge\",\"composition\":\"Sample.App.Composition\",\"consumer\":\"Sample.App.Foo\",\"injection\":\"Sample.App.IBar\",\"tag\":null,\"dependency\":\"Sample.App.Bar\",\"position\":0}");
        lines[3].ShouldBe("{\"kind\":\"root\",\"composition\":\"Sample.App.Composition\",\"name\":\"Root\",\"type\":\"Sample.App.IFoo\",\"isPublic\":true,\"args\":0}");
        lines[4].ShouldBe("{\"kind\":\"setup\",\"composition\":\"Sample.App.Composition\"}");
    }

    [Fact]
    public void ShouldWriteOnlyMetaWhenThereIsNoComposition()
    {
        // Given
        var facts = new DiFacts { GeneratorVersion = "2.5.11", Assembly = "Sample.App" };

        // When
        var text = Writer.Render(facts);

        // Then
        var lines = text.Split('\n');
        lines.Length.ShouldBe(2);
        lines[0].ShouldContain("\"kind\":\"meta\"");
        lines[0].ShouldContain("\"setups\":0");
        text.ShouldEndWith("\n");
    }

    [Fact]
    public void ShouldPutTheFingerprintOfTheRecordsIntoTheMetaLine()
    {
        // Given
        var facts = Example();

        // When
        var meta = Writer.MetaOf(Writer.Render(facts));

        // Then
        meta.Schema.ShouldBe(1);
        meta.Generator.ShouldBe("Pure.DI");
        meta.GeneratorVersion.ShouldBe("2.5.11");
        meta.Assembly.ShouldBe("Sample.App");
        meta.Setups.ShouldBe(1);
        meta.Fingerprint.Length.ShouldBe(64);
    }

    [Fact]
    public void ShouldProduceTheSameBytesForTheSameFacts()
    {
        using var repo = new TempRepo();
        var first = repo.PathOf("one/di.ndjson");
        var second = repo.PathOf("two/di.ndjson");

        Writer.Write(first, Example());
        Writer.Write(second, Example());

        File.ReadAllBytes(first).ShouldBe(File.ReadAllBytes(second));
    }

    [Fact]
    public void ShouldWriteUtf8WithoutBomAndWithLfOnly()
    {
        using var repo = new TempRepo();
        var path = repo.PathOf("obj/ai/Sample/di.ndjson");

        Writer.Write(path, Example());

        var bytes = File.ReadAllBytes(path);
        bytes[0].ShouldNotBe((byte)0xEF);
        Encoding.UTF8.GetString(bytes).ShouldNotContain("\r");
    }

    [Fact]
    public void ShouldReadTheRecordsBackByKind()
    {
        using var repo = new TempRepo();
        var path = repo.PathOf("di.ndjson");
        Writer.Write(path, Example());

        var result = Writer.Read(path, "Sample.App");

        result.Found.ShouldBeTrue();
        result.Accepted.ShouldBeTrue();
        result.Reason.ShouldBeEmpty();
        result.Facts.Setups.Count.ShouldBe(1);
        result.Facts.Roots.Count.ShouldBe(1);
        result.Facts.Bindings.Count.ShouldBe(1);
        result.Facts.Edges.Count.ShouldBe(1);
        result.Facts.Diagnostics.Count.ShouldBe(0);
        result.Facts.Roots[0].Type.ShouldBe("Sample.App.IFoo");
        result.Facts.Bindings[0].Contracts.ShouldBe(new[] { "Sample.App.IFoo" });
        result.Facts.Bindings[0].Tag.ShouldBeNull();
        result.Facts.Edges[0].Position.ShouldBe(0);
    }

    [Fact]
    public void ShouldKeepATagAndAnAnonymousRoot()
    {
        // Given
        var facts = new DiFacts { Assembly = "Sample.App" };
        facts.Roots.Add(new DiRoot { Composition = "C", Name = string.Empty, Type = "T", IsPublic = false, Args = 2 });
        facts.Bindings.Add(new DiBinding { Composition = "C", Id = 7, Contracts = new[] { "A" }, Tag = "orders", Lifetime = "PerBlock", Implementation = "B", Source = "factory" });

        // When
        var result = Writer.Parse(Writer.Render(facts), "Sample.App");

        // Then
        result.Facts.Roots[0].Name.ShouldBeEmpty();
        result.Facts.Roots[0].IsPublic.ShouldBeFalse();
        result.Facts.Roots[0].Args.ShouldBe(2);
        result.Facts.Bindings[0].Tag.ShouldBe("orders");
    }

    [Fact]
    public void ShouldReadMissingFileAsMissingAndNotAsAProblem()
    {
        using var repo = new TempRepo();

        var result = Writer.Read(repo.PathOf("nothing/di.ndjson"), "Sample.App");

        result.Found.ShouldBeFalse();
        result.Accepted.ShouldBeFalse();
        result.Reason.ShouldBeEmpty();
        result.Facts.IsEmpty.ShouldBeTrue();
    }

    [Fact]
    public void ShouldRefuseAnotherSchema()
    {
        var text = "{\"kind\":\"meta\",\"schema\":2,\"generator\":\"Pure.DI\",\"generatorVersion\":\"2.5.11\",\"assembly\":\"Sample.App\",\"fingerprint\":\"x\",\"setups\":0}\n";

        var result = Writer.Parse(text, "Sample.App");

        result.Found.ShouldBeTrue();
        result.Accepted.ShouldBeFalse();
        result.Reason.ShouldContain("schema 2");
        result.Facts.IsEmpty.ShouldBeTrue();
    }

    [Fact]
    public void ShouldRefuseTheFactsOfAnotherAssembly()
    {
        var text = Writer.Render(Example());

        var result = Writer.Parse(text, "Other.App");

        result.Found.ShouldBeTrue();
        result.Accepted.ShouldBeFalse();
        result.Reason.ShouldContain("Sample.App");
        result.Reason.ShouldContain("Other.App");
    }

    [Fact]
    public void ShouldRefuseTheFactsOfAnotherGenerator()
    {
        var text = Writer.Render(Example())
            .Replace("\"generator\":\"Pure.DI\"", "\"generator\":\"OtherContainer\"", StringComparison.Ordinal);

        var result = Writer.Parse(text, "Sample.App");

        result.Found.ShouldBeTrue();
        result.Accepted.ShouldBeFalse();
        result.Reason.ShouldContain("OtherContainer");
        result.Reason.ShouldContain(IDiFactsSchema.Generator);
        result.Facts.IsEmpty.ShouldBeTrue();
    }

    [Fact]
    public void ShouldRefuseAFileWithoutAMetaLine()
    {
        var result = Writer.Parse("{\"kind\":\"setup\",\"composition\":\"C\"}\n", "Sample.App");

        result.Found.ShouldBeTrue();
        result.Accepted.ShouldBeFalse();
        result.Reason.ShouldContain("meta");
    }
}
