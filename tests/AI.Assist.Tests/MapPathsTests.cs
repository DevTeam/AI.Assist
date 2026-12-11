using System;
using AI.Assist.Abstractions;

namespace AI.Assist.Tests;

public class MapPathsTests
{
    private readonly TestServices _services = new TestServices();

    [Fact]
    public void ShouldNormalizeSeparators()
    {
        _services.Paths.Normalize(@"src\AI.Assist\Program.cs").ShouldBe("src/AI.Assist/Program.cs");
    }

    [Fact]
    public void ShouldMakeAPathRelativeAndKeepItInsideTheRoot()
    {
        _services.Paths.Relative(@"D:\Repo", @"D:\Repo\src\A.cs").ShouldBe("src/A.cs");
        _services.Paths.Relative(@"D:\Repo", @"D:\Repo").ShouldBeEmpty();
    }

    [Fact]
    public void ShouldNotPretendAnOutsidePathIsLocal()
    {
        _services.Paths.Relative(@"D:\Repo", @"C:\Other\A.cs").ShouldBe("C:/Other/A.cs");
    }

    [Fact]
    public void ShouldRecognizeAPathInsideAnother()
    {
        _services.Paths.IsWithin(@"D:\Repo", @"D:\Repo\src\A.cs").ShouldBeTrue();
        _services.Paths.IsWithin(@"D:\Repo", @"D:\Repo2\A.cs").ShouldBeFalse();
        _services.Paths.IsWithin(@"D:\Repo", @"D:\Repo").ShouldBeTrue();
    }

    [Fact]
    public void ShouldReturnStemAndDirectory()
    {
        _services.Paths.Stem("samples/Sample.Core/Order.cs").ShouldBe("Order");
        _services.Paths.DirectoryOf("samples/Sample.Core/Order.cs").ShouldBe("samples/Sample.Core");
        _services.Paths.FileName("samples/Sample.Core/Order.cs").ShouldBe("Order.cs");
    }

    [Fact]
    public void ShouldSanitizeAFileName()
    {
        _services.Paths.Sanitize("Sample: Core/One").ShouldBe("Sample__Core_One");
    }
}

public class RoleClassifierTests
{
    private readonly TestServices _services = new TestServices();

    [Theory]
    [InlineData("src/AI.Assist.Core/Program.cs", "src/AI.Assist.Core/AI.Assist.Core.csproj", "src")]
    [InlineData("tests/AI.Assist.Tests/NdJsonTests.cs", "tests/AI.Assist.Tests/AI.Assist.Tests.csproj", "test")]
    [InlineData("src/AI.Assist.UsageTests/Usage.cs", "src/AI.Assist.UsageTests/AI.Assist.UsageTests.csproj", "test")]
    [InlineData("docs/README.md", "docs/Docs.csproj", "docs")]
    public void ShouldClassifyAPath(string file, string project, string expected)
    {
        _services.Roles.Classify(project, file).ShouldBe(expected);
    }
}
