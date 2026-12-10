<#
.SYNOPSIS
  Compact picture of every virtual desktop, its windows and their tabs, for planning a regrouping.

.DESCRIPTION
  Reads `vd desktop list`, `vd window list` and `vd tab list` (JSON) and prints one indented outline:

    DESKTOP 2 "Atlas Builder" [current] (6 windows)
      WIN 0x7D112A msedge  "Add the Atlas Request Builder…"
        TAB edge:1128593915  github.com/northwind/sandbox/pull/276  "Add the Atlas Request Builder…"
      WIN 0x40E0E WindowsTerminal  "PowerShell"
        TAB terminal:0x40E0E:2  "PowerShell"  generic  cwd=E:\Git\devtools

  With -Content it also reads generically named Terminal tabs (PowerShell, cmd, bash…) on the
  current desktop, so a plan can name them after what they do. To read a background tab, vd selects
  it for a moment and then restores the previous selection. Terminal only exposes tabs of windows
  on the current desktop; others are marked "partial" and listed as their selected tab,
  terminal:0x…:active.

  "<- this session" marks the foreground window, but only when it is a terminal (the one running the
  agent, normally); any other foreground app gets no mark.

  -Json writes the raw data (desktops, windows, tabs, warnings, session window) instead.
#>
param(
    [switch]$Content,
    [switch]$Json,
    [int]$TitleWidth = 60
)

# vd writes UTF-8; without this, a captured run decodes it in the console code page (cp850 and the like),
# and titles with umlauts, dashes or spinner glyphs arrive garbled.
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)

$ErrorActionPreference = 'Stop'

if (-not (Get-Command vd -ErrorAction SilentlyContinue)) {
    Write-Error "vd is not installed. Install it with: dotnet tool install -g VirtualDesktopCli"
}

function Invoke-Vd([string[]]$Arguments) {
    $raw = & vd @Arguments --json 2>$null
    $envelope = ($raw -join "`n") | ConvertFrom-Json
    if (-not $envelope.ok) { throw "vd $($Arguments -join ' ') failed: $($envelope.error.message)" }
    return $envelope
}

function Short([string]$text, [int]$width) {
    if ([string]::IsNullOrEmpty($text)) { return '' }
    $clean = ($text -replace '[\u200B-\u200F\u2060\uFEFF]', '') -replace '\s+', ' '
    if ($clean.Length -le $width) { return $clean }
    return $clean.Substring(0, $width - 1) + '…'
}

function ShortUrl([string]$url) {
    if ([string]::IsNullOrEmpty($url)) { return '' }
    try { $uri = [Uri]$url } catch { return Short $url 60 }
    if ($uri.Scheme -notin 'http', 'https') { return Short $url 40 }
    $segments = $uri.AbsolutePath.Trim('/').Split('/', [StringSplitOptions]::RemoveEmptyEntries) | Select-Object -First 4
    return Short (($uri.Host -replace '^www\.', '') + '/' + ($segments -join '/')).TrimEnd('/') 60
}

$genericTitle = '^(Windows )?PowerShell( \d.*)?$|^pwsh$|^(Command Prompt|Eingabeaufforderung|Invite de commandes)$|^cmd(\.exe)?$|^(Ubuntu|Debian|kali-linux|openSUSE).*$|^(bash|zsh|sh|fish)$|^Developer (PowerShell|Command Prompt).*$|^[A-Za-z]:\\.*\.exe$'

$desktops = (Invoke-Vd @('desktop', 'list')).data
$windows = (Invoke-Vd @('window', 'list')).data
$tabEnvelope = Invoke-Vd @('tab', 'list')
$tabs = @($tabEnvelope.data)
$warnings = @($tabEnvelope.meta.warnings)
# The foreground window is usually the terminal running this agent; moving it takes the conversation out of view.
# Only a terminal host counts: if the user clicked into Edge meanwhile, nothing is "this session".
$terminalHosts = 'WindowsTerminal', 'conhost', 'OpenConsole', 'powershell', 'pwsh', 'cmd', 'wezterm-gui', 'alacritty', 'mintty', 'Code', 'Cursor'
$active = try { (Invoke-Vd @('window', 'show', 'active')).data } catch { $null }
$session = if ($active -and $active.processName -in $terminalHosts) { $active.handle } else { $null }

