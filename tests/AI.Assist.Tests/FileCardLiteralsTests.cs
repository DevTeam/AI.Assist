using AI.Assist.Abstractions;

namespace AI.Assist.Tests;

/// <summary>
/// The map is an index of declarations, never a copy of the code: README promises that no artifact of
/// it holds a method body or a string literal. A file card carries the first code line in <c>head</c>
/// for recognition, and a signature carries the default values of its parameters. Both were written
/// from the text of the source, so a secret kept in a literal of such a line reached
/// <c>files.ndjson</c> and <c>symbols.ndjson</c> verbatim.
/// </summary>
public class FileCardLiteralsTests
{
    private readonly IndexingHarness _map = new IndexingHarness();

    [Fact]
    public void ShouldNotPutAStringLiteralOfTheFirstLineIntoTheCardHead()
    {
        using var repo = new TempRepo();
        const string source = "public class Secrets { public string S => \"literal-secret-42\"; }\n";

        var result = _map.Index(repo, source);

        var card = result.Files.Single();
        card.Head.ShouldNotContain("literal-secret-42");
        card.Head.ShouldContain("public string S");
    }

    [Fact]
    public void ShouldNotPutAnyKindOfStringLiteralIntoTheCardHead()
    {
        using var repo = new TempRepo();
        string[] sources =
        [
            "public class Secrets { public string V => @\"verbatim-secret-43\"; }\n",
            "public class Secrets { public string I => $\"interpolated-secret-44 {nameof(Secrets)}\"; }\n",
            "public class Secrets { public string I2 => $@\"verbatim-interpolated-secret-48 {nameof(Secrets)}\"; }\n",
            "public class Secrets { public string R => \"\"\"raw-secret-45\"\"\"; }\n",
            "public class Secrets { public string RI => $\"\"\"raw-interpolated-secret-47 {nameof(Secrets)}\"\"\"; }\n",
            "public class Secrets { public string U => \"utf8-secret-49\"u8; }\n"
        ];

        foreach (var source in sources)
        {
            var card = _map.Index(repo, source).Files.Single();
            card.Head.ShouldSatisfyAllConditions(
                () => card.Head.ShouldNotContain("-secret-"),
                () => card.Head.ShouldContain("public string"));
        }
    }

    [Fact]
    public void ShouldNotPutACharacterLiteralIntoTheCardHead()
    {
        using var repo = new TempRepo();
        const string source = "public class Secrets { public char C => 'x'; }\n";

        var card = _map.Index(repo, source).Files.Single();

        card.Head.ShouldNotContain("'x'");
        card.Head.ShouldContain("public char C");
    }

    [Fact]
    public void ShouldKeepTheRestOfTheFirstCodeLineInTheCardHead()
    {
        using var repo = new TempRepo();
        const string source = "public class Secrets { public string Describe(int count) => count.ToString(); }\n";

        var card = _map.Index(repo, source).Files.Single();

        card.Head.ShouldBe("public class Secrets { public string Describe(int count) => count.ToString(); }");
    }

    [Fact]
    public void ShouldNotPutAStringDefaultValueIntoASignature()
    {
        using var repo = new TempRepo();
        const string source = "public class Secrets { public void Configure(string key = \"default-secret-46\") { } }\n";

        var result = _map.Index(repo, source);

        var entry = _map.Find(result, "M:Secrets.Configure(System.String)");
        entry.ShouldNotBeNull();
        entry!.Signature.ShouldBe("public void Configure(string key)");
    }

    /// <summary>The whole map of such a source must not carry the literal, wherever it is written.</summary>
    [Fact]
    public void ShouldNotCarryTheLiteralInAnyFieldOfTheMap()
    {
        using var repo = new TempRepo();
        const string source =
            "public class Secrets { public string S => \"literal-secret-42\"; public void Configure(string key = \"default-secret-46\") { } }\n";

        var result = _map.Index(repo, source);
        var work = _map.Services.MapWriter.WorkDirectory(repo.Root, "Sample.Core");
        _map.Services.MapWriter.Write(work, result, "1.0.0");

        var files = repo.Read("obj/ai/Sample.Core/" + IMapSchema.FilesFileName);
        var symbols = repo.Read("obj/ai/Sample.Core/" + IMapSchema.SymbolsFileName);
        files.ShouldNotContain("literal-secret-42");
        files.ShouldNotContain("default-secret-46");
        symbols.ShouldNotContain("literal-secret-42");
        symbols.ShouldNotContain("default-secret-46");
    }
}
