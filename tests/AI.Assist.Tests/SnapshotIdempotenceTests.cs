using AI.Assist.Abstractions;
using AI.Assist.Core;

namespace AI.Assist.Tests;

/// <summary>
/// A snapshot written twice from the same work directories is the same snapshot. A build that
/// republishes <c>.ai/</c> after every project must not move a modification time of a file whose
/// content did not change: the files are tracked, and a timestamp is what tells a reader that the
/// snapshot still describes the code.
/// </summary>
public class SnapshotIdempotenceTests
{
    private readonly TestServices _services = new TestServices();

    [Fact]
    public void ShouldNotRewriteFilesOfAnUnchangedSnapshot()
    {
        using var repo = new TempRepo();
        var project = new IndexResult { Project = "Sample", ProjectPath = "src/Sample/Sample.csproj", Role = IMapRoles.Source };
        project.Symbols.Add(new SymbolEntry
        {
            Id = "T:Sample.Order",
            Name = "Order",
            Namespace = "Sample",
            Kind = "class",
            Signature = "public class Order",
            Accessibility = "public",
            File = "src/Sample/Order.cs",
            Span = "1:1-2:2",
            Project = "Sample"
        });
        project.Files.Add(new FileCard { Path = "src/Sample/Order.cs", Project = "Sample", Role = IMapRoles.Source });

        var map = _services.Aggregator.Aggregate(new[] { project }, "rev");
        var block = _services.Assets.Block();
        block.ShouldNotBeNull();

        _services.SnapshotWriter.Write(repo.Root, map, "1.0.0", IMapSchema.MapBudget);
        _services.SnapshotWriter.WriteBlock(repo.Root, block!);
        var before = SnapshotFiles(repo.PathOf(IMapSchema.SnapshotDirectory));
        before.Count.ShouldBeGreaterThanOrEqualTo(4);

        // A file system gives a write a new modification time; a pause makes a rewrite visible.
        Thread.Sleep(1200);
        _services.SnapshotWriter.Write(repo.Root, map, "1.0.0", IMapSchema.MapBudget);
        _services.SnapshotWriter.WriteBlock(repo.Root, block!);

        var after = SnapshotFiles(repo.PathOf(IMapSchema.SnapshotDirectory));
        after.Keys.ShouldBe(before.Keys);
        foreach (var pair in before)
        {
            after[pair.Key].Bytes.ShouldBe(pair.Value.Bytes, pair.Key);
            after[pair.Key].LastWriteTimeUtc.ShouldBe(pair.Value.LastWriteTimeUtc, pair.Key);
        }
    }

    private static Dictionary<string, (byte[] Bytes, DateTime LastWriteTimeUtc)> SnapshotFiles(string snapshot)
    {
        var result = new Dictionary<string, (byte[] Bytes, DateTime LastWriteTimeUtc)>(StringComparer.Ordinal);
        var paths = Directory.GetFiles(snapshot, "*", SearchOption.AllDirectories);
        Array.Sort(paths, StringComparer.Ordinal);
        foreach (var path in paths)
        {
            result[Path.GetRelativePath(snapshot, path).Replace('\\', '/')] =
                (File.ReadAllBytes(path), File.GetLastWriteTimeUtc(path));
        }

        return result;
    }
}
