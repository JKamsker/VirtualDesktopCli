<#
.SYNOPSIS
  Live smoke test of vd against the real virtual desktop shell. It CHANGES desktops and windows, so run it only on a
  throwaway machine (CI runner, VM), never on a desktop you work on.

.DESCRIPTION
  doctor, desktop list/create/rename/switch/move/remove and window move/pin/unpin, all with --json and assertions.
  Features the Windows build lacks (names, reorder, wallpapers) are checked to fail with kind 'unsupported' instead.
  Run by .github/workflows/windows-smoke.yml; prints diagnostics when a step fails.

.EXAMPLE
  ./tests/smoke/windows-smoke.ps1 -Vd ./src/Vd.Cli/bin/Release/net10.0/vd.exe -ExpectVariant I
#>
param(
    [Parameter(Mandatory)] [string] $Vd,
    # The interface variant this machine must report (docs/windows-versions.md); empty to accept any.
    [string] $ExpectVariant = ''
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false   # vd's exit codes are checked below
$Vd = (Resolve-Path $Vd).Path
$marker = "vd-smoke-$PID"
$stderrFile = Join-Path ([IO.Path]::GetTempPath()) "$marker-stderr.txt"

function Step([string] $text) { Write-Host "`n=== $text" -ForegroundColor Cyan }

function Assert([bool] $condition, [string] $message) {
    if (-not $condition) { throw "ASSERTION FAILED: $message" }
    Write-Host "  ok: $message"
}

# Runs vd with --json and returns the parsed envelope; fails unless the exit code is $Expect.
function Vd([string[]] $Arguments, [int] $Expect = 0) {
    $stdout = & $Vd @Arguments --json 2> $stderrFile
    $code = $LASTEXITCODE
    $text = ($stdout | Out-String).Trim()
    Write-Host "  > vd $($Arguments -join ' ') --json  (exit $code)"
    if ($code -ne $Expect) {
        Write-Host $text
        Get-Content $stderrFile -ErrorAction SilentlyContinue | Write-Host
        throw "vd $($Arguments -join ' ') exited $code, expected $Expect."
    }
    return $text | ConvertFrom-Json
}

function Desktops { (Vd @('desktop', 'list')).data }

function Window([string] $handle) { (Vd @('window', 'list')).data | Where-Object handle -EQ $handle }

$form = $null
$id = $null   # the smoke desktop, once created; `finally` removes it if a failure left it behind
try {
    Step 'Preflight: interactive session with explorer'
    Write-Host "OS: $([Environment]::OSVersion.VersionString), arch: $env:PROCESSOR_ARCHITECTURE"
    Write-Host "Session: $((Get-Process -Id $PID).SessionId), user: $env:USERNAME"
    qwinsta 2>$null | Write-Host
    Assert ($null -ne (Get-Process explorer -ErrorAction SilentlyContinue)) 'explorer.exe is running'

    Step 'vd doctor'
    & $Vd doctor
    $doctor = (Vd @('doctor')).data
    $caps = $doctor.capabilities
    Write-Host "Variant: $($doctor.variant), build $($doctor.windowsBuild).$($doctor.ubr)"
    Assert $doctor.healthy 'doctor reports healthy'
    if ($ExpectVariant) { Assert ($doctor.variant -eq $ExpectVariant) "variant is $ExpectVariant" }

    Step 'desktop list'
    $before = @(Desktops)
    $origin = $before | Where-Object isCurrent
    Assert ($before.Count -ge 1) "$($before.Count) desktop(s) listed"
    Assert ($null -ne $origin) 'one desktop is current'

    Step 'desktop create'
    if ($caps.desktopNames) {
        $created = (Vd @('desktop', 'create', '--name', $marker)).data
        $id = "$($created.id)"
        Assert ($created.name -eq $marker) "created desktop is named $marker"
    } else {
        $unsupported = Vd @('desktop', 'create', '--name', $marker) -Expect 6
        Assert ($unsupported.error.kind -eq 'unsupported') 'create --name is unsupported without desktop names'
        $created = (Vd @('desktop', 'create')).data
    }
    $id = "$($created.id)"
    $after = @(Desktops)
    Assert ($after.Count -eq $before.Count + 1) 'one more desktop'
    Assert ($after[-1].id -eq $id) 'the new desktop is last'

    Step 'desktop rename'
    if ($caps.desktopNames) {
        $null = Vd @('desktop', 'rename', $id, "$marker-renamed")
        Assert ((@(Desktops) | Where-Object id -EQ $id).name -eq "$marker-renamed") 'rename is visible in desktop list'
    } else {
        $unsupported = Vd @('desktop', 'rename', $id, 'x') -Expect 6
        Assert ($unsupported.error.kind -eq 'unsupported') 'rename is unsupported'
    }

    Step 'desktop move (reorder)'
    if ($caps.reorderDesktops) {
        $null = Vd @('desktop', 'move', $id, 'first')
        Assert ((@(Desktops) | Where-Object id -EQ $id).number -eq 1) 'moved to position 1'
        $null = Vd @('desktop', 'move', $id, 'last')
        Assert (@(Desktops)[-1].id -eq $id) 'moved back to the end'
    } else {
        $unsupported = Vd @('desktop', 'move', $id, 'first') -Expect 6
        Assert ($unsupported.error.kind -eq 'unsupported') 'reorder is unsupported'
    }

    if (-not $caps.wallpapers) {
        Step 'desktop wallpaper'
        $unsupported = Vd @('desktop', 'wallpaper', $id, $Vd) -Expect 6
        Assert ($unsupported.error.kind -eq 'unsupported') 'per-desktop wallpaper is unsupported'
    }

    Step 'desktop switch and back'
    $null = Vd @('desktop', 'switch', $id)
    Assert ((@(Desktops) | Where-Object isCurrent).id -eq $id) "switched to the new desktop$(if ($caps.animatedSwitch) { ' (animated)' })"
    $null = Vd @('desktop', 'switch', "$($origin.id)", '--no-animation')
    Assert ((@(Desktops) | Where-Object isCurrent).id -eq "$($origin.id)") 'switched back (no animation)'

    Step 'open a window'
    # A WinForms window from Windows PowerShell: present on every image (x64 and ARM64), unlike classic Notepad.
    $script = "Add-Type -AssemblyName System.Windows.Forms; `$f = New-Object Windows.Forms.Form; `$f.Text = '$marker'; [Windows.Forms.Application]::Run(`$f)"
    $form = Start-Process powershell.exe -ArgumentList '-NoProfile', '-Command', $script -PassThru
    $window = $null
    for ($i = 0; $i -lt 60 -and -not $window; $i++) {
        Start-Sleep -Milliseconds 500
        $window = (Vd @('window', 'list')).data | Where-Object title -EQ $marker | Select-Object -First 1
    }
    Assert ($null -ne $window) "window '$marker' is listed ($($window.handle))"
    $handle = $window.handle

    Step 'window move'
    $null = Vd @('window', 'move', $handle, $id)
    Assert ("$((Window $handle).desktop.id)" -eq $id) 'window list shows the window on the new desktop'
    Assert ((@(Desktops) | Where-Object isCurrent).id -eq "$($origin.id)") 'the user stays on the original desktop'

    Step 'window pin / unpin'
    if ($caps.windowViews -ne $false) {
        $null = Vd @('window', 'pin', $handle)
        $pinned = Window $handle
        Assert ($pinned.pinned -and $pinned.onAllDesktops) 'window is pinned to all desktops'
        $null = Vd @('window', 'unpin', $handle)
        Assert (-not (Window $handle).pinned) 'window is unpinned'
    } else {
        # Windows 10 1607 to 1709 (variant A): pinning needs the window views vd does not call there.
        $unsupported = Vd @('window', 'pin', $handle) -Expect 6
        Assert ($unsupported.error.kind -eq 'unsupported') 'pinning is unsupported without window views'
    }

    Step 'desktop remove'
    $null = Vd @('window', 'move', $handle, $id)
    $removed = (Vd @('desktop', 'remove', $id, '--yes')).data
    Assert ("$($removed.removed.id)" -eq $id) 'removed the smoke desktop'
    $final = @(Desktops)
    Assert ($final.Count -eq $before.Count) 'desktop count is back to where it started'
    Assert (-not ($final | Where-Object id -EQ $id)) 'the smoke desktop is gone'
    Assert ("$((Window $handle).desktop.id)" -eq "$($removed.fallback.id)") 'its window moved to the fallback desktop'

    Write-Host "`nSmoke test passed." -ForegroundColor Green
}
catch {
    Write-Host "`n$_" -ForegroundColor Red
    Write-Host "`n=== Diagnostics" -ForegroundColor Yellow
    & $Vd doctor --verbose
    & $Vd desktop list
    & $Vd window list
    $logs = Join-Path $env:LOCALAPPDATA 'vd\logs'
    if (Test-Path $logs) {
        Get-ChildItem $logs -Filter *.log | ForEach-Object { Write-Host "--- $($_.FullName)"; Get-Content $_.FullName | Write-Host }
    }
    exit 1
}
finally {
    if ($form -and -not $form.HasExited) { Stop-Process -Id $form.Id -Force -ErrorAction SilentlyContinue }
    # A failure may have left the smoke desktop behind. Remove it, but only the one this script created.
    if ($id) {
        try {
            $left = (& $Vd desktop list --json 2> $null | Out-String | ConvertFrom-Json).data | Where-Object id -EQ $id
            if ($left) {
                Write-Host "Removing the smoke desktop $id that the failure left behind."
                & $Vd desktop remove $id --yes
            }
        } catch {
            Write-Host "Could not remove the smoke desktop $($id): $_" -ForegroundColor Yellow
        }
    }
    Remove-Item $stderrFile -ErrorAction SilentlyContinue
}