$current = ($desktops | Where-Object isCurrent).number
foreach ($tab in $tabs) {
    $tab | Add-Member -NotePropertyName generic -NotePropertyValue ($tab.app -eq 'terminal' -and $tab.title -match $genericTitle)
    $tab | Add-Member -NotePropertyName cwd -NotePropertyValue $null
    $tab | Add-Member -NotePropertyName recent -NotePropertyValue $null
    $readable = $tab.app -eq 'terminal' -and -not $tab.partial -and $tab.desktop.number -eq $current
    if ($Content -and $tab.generic -and $readable) {
        try {
            $text = (Invoke-Vd @('tab', 'show', $tab.id, '--content', '--lines', '12')).data.content
            $prompts = @($text -split "`n" | Where-Object { $_ -match '^(PS )?[A-Za-z]:\\[^>]*>' })
            if ($prompts) { $tab.cwd = ($prompts[-1] -replace '^(PS )?([A-Za-z]:\\[^>]*)>.*$', '$2') }
            $commands = @($prompts | ForEach-Object { ($_ -replace '^(PS )?[A-Za-z]:\\[^>]*>\s*', '').Trim() } | Where-Object { $_ })
            if ($commands) { $tab.recent = $commands[-1] }
        }
        catch { $tab.recent = "(could not read: $($_.Exception.Message))" }
    }
}

if ($Json) {
    [ordered]@{ desktops = $desktops; windows = $windows; tabs = $tabs; warnings = $warnings; sessionWindow = $session } |
        ConvertTo-Json -Depth 8
    return
}

# Group-Object returns nothing for no input, so with no tabs at all the lookup must still be a table.
$tabsByWindow = @{}
if ($tabs.Count -gt 0) { $tabsByWindow = $tabs | Group-Object window -AsHashTable -AsString }

function Show-Window($w) {
    $self = if ($w.handle -eq $session) { '  <- this session' } else { '' }
    "  WIN $($w.handle) $($w.processName)  `"$(Short $w.title $TitleWidth)`"$self"
    foreach ($t in @($tabsByWindow[$w.handle]) | Where-Object { $_ } | Sort-Object index) {
        $notes = @()
        if ($t.partial) { $notes += 'partial (other tabs hidden)' }
        if ($t.generic) { $notes += 'generic' }
        if ($t.cwd) { $notes += "cwd=$($t.cwd)" }
        if ($t.recent) { $notes += "last=`"$(Short $t.recent 50)`"" }
        if ($t.group) { $notes += "group=$($t.group)" }
        $url = ShortUrl $t.url
        "    TAB $($t.id)  $(if ($url) { "$url  " })`"$(Short $t.title $TitleWidth)`"$(if ($notes) { '  ' + ($notes -join ' ') })"
    }
}

foreach ($desktop in $desktops) {
    $mark = if ($desktop.isCurrent) { ' [current]' } else { '' }
    $onDesktop = @($windows | Where-Object { $_.desktop.number -eq $desktop.number -and -not $_.onAllDesktops })
    "DESKTOP $($desktop.number) `"$($desktop.displayName)`"$mark ($($onDesktop.Count) windows)"
    foreach ($w in $onDesktop) { Show-Window $w }
}

# Windows the shell could not place on a desktop (neither pinned nor on a known one). Listed so nothing is silently missing.
$numbers = @($desktops | ForEach-Object { $_.number })
$unknown = @($windows | Where-Object { -not $_.onAllDesktops -and ($null -eq $_.desktop -or $numbers -notcontains $_.desktop.number) })
if ($unknown) {
    "UNKNOWN DESKTOP ($($unknown.Count) windows; vd could not tell which desktop they are on)"
    foreach ($w in $unknown) { Show-Window $w }
}

$pinned = @($windows | Where-Object onAllDesktops)
if ($pinned) {
    "PINNED (all desktops; leave alone)"
    foreach ($w in $pinned) { "  WIN $($w.handle) $($w.processName)  `"$(Short $w.title $TitleWidth)`"" }
}

$unplaced = @($tabs | Where-Object { -not $_.window })
if ($unplaced) {
    "TABS IN UNIDENTIFIED WINDOWS (desktop unknown; address them by id)"
    foreach ($t in $unplaced) { "  TAB $($t.id)  $(ShortUrl $t.url)  `"$(Short $t.title $TitleWidth)`"" }
}

foreach ($warning in $warnings) { "NOTE $warning" }
