using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AI.Assist.Build.Core.Targets;

/// <summary>
/// Builds AI.Assist.McpBundle: publishes the CLI, discovers the server with the pinned mcpb CLI,
/// checks the static responses and validates both the manifest and the resulting bundle.
/// </summary>
class BundleTarget(Commands commands, Settings settings, Env env, ProcessRunner runner)
    : IInitializable, ITarget<int>
{
    private const string McpbPackage = "@anthropic-ai/mcpb@2.1.2";

    public Task InitializeAsync(CancellationToken cancellationToken) =>
        commands.RegisterAsync(this, "mcpb", "Build and validate the MCP Bundle", "mb");

    public Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var root = env.GetPath(PathType.SolutionDirectory);
        var packages = env.GetPath(PathType.PackagesDirectory);
        Directory.CreateDirectory(packages);
        var restore = runner.Run("dotnet", new[] { "tool", "restore" }, root);
        restore.EnsureSuccess("MCP bundle tool restore");

        var publishDirectory = Path.Combine(packages, "mcpb-publish");
        if (Directory.Exists(publishDirectory))
        {
            Directory.Delete(publishDirectory, recursive: true);
        }

        var version = settings.Version;
        if (version.Length == 0)
        {
            version = ReadVersion(root);
        }

        var publishArguments = new List<string>
        {
            "publish",
            "src/AI.Assist.Cli",
            "-f",
            settings.ToolFramework,
            "-c",
            settings.Configuration,
            "-p:Version=" + version,
            "-p:UseAppHost=false",
            "-o",
            publishDirectory
        };

        var publish = runner.Run("dotnet", publishArguments, root);
        publish.EnsureSuccess("MCP bundle publish");
        Console.WriteLine(publish.Output.Trim());

        var bundle = Path.Combine(packages, "ai-assist-" + version + "-" + settings.ToolFramework + ".mcpb");
        if (File.Exists(bundle))
        {
            File.Delete(bundle);
        }

        Pack(root, publishDirectory, bundle);
        WriteRegistryMetadata(root, version, bundle);

        var check = Path.Combine(packages, "mcpb-check");
        if (Directory.Exists(check))
        {
            Directory.Delete(check, recursive: true);
        }

        var npx = FindNpx() ?? throw new InvalidOperationException("npx is required to validate the MCP bundle.");
        var unpack = runner.Run(npx, new[] { "--yes", McpbPackage, "unpack", bundle, check }, root);
        unpack.EnsureSuccess("MCP bundle unpack");
        Console.WriteLine(unpack.Output.Trim());

        var checkManifest = Path.Combine(check, "manifest.json");
        var validate = runner.Run("dotnet", new[] { "mcpb", "validate", checkManifest }, root);
        validate.EnsureSuccess("MCP bundle validation");
        Console.WriteLine(validate.Output.Trim());

        var validateNpx = runner.Run(npx, new[] { "--yes", McpbPackage, "validate", checkManifest }, root);
        validateNpx.EnsureSuccess("MCP bundle validation with npm CLI");
        Console.WriteLine(validateNpx.Output.Trim());

        var publishedManifest = Path.Combine(publishDirectory, "manifest.json");
        if (File.ReadAllBytes(checkManifest).SequenceEqual(File.ReadAllBytes(publishedManifest)))
        {
            Console.WriteLine("MCP bundle manifest matches the validated publish output.");
            return Task.FromResult(0);
        }

        Console.Error.WriteLine("Packed manifest differs from the validated publish output.");
        return Task.FromResult(1);
    }

    private void WriteRegistryMetadata(string root, string version, string bundle)
    {
        var metadata = Path.Combine(root, "server.json");
        if (!File.Exists(metadata))
        {
            return;
        }

        var data = JsonNode.Parse(File.ReadAllText(metadata))?.AsObject()
                     ?? throw new InvalidOperationException("server.json is not a JSON object.");
        data["version"] = version;
        var package = data["packages"]?.AsArray().FirstOrDefault()?.AsObject()
                      ?? throw new InvalidOperationException("server.json has no packages entry.");
        package["identifier"] = "https://github.com/DevTeam/AI.Assist/releases/download/" + version
            + "/ai-assist-" + version + "-" + settings.ToolFramework + ".mcpb";
        package["fileSha256"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(bundle))).ToLowerInvariant();
        File.WriteAllText(metadata, data.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
    }

    private void Pack(string root, string directory, string output)
    {
        var manifest = Path.Combine(directory, "manifest.json");
        var probe = Path.Combine(Path.GetTempPath(), "assist-" + Guid.NewGuid().ToString("N") + ".mcpb");
        var tempRoot = Directory.CreateTempSubdirectory();
        try
        {
            // Discover against an empty project. No user project is needed to enumerate tools.
            var discover = runner.Run(
                "dotnet",
                new[]
                {
                    "mcpb", "pack", directory, probe, "--update", "--user-config",
                    "project_root=" + tempRoot.FullName
                },
                root);
            discover.EnsureSuccess("MCP bundle discovery");

            using var document = JsonDocument.Parse(File.ReadAllText(manifest));
            var data = document.RootElement.Clone();
            var responses = data.GetProperty("_meta")
                .GetProperty("com.microsoft.windows")
                .GetProperty("static_responses");
            var server = responses.GetProperty("initialize").GetProperty("serverInfo");
            var tools = responses.GetProperty("tools/list").GetProperty("tools");
            var declaredTools = data.GetProperty("tools");

            if (tools.GetArrayLength() == 0
                || server.GetProperty("name").GetString() != data.GetProperty("name").GetString()
                || server.GetProperty("version").GetString() != data.GetProperty("version").GetString())
            {
                throw new InvalidOperationException(
                    "Discovery failed or server identity differs from manifest ("
                    + server.GetProperty("version").GetString() + " vs "
                    + data.GetProperty("version").GetString() + ").");
            }

            var discoveredNames = tools.EnumerateArray()
                .Select(tool => tool.GetProperty("name").GetString())
                .OfType<string>()
                .ToArray();
            var declaredNames = declaredTools.EnumerateArray()
                .Select(tool => tool.GetProperty("name").GetString())
                .OfType<string>()
                .ToArray();
            if (!SameNames(discoveredNames, declaredNames))
            {
                throw new InvalidOperationException("Inconsistent tool inventory.");
            }

            // The CLI omits explicit null defaults when serializing schemas. Preserve the wire responses.
            var initialize = Probe(root, directory, tempRoot.FullName, "initialize", null, 1);
            var list = Probe(root, directory, tempRoot.FullName, "tools/list", initialize, 2);
            var liveNames = list.GetProperty("tools").EnumerateArray()
                .Select(tool => tool.GetProperty("name").GetString())
                .OfType<string>()
                .ToArray();
            if (!SameNames(discoveredNames, liveNames))
            {
                throw new InvalidOperationException("Discovery changed.");
            }

            using (var stream = File.Create(manifest))
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
            {
                WriteResponses(writer, data, initialize, list);
                writer.Flush();
            }

            if (new FileInfo(manifest).Length > 512 * 1024)
            {
                throw new InvalidOperationException("Manifest exceeds 512 KiB.");
            }

            var validate = runner.Run("dotnet", new[] { "mcpb", "validate", manifest }, root);
            validate.EnsureSuccess("MCP bundle manifest validation");
            Console.WriteLine(validate.Output.Trim());

            var pack = runner.Run("dotnet", new[] { "mcpb", "pack", directory, output, "--no-discover" }, root);
            pack.EnsureSuccess("MCP bundle pack");
            Console.WriteLine(pack.Output.Trim());

            var info = runner.Run("dotnet", new[] { "mcpb", "info", output }, root);
            info.EnsureSuccess("MCP bundle info");
            Console.WriteLine(info.Output.Trim());
        }
        finally
        {
            if (File.Exists(probe))
            {
                File.Delete(probe);
            }

            tempRoot.Delete(recursive: true);
        }
    }

    private static JsonElement Probe(string root, string directory, string tempRoot, string method, JsonElement? previous, int id)
    {
        var startInfo = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            WorkingDirectory = root,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.StandardOutputEncoding = Encoding.UTF8;
        startInfo.ArgumentList.Add(Path.Combine(directory, "AI.Assist.Cli.dll"));
        startInfo.ArgumentList.Add("mcp");
        startInfo.ArgumentList.Add("--root");
        startInfo.ArgumentList.Add(tempRoot);

        using var process = System.Diagnostics.Process.Start(startInfo)
                            ?? throw new InvalidOperationException("Could not start MCP probe.");

        try
        {
            process.StandardInput.WriteLine(
                "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{},\"clientInfo\":{\"name\":\"bundle-check\",\"version\":\"1\"}}}");
            foreach (var message in new[] { "initialize", "tools/list" })
            {
                if (message == "tools/list")
                {
                    process.StandardInput.WriteLine("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
                    process.StandardInput.WriteLine("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}");
                }

                var line = process.StandardOutput.ReadLineAsync()
                    .WaitAsync(TimeSpan.FromSeconds(30))
                    .GetAwaiter()
                    .GetResult();
                if (line is null)
                {
                    throw new InvalidOperationException("Missing MCP response for " + message + ".");
                }

                using var response = JsonDocument.Parse(line);
                if (!response.RootElement.TryGetProperty("result", out var result))
                {
                    throw new InvalidOperationException("Missing MCP result for " + message + ".");
                }

                if (message == method)
                {
                    return result.Clone();
                }
            }

            return previous ?? throw new InvalidOperationException("No MCP response was captured.");
        }
        finally
        {
            process.StandardInput.Close();
            if (!process.WaitForExit(3000))
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }

    private static void WriteResponses(Utf8JsonWriter writer, JsonElement root, JsonElement initialize, JsonElement tools)
    {
        writer.WriteStartObject();
        foreach (var property in root.EnumerateObject())
        {
            if (property.NameEquals("_meta"))
            {
                writer.WritePropertyName("_meta");
                WriteMeta(writer, property.Value, initialize, tools);
            }
            else
            {
                property.WriteTo(writer);
            }
        }

        writer.WriteEndObject();
    }

    private static void WriteMeta(
        Utf8JsonWriter writer,
        JsonElement meta,
        JsonElement initialize,
        JsonElement tools)
    {
        writer.WriteStartObject();
        foreach (var property in meta.EnumerateObject())
        {
            if (property.NameEquals("com.microsoft.windows"))
            {
                writer.WritePropertyName("com.microsoft.windows");
                WriteWindows(writer, property.Value, initialize, tools);
            }
            else
            {
                property.WriteTo(writer);
            }
        }

        writer.WriteEndObject();
    }

    private static void WriteWindows(
        Utf8JsonWriter writer,
        JsonElement windows,
        JsonElement initialize,
        JsonElement tools)
    {
        writer.WriteStartObject();
        foreach (var property in windows.EnumerateObject())
        {
            if (property.NameEquals("static_responses"))
            {
                writer.WritePropertyName("static_responses");
                writer.WriteStartObject();
                writer.WritePropertyName("initialize");
                initialize.WriteTo(writer);
                writer.WritePropertyName("tools/list");
                tools.WriteTo(writer);
                writer.WriteEndObject();
            }
            else
            {
                property.WriteTo(writer);
            }
        }

        writer.WriteEndObject();
    }

    private static bool SameNames(IEnumerable<string> left, IEnumerable<string> right) =>
        left.OrderBy(name => name, StringComparer.Ordinal)
            .SequenceEqual(right.OrderBy(name => name, StringComparer.Ordinal), StringComparer.Ordinal);

    private static string? FindNpx()
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        var names = OperatingSystem.IsWindows()
            ? new[] { "npx.cmd", "npx.exe", "npx.bat" }
            : new[] { "npx" };
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in names)
            {
                var candidate = Path.Combine(directory, name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static string ReadVersion(string root)
    {
        var props = Path.Combine(root, "Directory.Build.props");
        var document = System.Xml.Linq.XDocument.Load(props);
        var version = document
            .Descendants("InternalVersion")
            .FirstOrDefault()?.Value;
        if (string.IsNullOrWhiteSpace(version))
        {
            throw new InvalidOperationException("Directory.Build.props has no InternalVersion.");
        }

        return version;
    }
}
