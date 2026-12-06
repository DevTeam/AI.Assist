using System;
using System.IO;
using System.Text;
using System.Text.Json;
using AI.Assist.Abstractions;

namespace AI.Assist.Tests;

public class NdJsonTests
{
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
        NdJson.Write(path, items, (left, right) => string.CompareOrdinal(left.Path, right.Path), out var count);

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
        NdJson.WriteText(path, "первая\r\nвторая\r\n");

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
        NdJson.Write(first, items, (left, right) => string.CompareOrdinal(left.Id, right.Id), out _);
        NdJson.Write(second, items, (left, right) => string.CompareOrdinal(left.Id, right.Id), out _);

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
        NdJson.Write(path, new[] { entry }, (left, right) => string.CompareOrdinal(left.Id, right.Id), out _);
        var read = NdJson.Read<SymbolEntry>(path);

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
        NdJson.Write(path, new[] { new SymbolEntry { Id = "T:Sample.Имя+Inner", Signature = "class Имя" } }, (left, right) => 0, out _);

        // Then
        repo.Read("symbols.ndjson").ShouldContain("Sample.Имя+Inner");
        repo.Read("symbols.ndjson").ShouldNotContain("\\u");
    }

    [Fact]
    public void ShouldReadMissingFileAsEmpty()
    {
        using var repo = new TempRepo();
        NdJson.Read<FileCard>(repo.PathOf("nothing.ndjson")).ShouldBeEmpty();
    }
}

public class HashingTests
{
    [Fact]
    public void ShouldHashWithLowercaseHex()
    {
        Hashing.Sha256("abc").ShouldBe("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
    }

    [Fact]
    public void ShouldNotDependOnTheOrderOfInput()
    {
        var first = Hashing.OfSet(new[] { "b", "a", "c" });
        var second = Hashing.OfSet(new[] { "c", "b", "a" });

        first.ShouldBe(second);
    }
}
