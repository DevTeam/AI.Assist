param([Parameter(Mandatory)][string]$Directory, [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$manifest = Join-Path $Directory 'manifest.json'
$probe = Join-Path ([IO.Path]::GetTempPath()) ("assist-" + [guid]::NewGuid() + ".mcpb")
$root = [IO.Directory]::CreateTempSubdirectory()
try {
    # Discover against an empty project. No user project is needed to enumerate tools.
    dotnet mcpb pack $Directory $probe --update --user-config "project_root=$($root.FullName)"
    $data = Get-Content -Raw -LiteralPath $manifest | ConvertFrom-Json -AsHashtable
    $responses = $data._meta.'com.microsoft.windows'.static_responses
    $server = $responses.initialize.serverInfo
    $tools = $responses.'tools/list'.tools
    if (!$tools.Count -or $server.name -cne $data.name -or $server.version -cne $data.version) {
        throw "Discovery failed or server identity differs from manifest ($($server.version) vs $($data.version))."
    }
    if (Compare-Object $tools.name $data.tools.name -CaseSensitive) { throw "Inconsistent tool inventory." }
    # The CLI omits explicit null defaults when serializing schemas. Preserve the wire responses.
    $start = [Diagnostics.ProcessStartInfo]::new('dotnet')
    $start.UseShellExecute = $false
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.StandardOutputEncoding = [Text.Encoding]::UTF8
    foreach ($arg in @((Join-Path $Directory 'AI.Assist.Cli.dll'), 'mcp', '--root', $root.FullName)) {
        $start.ArgumentList.Add($arg)
    }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $process.StandardInput.WriteLine('{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"bundle-check","version":"1"}}}')
        foreach ($method in @('initialize', 'tools/list')) {
            if ($method -eq 'tools/list') {
                $process.StandardInput.WriteLine('{"jsonrpc":"2.0","method":"notifications/initialized"}')
                $process.StandardInput.WriteLine('{"jsonrpc":"2.0","id":2,"method":"tools/list"}')
            }
            $line = $process.StandardOutput.ReadLineAsync().WaitAsync([TimeSpan]::FromSeconds(30)).GetAwaiter().GetResult()
            $response = $line | ConvertFrom-Json -AsHashtable
            if (!$response.result) { throw "Missing MCP response for $method." }
            $responses[$method] = $response.result
        }
        if (Compare-Object $tools.name $responses.'tools/list'.tools.name -CaseSensitive) { throw 'Discovery changed.' }
    } finally {
        $process.StandardInput.Close()
        if (!$process.WaitForExit(3000)) { $process.Kill($true) }
        $process.Dispose()
    }
    # Keep every schema while respecting AI.Client's manifest size limit.
    $data | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath $manifest -Encoding utf8NoBOM
    if ((Get-Item -LiteralPath $manifest).Length -gt 512KB) { throw "Manifest exceeds 512 KiB." }
    dotnet mcpb validate $manifest
    dotnet mcpb pack $Directory $Output --no-discover
    dotnet mcpb info $Output
} finally {
    if (Test-Path -LiteralPath $probe) { Remove-Item -LiteralPath $probe }
    $root.Delete()
}
