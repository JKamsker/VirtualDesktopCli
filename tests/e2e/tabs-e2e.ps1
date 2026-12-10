<#
.SYNOPSIS
  End-to-end test of `vd tab` against a real browser (Microsoft Edge with the vd tabs bridge extension) and,
  optionally, a real Windows Terminal. It REGISTERS a native-messaging host (vd setup), starts browsers and creates,
  switches and removes desktops, so run it only on a throwaway machine (CI runner, VM), never on a desktop you use.

.DESCRIPTION
  -Part browser:
    vd setup edge (registers the native host, copies the extension), starts Edge with a fresh profile, the unpacked
    extension and five local test pages, waits for the extension to connect, then checks tab list, tab move (new window
    on a new desktop, a comma list into that window, --new-window split), tab focus, tab close, layout save + plan,
    and layout apply + rollback.
  -Part terminal:
    starts Windows Terminal (-TerminalExe) with two tabs and checks tab list --app terminal, tab rename (+ --clear) and
    tab show --content. Without -TerminalExe the part is skipped with a message.
  Run by .github/workflows/e2e-tabs.yml; prints diagnostics (and saves a screenshot) when a step fails.

.EXAMPLE
  ./tests/e2e/tabs-e2e.ps1 -Vd ./src/Vd.Cli/bin/Release/net10.0/vd.exe -Part browser
