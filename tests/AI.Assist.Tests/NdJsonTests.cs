using System.Text;
using AI.Assist.Abstractions;

namespace AI.Assist.Tests;

public class NdJsonTests
{
    private readonly TestServices _services = new TestServices();

    [Fact]
    public void ShouldWriteOneRecordPerLineInOrdinalOrder()
    {
        // Given
        using var repo = new TempRepo();
        var path = repo.PathOf("out/symbols.ndjson");
        var items = new[]
        {
            new FileCard { Path = "b/Two.cs" },
            new FileCard { Path = "a/One.cs" },
            new FileCard { Path = "A/Zero.cs" }
        };

        // When
        _services.NdJson.Write(path, items, (left, right) => string.CompareOrdinal(left.Path, right.Path), out var count);

        // Then
        count.ShouldBe(3);
        var lines = File.ReadAllLines(path);
        lines.Length.ShouldBe(3);
        lines[0].ShouldContain("A/Zero.cs");
        lines[1].ShouldContain("a/One.cs");
        lines[2].ShouldContain("b/Two.cs");
    }

    [Fact]
    public void ShouldWriteUtf8WithoutBomAndWithLfOnly()
    {
        // Given
        using var repo = new TempRepo();
        var path = repo.PathOf("out/files.ndjson");

        // When
        _services.NdJson.WriteText(path, "первая\r\nвторая\r\n");

        // Then
        var bytes = File.ReadAllBytes(path);
        bytes[0].ShouldNotBe((byte)0xEF);
        bytes[1].ShouldNotBe((byte)0xBB);
        Encoding.UTF8.GetString(bytes).ShouldBe("первая\nвторая\n");
    }

    [Fact]
    public void ShouldProduceIdenticalBytesForTheSameInput()
    {
        // Given
        using var repo = new TempRepo();
        var first = repo.PathOf("one/symbols.ndjson");
        var second = repo.PathOf("two/symbols.ndjson");
        var items = new[]
        {
            new SymbolEntry { Id = "T:B.B", Name = "B", Signature = "class B", Dependencies = new[] { "T:A.A" } },
            new SymbolEntry { Id = "T:A.A", Name = "A", Signature = "class A", Dependencies = Array.Empty<string>() }
        };

        // When
        _services.NdJson.Write(first, items, (left, right) => string.CompareOrdinal(left.Id, right.Id), out _);
        _services.NdJson.Write(second, items, (left, right) => string.CompareOrdinal(left.Id, right.Id), out _);

        // Then
        File.ReadAllBytes(first).ShouldBe(File.ReadAllBytes(second));
    }

    [Fact]
    public void ShouldRoundTripARecord()
    {
        // Given
        using var repo = new TempRepo();
        var path = repo.PathOf("symbols.ndjson");
        var entry = new SymbolEntry
        {
            Id = "M:Sample.Core.Order.Total",
            Name = "Total",
            Namespace = "Sample.Core",
            Kind = "property",
            Signature = "public decimal Total { get; }",
            Accessibility = "public",
            File = "samples/Sample.Core/Order.cs",
            Span = "12:5-12:40",
            Project = "Sample.Core",
            Dependencies = new[] { "T:Sample.Core.Line" },
            UsedBy = new[] { "M:Sample.Core.Report.Sum" },
            Documentation = "The sum of the lines.",
            IsObsolete = false,
            Hash = "abc"
        };

        // When
        _services.NdJson.Write(path, new[] { entry }, (left, right) => string.CompareOrdinal(left.Id, right.Id), out _);
        var read = _services.NdJson.Read<SymbolEntry>(path);

        // Then
        read.Length.ShouldBe(1);
        read[0].Id.ShouldBe(entry.Id);
        read[0].Dependencies.ShouldBe(new[] { "T:Sample.Core.Line" });
        read[0].UsedBy.ShouldBe(new[] { "M:Sample.Core.Report.Sum" });
        read[0].Span.ShouldBe("12:5-12:40");
    }

    [Fact]
    public void ShouldKeepIdentifiersReadableInTheFile()
    {
        // Given
        using var repo = new TempRepo();
        var path = repo.PathOf("symbols.ndjson");

        // When
        _services.NdJson.Write(path, new[] { new SymbolEntry { Id = "T:Sample.Имя+Inner", Signature = "class Имя" } }, (_, _) => 0, out _);

        // Then
        repo.Read("symbols.ndjson").ShouldContain("Sample.Имя+Inner");
        repo.Read("symbols.ndjson").ShouldNotContain("\\u");
    }

    [Fact]
    public void ShouldLeaveAFileWithTheSameContentUntouched()
    {
        // Given
        using var repo = new TempRepo();
        var path = repo.PathOf("out/same.ndjson");
        _services.NdJson.WriteText(path, "first\nsecond\n");
        var bytes = File.ReadAllBytes(path);
        var writtenAt = File.GetLastWriteTimeUtc(path);

        // When
        Thread.Sleep(1200);
        _services.NdJson.WriteText(path, "first\r\nsecond\r\n");

        // Then
        // The line endings normalize to the same bytes, so there is nothing to write and the file keeps
        // its modification time; a snapshot republished by every build must not churn tracked files.
        File.GetLastWriteTimeUtc(path).ShouldBe(writtenAt);
        File.ReadAllBytes(path).ShouldBe(bytes);

        // When
        _services.NdJson.WriteText(path, "changed\n");

        // Then
        File.ReadAllBytes(path).ShouldNotBe(bytes);
    }

    [Fact]
    public void ShouldReadMissingFileAsEmpty()
    {
        using var repo = new TempRepo();
        _services.NdJson.Read<FileCard>(repo.PathOf("nothing.ndjson")).ShouldBeEmpty();
    }
}

public class HashingTests
{
    private readonly TestServices _services = new TestServices();

    [Fact]
    public void ShouldHashWithLowercaseHex()
    {
        _services.Hashing.Sha256("abc").ShouldBe("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
    }

    [Fact]
    public void ShouldNotDependOnTheOrderOfInput()
    {
        var first = _services.Hashing.OfSet(new[] { "b", "a", "c" });
        var second = _services.Hashing.OfSet(new[] { "c", "b", "a" });

        first.ShouldBe(second);
    }
}
