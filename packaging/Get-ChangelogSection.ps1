<#
.SYNOPSIS
    Prints the body of the `## <Version>` section of CHANGELOG.md, without its heading.

.DESCRIPTION
    The section runs up to the next `## ` heading (its `### ` subsections stay in). Headings like
    `## 1.2.3`, `## v1.2.3`, `## [1.2.3]` and `## 1.2.3 - 2026-12-31` all match 1.2.3. Prints nothing
    when there is no such section; the release job then falls back to GitHub's generated notes.

.EXAMPLE
    ./packaging/Get-ChangelogSection.ps1 -Version 0.2.0
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Version,
    [string] $Path = (Join-Path $PSScriptRoot '../CHANGELOG.md')
)

$ErrorActionPreference = 'Stop'
$section = [System.Collections.Generic.List[string]]::new()
$inside = $false
$fence = $false
foreach ($line in Get-Content -LiteralPath $Path) {
    if ($line -match '^\s*(```|~~~)') { $fence = -not $fence }
    if (-not $fence -and $line -match '^##\s+\[?v?([^\]\s]+)\]?') {
        if ($inside) { break }
        $inside = $Matches[1] -eq $Version
        continue
    }
    if ($inside) { $section.Add($line) }
}

# Drop the blank lines around the section.
$text = ($section -join "`n").Trim("`n", "`r", ' ')
if ($text) { $text }