#>
param(
    [Parameter(Mandatory)] [string] $Vd,
    [ValidateSet('browser', 'terminal')] [string] $Part = 'browser',
    # Windows Terminal's WindowsTerminal.exe (or wt.exe); empty skips the terminal part.
    [string] $TerminalExe = '',
    # Where pages, profiles, layout files and failure artifacts go.
    [string] $WorkDir = (Join-Path ([IO.Path]::GetTempPath()) 'vd-e2e'),
    # Seconds to wait for the extension to connect.
    [int] $ConnectTimeout = 90,
    # How Edge gets the unpacked extension: 'auto' tries 'switch' (--load-extension plus the feature switch that
    # re-enables it), then 'devtools-pipe' (CDP Extensions.loadUnpacked); 'plain' is --load-extension alone.
    [ValidateSet('auto', 'switch', 'plain', 'devtools-pipe')] [string] $LoadStrategy = 'auto'
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false   # vd's exit codes are checked below
$Vd = (Resolve-Path $Vd).Path
$null = New-Item -ItemType Directory -Force $WorkDir
$WorkDir = (Get-Item $WorkDir).FullName
$stderrFile = Join-Path $WorkDir "vd-stderr-$PID.txt"
$ExtensionId = 'pnhelfhijkfnpojlfgdmchjpcamdccpg'
$DebugPort = 9339

function Step([string] $text) { Write-Host "`n=== $text" -ForegroundColor Cyan }

function Assert([bool] $condition, [string] $message) {
    if (-not $condition) { throw "ASSERTION FAILED: $message" }
    Write-Host "  ok: $message"
}

# Runs vd with --json and returns the parsed envelope; fails unless the exit code is $Expect.
function Vd([string[]] $Arguments, [int] $Expect = 0, [switch] $Quiet) {
    $stdout = & $Vd @Arguments --json 2> $stderrFile
    $code = $LASTEXITCODE
    $text = ($stdout | Out-String).Trim()
    if (-not $Quiet) { Write-Host "  > vd $($Arguments -join ' ') --json  (exit $code)" }
    if ($code -ne $Expect) {
        Write-Host $text
        Get-Content $stderrFile -ErrorAction SilentlyContinue | Write-Host
        throw "vd $($Arguments -join ' ') exited $code, expected $Expect."
    }
    $envelope = $text | ConvertFrom-Json
    if (-not $Quiet) { foreach ($w in @($envelope.meta.warnings)) { if ($w) { Write-Host "    warning: $w" -ForegroundColor Yellow } } }
    return $envelope
}

function Desktops { @((Vd @('desktop', 'list') -Quiet).data) }
function CurrentDesktopId { "$((Desktops | Where-Object isCurrent).id)" }
function Windows { @((Vd @('window', 'list') -Quiet).data) }
function Tabs([string] $App = 'edge') { @((Vd @('tab', 'list', '--app', $App) -Quiet).data) }

# Polls until $Condition (given the tab list) holds, or fails after $Seconds.
function WaitTabs([scriptblock] $Condition, [string] $What, [int] $Seconds = 15, [string] $App = 'edge') {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ($true) {
        $tabs = Tabs $App
        if (& $Condition $tabs) { return $tabs }
        if ((Get-Date) -gt $deadline) { throw "Timed out after $Seconds s waiting for: $What" }
        Start-Sleep -Milliseconds 500
    }
}

function Show-Tabs($tabs) {
    $tabs | ForEach-Object { "    {0,-18} {1,-10} desktop {2,-2} active={3,-5} {4}  <{5}>" -f $_.id, $_.window, $_.desktop.number, $_.active, $_.title, $_.url } | Write-Host
}

function Save-Screenshot([string] $name) {
    try {
        Add-Type -AssemblyName System.Windows.Forms, System.Drawing
        $bounds = [Windows.Forms.SystemInformation]::VirtualScreen
        $bitmap = New-Object Drawing.Bitmap $bounds.Width, $bounds.Height
        $graphics = [Drawing.Graphics]::FromImage($bitmap)
        $graphics.CopyFromScreen($bounds.Location, [Drawing.Point]::Empty, $bounds.Size)
        $path = Join-Path $WorkDir "$name.png"
        $bitmap.Save($path, [Drawing.Imaging.ImageFormat]::Png)
        $graphics.Dispose(); $bitmap.Dispose()
        Write-Host "Screenshot: $path"
    } catch {
        Write-Host "No screenshot: $_"
    }
}

function Show-Diagnostics {
    Write-Host "`n=== Diagnostics" -ForegroundColor Yellow
    Save-Screenshot "failure-$Part"
    & $Vd doctor --verbose
    & $Vd desktop list
    & $Vd window list
    & $Vd tab list --verbose
    Write-Host "--- processes"
    Get-CimInstance Win32_Process -Filter "Name='msedge.exe' or Name='vd.exe' or Name='node.exe' or Name='WindowsTerminal.exe' or Name='cmd.exe'" |
        ForEach-Object { "  {0,6} <- {1,6} {2}" -f $_.ProcessId, $_.ParentProcessId, $_.CommandLine } | Write-Host
    Write-Host "--- vd pipes"
    Get-ChildItem '\\.\pipe\' -ErrorAction SilentlyContinue | Where-Object Name -Like 'vd-tabs.*' | ForEach-Object { "  $($_.Name)" } | Write-Host
    Write-Host "--- native host registration"
    Get-Item 'HKCU:\Software\Microsoft\Edge\NativeMessagingHosts\com.jkamsker.vd' -ErrorAction SilentlyContinue | Out-String | Write-Host
    $manifest = Join-Path $env:LOCALAPPDATA 'vd\native-host\chromium.json'
    if (Test-Path $manifest) { Get-Content $manifest | Write-Host }
    Write-Host "--- Edge policies"
    foreach ($key in 'HKLM:\SOFTWARE\Policies\Microsoft\Edge', 'HKCU:\SOFTWARE\Policies\Microsoft\Edge') {
        if (Test-Path $key) { Get-ItemProperty $key | Out-String | Write-Host }
    }
    Write-Host "--- DevTools targets"
    try { (Invoke-RestMethod "http://127.0.0.1:$DebugPort/json/list" -TimeoutSec 3) | ForEach-Object { "  $($_.type) $($_.url)" } | Write-Host } catch { Write-Host "  (none: $($_.Exception.Message))" }
    Get-ChildItem $WorkDir -Filter '*.log' -ErrorAction SilentlyContinue | ForEach-Object {
        Write-Host "--- $($_.FullName) (last 60 lines)"; Get-Content $_.FullName -Tail 60 | Write-Host
    }
    $logs = Join-Path $env:LOCALAPPDATA 'vd\logs'
    if (Test-Path $logs) {
        Get-ChildItem $logs -Filter *.log | ForEach-Object { Write-Host "--- $($_.FullName)"; Get-Content $_.FullName | Write-Host }
    }
}

# ---------------------------------------------------------------------------------------------------------------- browser

$Pages = [ordered]@{
    lantern = 'Lantern Field Notes (vd e2e)'
    harbor  = 'Harbor Tide Tables (vd e2e)'
    meadow  = 'Meadow Seed Catalog (vd e2e)'
    orchard = 'Orchard Pruning Guide (vd e2e)'
    scratch = 'Scratch Pad To Close (vd e2e)'
}

function Tab($tabs, [string] $page) { $tabs | Where-Object { $_.url -like "*/$page.html" } | Select-Object -First 1 }

function EdgeProcessesOf([string] $edgeProfile) {
    Get-CimInstance Win32_Process -Filter "Name='msedge.exe'" | Where-Object { $_.CommandLine -like "*$edgeProfile*" }
}

function Stop-Edge([string] $edgeProfile) {
    EdgeProcessesOf $edgeProfile | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    Start-Sleep -Seconds 2
}

function Find-Edge {
    foreach ($hive in 'HKCU:', 'HKLM:') {
        $key = "$hive\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe"
        $path = (Get-ItemProperty $key -ErrorAction SilentlyContinue).'(default)'
        if ($path -and (Test-Path $path.Trim('"'))) { return $path.Trim('"') }
    }
    $fallback = Join-Path ${env:ProgramFiles(x86)} 'Microsoft\Edge\Application\msedge.exe'
    if (Test-Path $fallback) { return $fallback }
    return $null
}

function Quote([string] $arg) { if ($arg -match '\s') { "`"$arg`"" } else { $arg } }

# True once the extension's service worker shows up as a DevTools target.
function ExtensionRunning {
    try {
        return [bool]((Invoke-RestMethod "http://127.0.0.1:$DebugPort/json/list" -TimeoutSec 2) | Where-Object { $_.url -like "chrome-extension://$ExtensionId/*" })
    } catch { return $false }
}

function EdgeConnected {
    $tabs = Tabs
    return [bool]($tabs | Where-Object { $_.url -like '*/lantern.html' })
}

function Invoke-BrowserPart {
    Step 'Preflight'
    Write-Host "OS: $([Environment]::OSVersion.VersionString), session $((Get-Process -Id $PID).SessionId), user $env:USERNAME"
    $elevated = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    Write-Host "Elevated: $elevated, EnableLUA: $((Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System' -ErrorAction SilentlyContinue).EnableLUA)"
    $edge = Find-Edge
    Assert ($null -ne $edge) "Microsoft Edge is installed ($edge)"
    Write-Host "Edge version: $((Get-Item $edge).VersionInfo.ProductVersion)"
    $doctor = (Vd @('doctor')).data
    Assert $doctor.healthy "doctor reports healthy (variant $($doctor.variant), build $($doctor.windowsBuild))"
    $origin = CurrentDesktopId

    Step 'vd setup edge'
    $setup = (Vd @('setup', 'edge', '--no-open', '--no-wait')).data
    $status = $setup.browsers | Where-Object browser -EQ 'edge'
    Write-Host "  host: $($setup.hostExecutable)"
    Write-Host "  extension: $($status.extensionDirectory), route $($status.route)"
    Assert $status.registered 'the native host is registered for Edge'
    Assert (Test-Path (Join-Path $status.extensionDirectory 'manifest.json')) 'the extension was copied'
    Assert (Test-Path $setup.hostExecutable) 'the host copy exists'
    $extension = $status.extensionDirectory

    Step 'test pages'
    $pagesDir = Join-Path $WorkDir 'pages'
    $null = New-Item -ItemType Directory -Force $pagesDir
    $urls = foreach ($page in $Pages.Keys) {
        $file = Join-Path $pagesDir "$page.html"
        Set-Content $file "<!doctype html><meta charset=utf-8><title>$($Pages[$page])</title><h1>$($Pages[$page])</h1><p>A fictional page for the vd tabs end-to-end test.</p>" -Encoding utf8
        ([Uri] $file).AbsoluteUri
    }
    $urls | ForEach-Object { Write-Host "  $_" }

    # Branded Chrome 137+ ignores --load-extension unless the DisableLoadExtensionCommandLineSwitch feature is turned
    # off ('switch'). Where that stops working too, the extension is loaded through the DevTools pipe
    # (Extensions.loadUnpacked, see load-extension.mjs). 'plain' is --load-extension alone, for comparison.
    # Checked on windows-2025 with Edge 158 (Dec 2026): all three work; Edge still honors plain --load-extension.
    $features = 'msEdgeWelcomePage,msImplicitSignin'
    $common = @('--no-first-run', '--no-default-browser-check', '--disable-sync', '--hide-crash-restore-bubble', '--start-maximized')
    $strategies = if ($LoadStrategy -eq 'auto') { @('switch', 'devtools-pipe') } else { @($LoadStrategy) }
    $connected = $false
    foreach ($name in $strategies) {
        $strategy = @{ Name = $name; Wait = 25 }
        $edgeProfile = Join-Path $WorkDir "edge-profile-$name"
        Step "start Edge (load the extension: $name)"
        if ($name -ne 'devtools-pipe') {
            $disabled = if ($name -eq 'switch') { "DisableLoadExtensionCommandLineSwitch,$features" } else { $features }
            $edgeArgs = @("--user-data-dir=$edgeProfile", "--remote-debugging-port=$DebugPort", "--load-extension=$extension",
                "--disable-features=$disabled", '--enable-logging=stderr') + $common + $urls
            Start-Process $edge -ArgumentList ($edgeArgs | ForEach-Object { Quote $_ }) `
                -RedirectStandardError (Join-Path $WorkDir "edge-$name.log") -RedirectStandardOutput (Join-Path $WorkDir "edge-$name.out.log")
        } else {
            $node = (Get-Command node -ErrorAction SilentlyContinue).Source
            if (-not $node) { Write-Host 'node is not installed; cannot try the DevTools pipe.'; continue }
            $helper = Join-Path $PSScriptRoot 'load-extension.mjs'
            $edgeArgs = @($helper, $edge, $extension, "--user-data-dir=$edgeProfile", "--disable-features=$features") + $common + $urls
            $script:NodeHelper = Start-Process $node -ArgumentList ($edgeArgs | ForEach-Object { Quote $_ }) -PassThru `
                -RedirectStandardOutput (Join-Path $WorkDir 'edge-devtools-pipe.out.log') -RedirectStandardError (Join-Path $WorkDir 'edge-devtools-pipe.log')
        }

        $deadline = (Get-Date).AddSeconds($strategy.Wait)
        $loaded = $false
        while ((Get-Date) -lt $deadline) {
            Start-Sleep -Seconds 2
            if (EdgeConnected) { $connected = $true; break }
            if (-not $loaded -and $strategy.Name -ne 'devtools-pipe' -and (ExtensionRunning)) {
                $loaded = $true
                Write-Host "  the extension's service worker runs; waiting for it to connect to vd"
                $deadline = (Get-Date).AddSeconds($ConnectTimeout)
            }
            if (-not $loaded -and $strategy.Name -eq 'devtools-pipe') {
                $out = Get-Content (Join-Path $WorkDir 'edge-devtools-pipe.out.log') -ErrorAction SilentlyContinue
                if ($out -match '^LOADED ') {
                    $loaded = $true
                    Write-Host "  $($out -match '^(BROWSER|LOADED) ' -join "`n  ")"
                    $deadline = (Get-Date).AddSeconds($ConnectTimeout)
                } elseif ($out -match '^(FAILED|EXITED) ') {
                    Write-Host "  $($out -join "`n  ")"; break
                }
            }
        }
        if ($connected) {
            Write-Host "Edge connected; the extension was loaded via: $($strategy.Name)" -ForegroundColor Green
            if ($env:GITHUB_STEP_SUMMARY) {
                Add-Content $env:GITHUB_STEP_SUMMARY "Edge $((Get-Item $edge).VersionInfo.ProductVersion): extension loaded via '$($strategy.Name)'."
            }
            $script:EdgeProfile = $edgeProfile
            break
        }
        Write-Host "Strategy '$($strategy.Name)' did not connect (extension loaded: $loaded)." -ForegroundColor Yellow
        if ($loaded) { throw "Edge loaded the extension ($($strategy.Name)) but it did not connect to vd within $ConnectTimeout s." }
        Save-Screenshot "edge-$($strategy.Name)"
        Stop-Edge $edgeProfile
        if ($script:NodeHelper) { Stop-Process -Id $script:NodeHelper.Id -Force -ErrorAction SilentlyContinue }
    }
    Assert $connected 'the Edge extension connected to vd'

    Step 'doctor sees the connected browser'
    & $Vd doctor

    Step 'tab list'
    $tabs = WaitTabs { param($t) @($Pages.Keys | Where-Object { $p = $_; (Tab $t $p).title -eq $Pages[$p] -and (Tab $t $p).window }).Count -eq $Pages.Count } `
        'every test page listed with its title and window' -Seconds 30
    Show-Tabs $tabs
    foreach ($page in $Pages.Keys) {
        $t = Tab $tabs $page
        Assert ($t.title -eq $Pages[$page] -and $t.url -like "file:///*/$page.html" -and $t.id -match '^edge:\d+$') "$($t.id) '$($t.title)' <$($t.url)>"
    }
    $w0 = (Tab $tabs 'lantern').window
    Assert (@($Pages.Keys | Where-Object { (Tab $tabs $_).window -eq $w0 }).Count -eq $Pages.Count) "all pages share window $w0"
    Assert (@($Pages.Keys | Where-Object { "$((Tab $tabs $_).desktop.id)" -eq $origin }).Count -eq $Pages.Count) 'all pages are on the current desktop'
    $homeWindow = Windows | Where-Object handle -EQ $w0
    Assert ($homeWindow.processName -eq 'msedge') "window $w0 is an msedge window ('$($homeWindow.title)')"

    Step 'tab move: one tab into a new window on a new desktop'
    $target = (Vd @('desktop', 'create', '--name', 'vd-e2e-tabs')).data
    $script:CreatedDesktops += "$($target.id)"
    $lantern = Tab $tabs 'lantern'
    $move = (Vd @('tab', 'move', $lantern.id, "$($target.id)")).data
    Assert ($move.moves.Count -eq 1 -and $move.moves[0].kind -eq 'new-window') "moved as 'new-window' into $($move.moves[0].window)"
    $w1 = $move.moves[0].window
    Assert ($w1 -and $w1 -ne $w0) 'the new window is not the original one'
    $tabs = WaitTabs { param($t) (Tab $t 'lantern').window -eq $w1 } "lantern in window $w1"
    Show-Tabs $tabs
    Assert ("$((Tab $tabs 'lantern').desktop.id)" -eq "$($target.id)") 'tab list shows the tab on the new desktop'
    $window = Windows | Where-Object handle -EQ $w1
    Assert ($window.processName -eq 'msedge' -and "$($window.desktop.id)" -eq "$($target.id)") "window list shows Edge window $w1 on the new desktop"
    Assert ((CurrentDesktopId) -eq $origin) 'the user stays on the original desktop'

    Step 'tab move: a comma list of two tabs joins that window'
    $ids = "$((Tab $tabs 'harbor').id),$((Tab $tabs 'meadow').id)"
    $move = (Vd @('tab', 'move', $ids, "$($target.id)")).data
    Assert ($move.moves.Count -eq 1 -and $move.moves[0].kind -eq 'existing-window' -and $move.moves[0].tabs.Count -eq 2) "moved 2 tabs as 'existing-window'"
    Assert ($move.moves[0].window -eq $w1) "into window $w1"
    $tabs = WaitTabs { param($t) (Tab $t 'harbor').window -eq $w1 -and (Tab $t 'meadow').window -eq $w1 } "harbor and meadow in window $w1"
    Show-Tabs $tabs
    foreach ($page in 'harbor', 'meadow') {
        Assert ("$((Tab $tabs $page).desktop.id)" -eq "$($target.id)") "$page is on the new desktop"
    }
    Assert ((Tab $tabs 'orchard').window -eq $w0) 'orchard stayed in the original window'

    Step 'tab move --new-window: split a tab into its own window on the same desktop'
    $meadow = Tab $tabs 'meadow'
    $move = (Vd @('tab', 'move', $meadow.id, "$($target.id)", '--new-window')).data
    Assert ($move.moves.Count -eq 1 -and $move.moves[0].kind -eq 'new-window') "moved as 'new-window' into $($move.moves[0].window)"
    $w2 = $move.moves[0].window
    Assert ($w2 -and $w2 -ne $w1 -and $w2 -ne $w0) 'a third window'
    $tabs = WaitTabs { param($t) (Tab $t 'meadow').window -eq $w2 } "meadow in window $w2"
    Show-Tabs $tabs
    Assert ("$((Tab $tabs 'meadow').desktop.id)" -eq "$($target.id)") 'the split tab is still on the new desktop'
    Assert ((Tab $tabs 'harbor').window -eq $w1 -and (Tab $tabs 'lantern').window -eq $w1) "the other tabs stay in $w1"
    Assert ("$((Windows | Where-Object handle -EQ $w2).desktop.id)" -eq "$($target.id)") "window list shows $w2 on the new desktop"

    Step 'tab focus: a tab on another desktop'
    $focus = (Vd @('tab', 'focus', (Tab $tabs 'harbor').id)).data
    Assert $focus.switchedDesktop 'focus switched desktops'
    Assert ((CurrentDesktopId) -eq "$($target.id)") 'the new desktop is current'
    $tabs = WaitTabs { param($t) (Tab $t 'harbor').active } 'harbor is the active tab of its window'
    Assert (-not (Tab $tabs 'lantern').active) 'lantern is no longer active'
    $null = Vd @('desktop', 'switch', $origin, '--no-animation')
    Assert ((CurrentDesktopId) -eq $origin) 'switched back'

    Step 'tab focus: a background tab on this desktop'
    $background = @('orchard', 'scratch' | Where-Object { -not (Tab $tabs $_).active })[0]
    $focus = (Vd @('tab', 'focus', (Tab $tabs $background).id)).data
    Assert (-not $focus.switchedDesktop) 'no desktop switch'
    $tabs = WaitTabs { param($t) (Tab $t $background).active } "$background is now active"
    Assert ((CurrentDesktopId) -eq $origin) 'still on the original desktop'

    Step 'tab close'
    $scratch = Tab $tabs 'scratch'
    $closed = (Vd @('tab', 'close', $scratch.id, '--yes')).data
    Assert ($closed.closed.Count -eq 1 -and $closed.closed[0].id -eq $scratch.id) "closed $($scratch.id)"
    $tabs = WaitTabs { param($t) -not (Tab $t 'scratch') } 'the closed tab is gone'
    Show-Tabs $tabs
    Assert (@($Pages.Keys | Where-Object { Tab $tabs $_ }).Count -eq 4) 'the other four pages are still open'

    Step 'layout save + plan (no changes)'
    $saved = Join-Path $WorkDir 'saved.vd.yaml'
    Remove-Item $saved -ErrorAction SilentlyContinue
    $save = (Vd @('layout', 'save', $saved)).data
    Get-Content $saved | ForEach-Object { "    $_" } | Write-Host
    Assert ($save.tabs -ge 4) "saved $($save.tabs) tabs, $($save.windows) windows, $($save.desktops) desktops"
    $plan = (Vd @('layout', 'plan', $saved)).data
    Assert (@($plan.changes).Count -eq 0) "plan of the saved layout changes nothing ($($plan.inPlace) in place)"

    Step 'layout apply: move a tab to a new desktop'
    $layout = Join-Path $WorkDir 'move-harbor.vd.yaml'
    Set-Content $layout -Encoding utf8 @"
version: 1
desktops:
  - name: vd-e2e-layout
    tabs:
      - match: url:harbor.html
        window: own
"@
    $plan = (Vd @('layout', 'plan', $layout)).data
    $plan.changes | ForEach-Object { "    $($_.number). $($_.text)" } | Write-Host
    Assert (@($plan.changes | Where-Object kind -EQ 'desktop.create').Count -eq 1) 'plan creates the desktop'
    Assert (@($plan.changes | Where-Object kind -EQ 'tab.move').Count -eq 1) 'plan moves the tab'
    $apply = (Vd @('layout', 'apply', $layout, '--expect', $plan.planId, '--yes')).data
    Assert (@($apply.failed).Count -eq 0 -and $apply.journal) "applied (journal $($apply.journal))"
    $layoutDesktop = Desktops | Where-Object name -EQ 'vd-e2e-layout'
    Assert ($null -ne $layoutDesktop) "desktop 'vd-e2e-layout' exists ($($layoutDesktop.id))"
    $script:CreatedDesktops += "$($layoutDesktop.id)"
    $tabs = WaitTabs { param($t) "$((Tab $t 'harbor').desktop.id)" -eq "$($layoutDesktop.id)" } 'harbor on the layout desktop'
    Show-Tabs $tabs
    $w3 = (Tab $tabs 'harbor').window
    Assert ($w3 -and $w3 -notin @($w0, $w1, $w2)) "harbor got a window of its own ($w3)"
    Assert ((Tab $tabs 'lantern').window -eq $w1) 'lantern stayed where it was'
    Assert ((CurrentDesktopId) -eq $origin) 'the user stays on the original desktop'
    $replan = (Vd @('layout', 'plan', $layout)).data
    Assert (@($replan.changes).Count -eq 0) 'planning the layout again changes nothing'

    Step 'layout rollback'
    $rollback = $null
    for ($attempt = 1; $attempt -le 5; $attempt++) {
        $rollback = (Vd @('layout', 'rollback', $apply.journal, '--yes')).data
        @($rollback.undone) + @($rollback.blocked) + @($rollback.skipped) | Where-Object { $_ } | ForEach-Object { "    $($_.step). $($_.kind) $($_.outcome): $($_.text) $($_.reason)" } | Write-Host
        Assert (@($rollback.failed).Count -eq 0) "rollback attempt $attempt has no failures"
        if (@($rollback.blocked).Count -eq 0) { break }
        Write-Host "  $(@($rollback.blocked).Count) step(s) not yet undoable; retrying"
        Start-Sleep -Seconds 2
    }
    Assert (@($rollback.blocked).Count -eq 0) 'every step was undone'
    $tabs = WaitTabs { param($t) (Tab $t 'harbor').window -eq $w1 } "harbor back in window $w1"
    Show-Tabs $tabs
    Assert ("$((Tab $tabs 'harbor').desktop.id)" -eq "$($target.id)") 'harbor is back on its desktop'
    Assert (-not (Desktops | Where-Object id -EQ "$($layoutDesktop.id)")) 'the desktop the layout created is removed'
    Assert ((CurrentDesktopId) -eq $origin) 'the user stays on the original desktop'

    Write-Host "`nBrowser tabs e2e passed." -ForegroundColor Green
}

# --------------------------------------------------------------------------------------------------------------- terminal

function Invoke-TerminalPart {
    if (-not $TerminalExe -or -not (Test-Path $TerminalExe)) {
        Write-Host "SKIPPED: Windows Terminal is not available on this machine (no -TerminalExe; the install step did not provide one)." -ForegroundColor Yellow
        if ($env:GITHUB_STEP_SUMMARY) { Add-Content $env:GITHUB_STEP_SUMMARY "Windows Terminal part skipped: Terminal could not be installed on this runner." }
        return
    }

    Step 'start Windows Terminal with two tabs'
    Write-Host "Terminal: $TerminalExe ($((Get-Item $TerminalExe).VersionInfo.ProductVersion))"
    $before = @(Windows | Where-Object processName -EQ 'WindowsTerminal' | ForEach-Object handle)
    $script:TerminalProcess = Start-Process $TerminalExe -PassThru -ArgumentList '-w', 'new', 'new-tab', 'cmd', '/k', 'echo', 'VD_E2E_ALPHA_MARKER', ';', 'new-tab', 'cmd', '/k', 'echo', 'VD_E2E_BETA_MARKER'
    $handle = $null
    $deadline = (Get-Date).AddSeconds(60)
    while (-not $handle -and (Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 1
        $handle = Windows | Where-Object { $_.processName -eq 'WindowsTerminal' -and $_.handle -notin $before } | Select-Object -First 1 -ExpandProperty handle
    }
    Assert ($null -ne $handle) "a Windows Terminal window appeared ($handle)"
    $tabs = WaitTabs { param($t) @($t | Where-Object window -EQ $handle).Count -ge 2 } "two tabs in Terminal window $handle" -Seconds 30 -App terminal
    $tabs = @($tabs | Where-Object window -EQ $handle)
    Show-Tabs $tabs
    Assert ($tabs.Count -eq 2) "tab list --app terminal shows 2 tabs: $($tabs.id -join ', ')"
    Assert (@($tabs | Where-Object { $_.app -eq 'terminal' -and -not $_.partial -and "$($_.desktop.id)" -eq (CurrentDesktopId) }).Count -eq 2) 'both are full entries on the current desktop'
    $first = $tabs | Where-Object index -EQ 0
    $second = $tabs | Where-Object index -EQ 1
    Assert ($first -and $second) 'tabs have indexes 0 and 1'

    Step 'tab show --content'
    foreach ($pair in @(@($first, 'VD_E2E_ALPHA_MARKER'), @($second, 'VD_E2E_BETA_MARKER'))) {
        $shown = $null
        for ($attempt = 0; $attempt -lt 10; $attempt++) {
            $shown = (Vd @('tab', 'show', $pair[0].id, '--content', '--lines', '40')).data
            if ($shown.content -match $pair[1]) { break }
            Start-Sleep -Seconds 1
        }
        Write-Host ($shown.content -split "`n" | Where-Object { $_.Trim() } | ForEach-Object { "    | $_" } | Out-String)
        Assert ($shown.content -match $pair[1]) "$($pair[0].id) shows its output ($($pair[1]))"
    }

    Step 'tab rename'
    $renamed = (Vd @('tab', 'rename', $first.id, 'vd e2e renamed tab')).data
    Assert ($renamed.newTitle -eq 'vd e2e renamed tab') "renamed $($first.id) (was '$($renamed.oldTitle)')"
    $tabs = WaitTabs { param($t) ($t | Where-Object id -EQ $first.id).title -eq 'vd e2e renamed tab' } 'the new title in tab list' -App terminal
    Assert (($tabs | Where-Object id -EQ $second.id).title -ne 'vd e2e renamed tab') 'the other tab kept its title'
    $null = Vd @('tab', 'rename', $first.id, '--clear')
    $tabs = WaitTabs { param($t) ($t | Where-Object id -EQ $first.id).title -ne 'vd e2e renamed tab' } 'the title is back to the shell''s' -App terminal
    Write-Host "  title after --clear: '$(($tabs | Where-Object id -EQ $first.id).title)'"

    Write-Host "`nTerminal tabs e2e passed." -ForegroundColor Green
}

# ------------------------------------------------------------------------------------------------------------------- main

$script:CreatedDesktops = @()
$script:NodeHelper = $null
$script:EdgeProfile = $null
$script:TerminalProcess = $null
$failed = $false
try {
    if ($Part -eq 'browser') { Invoke-BrowserPart } else { Invoke-TerminalPart }
}
catch {
    $failed = $true
    Write-Host "`n$_" -ForegroundColor Red
    Write-Host $_.ScriptStackTrace
    Show-Diagnostics
}
finally {
    Get-Process msedge -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    if ($script:NodeHelper) { Stop-Process -Id $script:NodeHelper.Id -Force -ErrorAction SilentlyContinue }
    # Only the Terminal this script started: the runner's own console can be a Windows Terminal window too.
    if ($script:TerminalProcess) {
        $portable = (Get-Item $TerminalExe).FullName
        Get-CimInstance Win32_Process -Filter "Name='WindowsTerminal.exe'" | Where-Object ExecutablePath -EQ $portable |
            ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    }
    foreach ($id in $script:CreatedDesktops) {
        try {
            if ((& $Vd desktop list --json 2> $null | Out-String | ConvertFrom-Json).data | Where-Object id -EQ $id) {
                & $Vd desktop remove $id --yes | Out-Null
            }
        } catch {
            Write-Host "Could not remove desktop $($id): $_" -ForegroundColor Yellow
        }
    }
    Remove-Item $stderrFile -ErrorAction SilentlyContinue
}
if ($failed) { exit 1 }
