param(
    [Parameter(Mandatory)][string] $Directory,
    [Parameter(Mandatory)][string] $Version,
    [string[]] $Ids = @('AI.Assist', 'AI.Assist.Cli', 'AI.Assist.Abstractions', 'AI.Assist.Common')
)

# Checks what a consumer relies on: the identity of every package, its version, and the icon and
# readme that nuget.org renders. A package without an icon is rejected by the gallery at upload time,
# so the check belongs before the artifact leaves the runner.
$ErrorActionPreference = 'Stop'

# Windows PowerShell 5.1 loads the zip API on demand only; pwsh already has it.
Add-Type -AssemblyName System.IO.Compression.FileSystem

$files = @(Get-ChildItem -LiteralPath $Directory -Filter '*.nupkg' -File)
if ($files.Count -ne $Ids.Count) {
    throw "Expected exactly $($Ids.Count) release package(s), found $($files.Count): $($files.Name -join ', ')."
}

foreach ($id in $Ids) {
    $file = Join-Path $Directory "$id.$Version.nupkg"
    if (-not (Test-Path -LiteralPath $file)) { throw "Package $id $Version was not created." }

    $archive = [System.IO.Compression.ZipFile]::OpenRead($file)
    try {
        $entries = @($archive.Entries | Where-Object { $_.FullName -like '*.nuspec' })
        if ($entries.Count -ne 1) { throw "Expected one nuspec in $file." }
        $reader = [System.IO.StreamReader]::new($entries[0].Open())
        try { [xml] $nuspec = $reader.ReadToEnd() } finally { $reader.Dispose() }

        if ($nuspec.package.metadata.id -cne $id -or $nuspec.package.metadata.version -cne $Version) {
            throw "Unexpected package identity in $file."
        }

        if ($nuspec.package.metadata.icon -cne 'icon.png') { throw "Package $id has no icon.png." }
        $names = @($archive.Entries | ForEach-Object { $_.FullName })
        foreach ($required in @('icon.png', 'README.md')) {
            if ($names -cnotcontains $required) { throw "Package $id does not contain $required." }
        }
    } finally { $archive.Dispose() }

    $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
    $line = "$id $Version SHA256: $hash"
    Write-Host $line
    if ($env:GITHUB_STEP_SUMMARY) { $line >> $env:GITHUB_STEP_SUMMARY }
}
