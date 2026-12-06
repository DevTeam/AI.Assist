using System;
using System.IO;
using AI.Assist.Abstractions;

namespace AI.Assist.Core;

/// <summary>
/// Decides whether a project already has an up-to-date map. The IDE builds a project many times while
/// a person types, so the expensive part (parsing and binding every file) must not run when nothing
/// that the map depends on has changed. The check itself is a hash of the inputs, which is cheap.
/// </summary>
public static class IndexCache
{
    public static ProjectManifest? ReadManifest(string workDirectory)
    {
        var path = Path.Combine(workDirectory, MapSchema.ProjectManifestFileName);
        if (!File.Exists(path))
        {
            return null;
        }

        var manifest = NdJson.Read<ProjectManifest>(path);
        return manifest.Length == 0 ? null : manifest[0];
    }

    /// <summary>
    /// True when the work directory holds a map of exactly these inputs, written by this schema and
    /// this generator version. A different version is rebuilt, so an upgrade is never half-applied.
    /// </summary>
    public static bool IsUpToDate(
        string workDirectory,
        IndexRequest request,
        string generatorVersion,
        IFingerprintBuilder fingerprintBuilder,
        out ProjectManifest? manifest)
    {
        manifest = ReadManifest(workDirectory);
        if (manifest == null)
        {
            return false;
        }

        if (manifest.SchemaVersion != MapSchema.SchemaVersion)
        {
            return false;
        }

        if (!string.Equals(manifest.GeneratorVersion, generatorVersion, StringComparison.Ordinal))
        {
            return false;
        }

        var fingerprint = fingerprintBuilder.Build(request);
        return string.Equals(manifest.Fingerprint, fingerprint, StringComparison.Ordinal);
    }
}
