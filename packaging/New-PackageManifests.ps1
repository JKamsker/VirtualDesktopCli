<#
.SYNOPSIS
    Fills the Scoop and winget templates in packaging/ for one release.

.DESCRIPTION
    Reads the standalone zips vd-<Version>-win-x64.zip and vd-<Version>-win-arm64.zip from -ZipDir,
    checks that vd.exe sits at the root of each (the Scoop `bin` and the winget NestedInstallerFiles
    point there), and writes:

        <OutDir>/vd.json                     Scoop manifest
        <OutDir>/winget/*.yaml               winget version, installer and defaultLocale manifests

    The release job of .github/workflows/build.yml runs it; it works the same way locally.

.EXAMPLE
    ./packaging/New-PackageManifests.ps1 -Version 0.2.0 -ZipDir artifacts -OutDir manifests
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Version,
    [Parameter(Mandatory)] [string] $ZipDir,
    [Parameter(Mandatory)] [string] $OutDir,
    # The winget ReleaseDate, yyyy-MM-dd. Defaults to today (UTC).
    [string] $ReleaseDate = [DateTime]::UtcNow.ToString('yyyy-MM-dd')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') {
    throw "'$Version' is not a version like 1.2.3 or 1.2.3-beta.1."
}
if ($ReleaseDate -notmatch '^\d{4}-\d{2}-\d{2}$') { throw "ReleaseDate '$ReleaseDate' is not like 2026-12-31." }

# Absolute paths first: the [IO.File] calls below resolve a relative path against the process's directory,
# which is not PowerShell's current location once a script has run Set-Location.
$ZipDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ZipDir)
$OutDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutDir)
if (-not (Test-Path -LiteralPath $ZipDir -PathType Container)) { throw "ZipDir '$ZipDir' is not a folder." }

$values = @{ VERSION = $Version; RELEASE_DATE = $ReleaseDate }
foreach ($arch in @(@{ Key = 'X64'; Rid = 'win-x64' }, @{ Key = 'ARM64'; Rid = 'win-arm64' })) {
    $zip = Join-Path $ZipDir "vd-$Version-$($arch.Rid).zip"
    if (-not (Test-Path -LiteralPath $zip)) { throw "Missing $zip." }
    $archive = [System.IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $zip).Path)
    try {
        if (-not ($archive.Entries | Where-Object FullName -eq 'vd.exe')) { throw "$zip has no vd.exe at its root." }
    } finally {
        $archive.Dispose()
    }
    $values["SHA256_$($arch.Key)"] = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Expand-Template([string] $Source, [string] $Destination) {
    $text = [IO.File]::ReadAllText($Source)
    foreach ($name in $values.Keys) { $text = $text.Replace("{{$name}}", $values[$name]) }
    if ($text -match '\{\{[A-Z0-9_]+\}\}') { throw "$Source has an unknown placeholder $($Matches[0])." }
    New-Item -ItemType Directory -Force (Split-Path $Destination) | Out-Null
    # UTF-8 without BOM, LF line endings, whatever the OS.
    [IO.File]::WriteAllText($Destination, $text.Replace("`r`n", "`n"), [Text.UTF8Encoding]::new($false))
    Write-Host "Wrote $Destination"
}

$scoop = Join-Path $OutDir 'vd.json'
Expand-Template (Join-Path $PSScriptRoot 'scoop/vd.json') $scoop
$manifest = Get-Content -Raw $scoop | ConvertFrom-Json   # fails on invalid JSON
if ($manifest.version -ne $Version) { throw "$scoop has version '$($manifest.version)', expected '$Version'." }

foreach ($template in Get-ChildItem (Join-Path $PSScriptRoot 'winget') -Filter *.yaml) {
    Expand-Template $template.FullName (Join-Path $OutDir "winget/$($template.Name)")
}
