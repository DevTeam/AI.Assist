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
    # Keep every schema while respecting AI.Client's manifest size limit.
    $data | ConvertTo-Json -Depth 100 -Compress | Set-Content -LiteralPath $manifest -Encoding utf8NoBOM
    if ((Get-Item -LiteralPath $manifest).Length -gt 65536) { throw "Manifest exceeds 64 KiB." }
    dotnet mcpb validate $manifest
    dotnet mcpb pack $Directory $Output --no-discover
    dotnet mcpb info $Output
} finally {
    if (Test-Path -LiteralPath $probe) { Remove-Item -LiteralPath $probe }
    $root.Delete()
}
