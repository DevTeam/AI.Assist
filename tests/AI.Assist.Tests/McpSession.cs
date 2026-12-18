using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AI.Assist.Tests;

/// <summary>
/// Drives the command line as an MCP client does: one JSON-RPC message per line on the standard input
/// of the process, the answers read back line by line. The test touches the process, because the one
/// property it must prove cannot be observed from inside a library — that the command writes nothing to
/// its standard output except protocol messages.
/// </summary>
public sealed class McpSession : IDisposable
{
    private readonly Process _process;
    private readonly List<string> _stdout = new();
    private readonly StringBuilder _stderr = new();

    private McpSession(Process process)
    {
        _process = process;
        _process.OutputDataReceived += (_, e) =>
        {
            if (e.Data != null)
            {
                lock (_stdout)
                {
                    _stdout.Add(e.Data);
                }
            }
        };
        _process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null)
            {
                _stderr.AppendLine(e.Data);
            }
        };
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
    }

    /// <summary>Every line the process wrote to its standard output, in the order it wrote them.</summary>
    public IReadOnlyList<string> StandardOutput
    {
        get
        {
            lock (_stdout)
            {
                return _stdout.ToArray();
            }
        }
    }

    public string StandardError => _stderr.ToString();

    /// <summary>
    /// Starts the MCP server of a directory. The executable of the command line is the one this test
    /// builds beside it, so the test drives the same bytes a user installs.
    /// </summary>
    public static McpSession Start(string root, string? extraArguments = null)
    {
        var executable = CommandLineExecutable();
        var startInfo = new ProcessStartInfo(executable)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false)
        };

        startInfo.ArgumentList.Add("mcp");
        startInfo.ArgumentList.Add("--root");
        startInfo.ArgumentList.Add(root);
        if (!string.IsNullOrEmpty(extraArguments))
        {
            startInfo.ArgumentList.Add(extraArguments!);
        }

        var process = Process.Start(startInfo)
                      ?? throw new InvalidOperationException("The command line did not start: " + executable);
        return new McpSession(process);
    }

    /// <summary>Sends one message and waits for the answer that carries the same id.</summary>
    public JsonElement Request(int id, string method, object? parameters = null)
    {
        Send(Message(id, method, parameters));
        return WaitFor(id);
    }

    /// <summary>Sends a message that expects no answer.</summary>
    public void Notify(string method, object? parameters = null) => Send(Message(null, method, parameters));

    /// <summary>Waits until the standard output holds an answer of that id and returns it.</summary>
    public JsonElement WaitFor(int id, int timeoutMs = 30000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            foreach (var line in StandardOutput)
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                if (root.TryGetProperty("id", out var answer) && answer.ValueKind == JsonValueKind.Number && answer.GetInt32() == id)
                {
                    return root.Clone();
                }
            }

            if (_process.HasExited)
            {
                throw new InvalidOperationException(
                    "The server exited with " + _process.ExitCode + " before it answered id " + id + ". stderr: " + StandardError);
            }

            Thread.Sleep(25);
        }

        throw new TimeoutException("No answer with id " + id + " within " + timeoutMs + " ms. stdout: "
                                   + string.Join(" | ", StandardOutput) + " stderr: " + StandardError);
    }

    /// <summary>Closes the input of the session, which is how a client ends it, and waits for the exit.</summary>
    public int Stop(int timeoutMs = 30000)
    {
        try
        {
            _process.StandardInput.Close();
        }
        catch (IOException)
        {
            // The process has already closed its input; nothing is left to close.
        }

        if (!_process.WaitForExit(timeoutMs))
        {
            _process.Kill(entireProcessTree: true);
            throw new TimeoutException("The server did not stop within " + timeoutMs + " ms.");
        }

        _process.WaitForExit();
        return _process.ExitCode;
    }

    public void Dispose()
    {
        if (!_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
        }

        _process.Dispose();
    }

    private void Send(string message)
    {
        _process.StandardInput.WriteLine(message);
        _process.StandardInput.Flush();
    }

    private static string Message(int? id, string method, object? parameters)
    {
        var text = new StringBuilder("{\"jsonrpc\":\"2.0\",");
        if (id != null)
        {
            text.Append("\"id\":").Append(id.Value).Append(',');
        }

        text.Append("\"method\":").Append(JsonSerializer.Serialize(method));
        if (parameters != null)
        {
            text.Append(",\"params\":").Append(JsonSerializer.Serialize(parameters));
        }

        return text.Append('}').ToString();
    }

    /// <summary>
    /// The executable of the command line built with this test. The test project references the command
    /// line, so its assembly sits beside the test assembly and the executable lies one directory away,
    /// named after the framework of the build.
    /// </summary>
    private static string CommandLineExecutable()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "AI.Assist.Cli.exe");
        if (File.Exists(beside))
        {
            return beside;
        }

        throw new FileNotFoundException("The executable of the command line was not found at " + beside + ".");
    }
}
