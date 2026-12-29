param([string]$Version)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (!$Version) {
    [xml]$props = Get-Content -LiteralPath Directory.Build.props
    $Version = $props.Project.PropertyGroup.InternalVersion
}
dotnet tool restore
dotnet publish src/AI.Assist.Cli -f net11.0 -c Release "-p:Version=$Version" -p:CreateMcpBundle=true -p:UseAppHost=false -o .packages/mcpb-publish
$archive = ".packages/ai-assist-$Version-net11.0.mcpb"
$check = ".packages/mcpb-check"
npx --yes @anthropic-ai/mcpb@2.1.2 unpack $archive $check
dotnet mcpb validate "$check/manifest.json"
npx --yes @anthropic-ai/mcpb@2.1.2 validate "$check/manifest.json"
if ((Get-FileHash "$check/manifest.json").Hash -ne (Get-FileHash ".packages/mcpb-publish/manifest.json").Hash) {
    throw 'Packed manifest differs from the validated publish output.'
}
