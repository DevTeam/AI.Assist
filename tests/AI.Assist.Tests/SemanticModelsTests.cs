using AI.Assist.Mcp;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AI.Assist.Tests;

/// <summary>
/// The cache of semantic models: a second question about one tree of one compilation must not bind the
/// code again, and a reload must make the previous binding unreachable.
/// </summary>
public class SemanticModelsTests : IDisposable
{
    private const string Source =
        "namespace Fresh\n"
        + "{\n"
        + "    public sealed class Hello\n"
        + "    {\n"
        + "        public string Text() => \"hi\";\n"
        + "    }\n"
        + "}\n";

    private readonly string _root;

    public SemanticModelsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ai-assist-models-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        File.WriteAllText(
            Path.Combine(_root, "Fresh.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n"
            + "  <PropertyGroup>\n"
            + "    <TargetFramework>net11.0</TargetFramework>\n"
            + "    <Nullable>enable</Nullable>\n"
            + "    <ImplicitUsings>disable</ImplicitUsings>\n"
            + "  </PropertyGroup>\n"
            + "</Project>\n");
        File.WriteAllText(Path.Combine(_root, "Hello.cs"), Source);
    }

    [Fact]
    public void ShouldAnswerWithOneModelPerTree()
    {
        var models = new SemanticModels();
        var compilation = Compilation();
        var tree = compilation.SyntaxTrees.First();

        // The compiler builds a new model for every call, so the cache is what makes the second answer
        // cheap: without it this assertion would be about Roslyn and would fail.
        var firstModel = compilation.GetSemanticModel(tree);
        var secondModel = compilation.GetSemanticModel(tree);
        ReferenceEquals(firstModel, secondModel)
            .ShouldBeFalse("Roslyn does not cache the model of a tree; the cache of this server is the answer.");

        var cached = models.Get(compilation, tree);
        var again = models.Get(compilation, tree);
        ReferenceEquals(cached, again).ShouldBeTrue();
    }

    [Fact]
    public void ShouldNotReuseAModelOfAnotherCompilation()
    {
        var models = new SemanticModels();
        var first = Compilation();
        var second = Compilation();

        var firstModel = models.Get(first, first.SyntaxTrees.First());

        // A second load produces a new compilation of the same files. A model of the first one describes
        // code that is no longer held, so the key of the entry must not match.
        ReferenceEquals(firstModel, models.Get(second, second.SyntaxTrees.First())).ShouldBeFalse();
    }

    [Fact]
    public void ShouldRefuseATreeOfAnotherCompilation()
    {
        var models = new SemanticModels();
        var first = Compilation();
        var second = Compilation();

        // A tree belongs to exactly one compilation, and the compiler itself refuses to bind it anywhere
        // else. The cache passes that refusal through instead of answering with a model of other code.
        Should.Throw<ArgumentException>(() => models.Get(first, second.SyntaxTrees.First()));
    }

    private CSharpCompilation Compilation()
    {
        var tree = CSharpSyntaxTree.ParseText(
            Source,
            new CSharpParseOptions(LanguageVersion.Latest),
            Path.Combine(_root, "Hello.cs"));

        return CSharpCompilation.Create(
            "Fresh",
            new[] { tree },
            new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temporary directory is harmless.
        }
    }
}
