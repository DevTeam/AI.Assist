using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace AI.Assist.Tests.Integration;

/// <summary>
/// The reference assemblies of the running framework, so a test needs neither an SDK probe nor a
/// hard-coded path. It is an object rather than a static holder because the list is a dependency of the
/// tests that compile code: a test holds it the way the composition holds a service.
/// </summary>
internal sealed class FrameworkReferences
{
    private readonly Lazy<ImmutableArray<MetadataReference>> _references;

    public FrameworkReferences()
    {
        _references = new Lazy<ImmutableArray<MetadataReference>>(LoadReferences);
    }

    public ImmutableArray<MetadataReference> References => _references.Value;

    /// <summary>The moniker an intermediate directory carries, for example <c>net11.0</c>.</summary>
    public string Name =>
        "net" + Environment.Version.Major.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".0";

    /// <summary>The same assemblies as paths, for a request of the indexer that names a reference by path.</summary>
    public IReadOnlyList<string> Paths()
    {
        // TRUSTED_PLATFORM_ASSEMBLIES may name an assembly more than once on some runtimes, while a
        // request of the indexer keeps references unique: one path is one reference of the compilation.
        var result = new List<string>();
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var trusted = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
        if (string.IsNullOrEmpty(trusted))
        {
            var directory = Path.GetDirectoryName(typeof(object).Assembly.Location);
            if (!string.IsNullOrEmpty(directory))
            {
                foreach (var path in Directory.GetFiles(directory, "System*.dll"))
                {
                    Add(path);
                }
            }

            return result;
        }

        foreach (var path in trusted.Split(Path.PathSeparator))
        {
            if (path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
            {
                Add(path);
            }
        }

        return result;

        void Add(string path)
        {
            if (known.Add(path))
            {
                result.Add(path);
            }
        }
    }

    private ImmutableArray<MetadataReference> LoadReferences()
    {
        var result = ImmutableArray.CreateBuilder<MetadataReference>();
        foreach (var path in Paths())
        {
            result.Add(MetadataReference.CreateFromFile(path));
        }

        return result.ToImmutable();
    }
}
