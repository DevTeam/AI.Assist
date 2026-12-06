using System;
using AI.Assist.Abstractions;

namespace AI.Assist.Tests;

public class MapPathsTests
{
    [Fact]
    public void ShouldNormalizeSeparators()
    {
        MapPaths.Normalize(@"src\AI.Assist\Program.cs").ShouldBe("src/AI.Assist/Program.cs");
    }

    [Fact]
    public void ShouldMakeAPathRelativeAndKeepItInsideTheRoot()
    {
        MapPaths.Relative(@"D:\Repo", @"D:\Repo\src\A.cs").ShouldBe("src/A.cs");
        MapPaths.Relative(@"D:\Repo", @"D:\Repo").ShouldBeEmpty();
    }

    [Fact]
    public void ShouldNotPretendAnOutsidePathIsLocal()
    {
        MapPaths.Relative(@"D:\Repo", @"C:\Other\A.cs").ShouldBe("C:/Other/A.cs");
    }

    [Fact]
    public void ShouldRecognizeAPathInsideAnother()
    {
        MapPaths.IsWithin(@"D:\Repo", @"D:\Repo\src\A.cs").ShouldBeTrue();
        MapPaths.IsWithin(@"D:\Repo", @"D:\Repo2\A.cs").ShouldBeFalse();
        MapPaths.IsWithin(@"D:\Repo", @"D:\Repo").ShouldBeTrue();
    }

    [Fact]
    public void ShouldReturnStemAndDirectory()
    {
        MapPaths.Stem("samples/Sample.Core/Order.cs").ShouldBe("Order");
        MapPaths.DirectoryOf("samples/Sample.Core/Order.cs").ShouldBe("samples/Sample.Core");
        MapPaths.FileName("samples/Sample.Core/Order.cs").ShouldBe("Order.cs");
    }

    [Fact]
    public void ShouldSanitizeAFileName()
    {
        MapPaths.Sanitize("Sample: Core/One").ShouldBe("Sample__Core_One");
    }
}

public class RoleClassifierTests
{
    [Theory]
    [InlineData("src/AI.Assist.Core/Program.cs", "src/AI.Assist.Core/AI.Assist.Core.csproj", "src")]
    [InlineData("tests/AI.Assist.Tests/NdJsonTests.cs", "tests/AI.Assist.Tests/AI.Assist.Tests.csproj", "test")]
    [InlineData("src/AI.Assist.UsageTests/Usage.cs", "src/AI.Assist.UsageTests/AI.Assist.UsageTests.csproj", "test")]
    [InlineData("docs/README.md", "docs/Docs.csproj", "docs")]
    public void ShouldClassifyAPath(string file, string project, string expected)
    {
        RoleClassifier.Classify(project, file).ShouldBe(expected);
    }
}
