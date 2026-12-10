# Changelog

All notable changes to `vd` (NuGet package `VirtualDesktopCli`). Versions follow [Semantic Versioning](https://semver.org/). Every push to `main` is also published as a `-ci.N` prerelease; those are not listed here.

## 0.2.0

The first release that manages more than desktops and windows.

### Added

- **Browser tabs.** `vd tab list|show|move|focus|close` for Edge, Chrome, Brave and Firefox through a small browser extension and native messaging. Tabs move into an existing browser window on the target desktop, a whole window moves when all its tabs go, or a new window is opened (`--new-window`). Tab groups survive the move. Select tabs by id, comma-separated id lists, `domain:`, `url:`, exact `url=`, `title:`, `group:` or `window:`.
- **`vd setup`** registers `vd` with each installed browser and walks you through adding the extension. The browser runs a versioned copy of `vd`, so `dotnet tool update` is never blocked; `vd setup` restarts outdated helpers. In 0.2.0, Firefox gets a temporary add-on that has to be re-added after each Firefox restart (`vd setup firefox`), because no signed build is published yet.
- **Windows Terminal tabs** through UI Automation, with no setup: list, focus, `vd tab rename` (and `--clear`), and `vd tab show --content` to see what a tab is doing. Terminal windows on other desktops are listed with `:active` ids.
- **Declarative layouts.** `vd layout plan|apply|rollback|save|history` with YAML or JSON files. Every change is journaled before it is made, so a full or partial apply can be rolled back; plan ids (`apply --expect`) guarantee you apply the plan you reviewed.
- **Older Windows.** Windows 10 1607+, Windows 11 21H2+ and Windows Server 2016+ through nine shell interface variants chosen by build number. Features a build lacks fail with a clear `unsupported` error; `vd doctor` shows the variant and feature list.
- **Agent skill** `organize-desktops` (also in the [JKamsker/Skills](https://github.com/JKamsker/Skills) marketplace): snapshot, propose named desktops as a map and a layout file, apply after approval, roll back on request.
- Standalone self-contained `vd.exe` zips for win-x64 and win-arm64 on every release, and a Scoop manifest: `scoop install https://github.com/JKamsker/VirtualDesktopCli/releases/latest/download/vd.json`.
- **Shell completion for PowerShell.** `vd completion powershell | Out-String | Invoke-Expression` (in `$PROFILE`) completes commands, aliases and flags from vd's own command tree, plus desktop names, layout files, journal ids, `--app` and other values.
- **`launch:` entries in layouts.** A desktop entry can start programs (`run:` with `args:` and `window:`) and open pages (`url:`, optionally `browser:`) when they are missing; `apply` waits for the window or tab (`timeout:`, default 20s) and moves it like any other rule. Plan and apply show the exact command, `--no-launch` skips them, `--dry-run` never starts anything, and rollback moves launched windows back but never closes a program. Pages are recognized by host and path, so redirects do not open them again; arguments that cmd.exe would run as commands are refused for `.cmd`/`.bat` programs.
- **`vd layout watch FILE`** keeps a layout's window rules applied to new windows until Ctrl+C: each new window that matches a rule is moved once, and windows that were already open or that you moved are left alone (`--existing` places open ones once). Every move is journaled, so `vd layout rollback` undoes a session. `--install` starts it hidden at every sign-in from a `vd-layout-watch.cmd` in the Startup folder; `--status` and `--uninstall` manage it. `--json` streams JSON Lines. It reconnects after an Explorer restart (backing off, giving up after 10 failed looks in a row) and logs every event to `%LOCALAPPDATA%\vd\logs\watch-<date>.log`.

### Changed

- Unknown options are errors (exit 2) instead of being ignored, so a mistyped `--dryrun` can no longer run the real change.
- Moves keep you on the desktop you are looking at unless you pass `--follow`.
- Multi-window and multi-tab moves report partial success (`data.failed`) and keep going.
- `vd doctor` exits 6 when the machine is not supported.

## 0.1.0

- First release: list, create, rename, switch, move and remove virtual desktops; list, move and pin windows; `vd doctor`; JSON output for scripts. Windows 11 24H2 only.
