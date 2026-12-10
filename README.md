# vd: virtual desktops from the command line

`vd` manages Windows 11 virtual desktops. It can list, create, name, switch, reorder and remove desktops, and move or pin windows across them. It is built on .NET 10 and Spectre.Console.Cli. The COM interop is ported from [MScholtes/VirtualDesktop](https://github.com/MScholtes/VirtualDesktop).

```text
vd desktop list                          # table of desktops, current marked with *
vd window move active 2 --follow         # send this window to desktop 2 and go there
vd desktop create --name Work --switch
vd desktop rename current Mail
vd window list proc:code --json          # machine-readable
```

**Requires Windows 11 24H2 (build 26100) or newer.** The shell API is undocumented, and its vtable layout changes between releases. Run `vd doctor` to check your machine.

## Install

```powershell
dotnet tool install -g VirtualDesktopCli     # puts `vd` on PATH
```

## Build from source

```powershell
dotnet build
dotnet test
dotnet pack src/Vd.Cli -o artifacts
dotnet tool install -g VirtualDesktopCli --add-source artifacts
```

## Releasing

`.github/workflows/build.yml` builds, tests and packs every push and pull request. To publish, push a version tag:

```powershell
git tag v0.2.0
git push origin v0.2.0
```

The same workflow then packs with the tag's version, pushes to nuget.org via [Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing) (no stored API key), and creates a GitHub release with the `.nupkg` attached. This relies on a nuget.org Trusted Publishing policy for this repo, workflow `build.yml` and environment `production`, plus a `NUGET_USER` secret holding the nuget.org username. Renaming the workflow file or the environment breaks publishing.

## Command tree

Commands are grouped by the thing you act on. The verbs at the leaves repeat across groups.

```text
vd
├── desktop (d)              List, create, name, switch, reorder and remove virtual desktops
│   ├── list (ls)            default for `vd desktop`
│   ├── switch (go) <DESKTOP>        [--no-animation]
│   ├── create (new)                 [--name N] [--switch]
│   ├── rename (name) <DESKTOP> [NAME] [--clear]
│   ├── show <DESKTOP>               desktop details + its windows
│   ├── move <DESKTOP> <POSITION>    reorder (1-based, or first|last)
│   ├── wallpaper <DESKTOP> <IMAGE>
│   └── remove (rm) <DESKTOP>        DESTRUCTIVE  [--fallback D] [--yes]
├── window (w)               List windows and move or pin them across desktops
│   ├── list (ls) [WINDOW]           default for `vd window`  [--desktop D] [--pinned]
│   ├── move (mv) <WINDOW> <DESKTOP> [--all] [--follow]
│   ├── show <WINDOW>
│   ├── pin <WINDOW>                 [--app] [--all]
│   └── unpin <WINDOW>               [--app] [--all]
└── doctor                   Check whether vd works with this Windows build
```

### Selectors

| Argument | Accepted forms (first match wins) |
|---|---|
| `DESKTOP` | 1-based number · GUID · `current` `next` `prev` `first` `last` · exact name · unique part of a name |
| `WINDOW` | `active` (foreground window) · handle `0x1A2B` or decimal · `pid:1234` · `proc:chrome` · `title:Inbox` · any other text = title contains |

If a name or part of a name matches more than one desktop, you get a usage error (exit 2), not a guess. If a `WINDOW` selector matches several windows, `move`, `pin` and `unpin` refuse unless you pass `--all`.

The keywords win over names. A desktop literally named `next` has to be addressed by its number.

`window list` shows only the windows that Alt+Tab shows. Browser-tab proxy entries (`Windows.Internal.Shell.TabProxyWindow`) are left out, because they can't be moved on their own.

## Flags, environment and precedence

All flags come **after** the command (`vd desktop list --json`, not `vd --json desktop list`). This is a Spectre.Console.Cli constraint.

| Flag | Where | Meaning |
|---|---|---|
| `--json` | all | JSON envelope on stdout. Same as `--output json` |
| `--output human\|json` | all | Explicit output mode |
| `-q`, `--quiet` | all | No status chatter, no prompts. Mutations succeed silently |
| `--verbose` | all | Diagnostic detail on stderr |
| `--no-color` | all | Plain output. `NO_COLOR` is honored too |
| `--dry-run` | mutating | Print the plan and exit. Changes nothing, never prompts |
| `-y`, `--yes` | `desktop remove` | Confirm without prompting |
| `-h`, `--help` / `-v`, `--version` | all / root | Print to stdout, exit 0 |

**Output-mode precedence:** `--json` / `--output` → `VD_OUTPUT` env var (`human`/`json`) → `human`.
`--json` combined with `--output human` is a usage error, and so is an invalid `VD_OUTPUT` (exit 2).

There is no config file: everything `vd` needs is read live from the shell.

## Output contract

- **Human mode (default):** lists are tables, single objects are key/value grids, and mutations print a one-line summary. Warnings, hints and errors go to **stderr**.
- **JSON mode** uses one envelope for every command, schema v1, always on **stdout**:

```json
{
  "ok": true,
  "data": { "...": "command-specific" },
  "error": null,
  "meta": { "schemaVersion": 1, "command": "desktop list", "warnings": [], "diagnosticLog": null }
}
```

On failure, `ok` is `false`, `data` is `null`, and `error` is `{ "kind", "message", "hint", "exitCode" }`. In JSON mode, warnings go to `meta.warnings` instead of stderr. Within v1, fields are only ever added.

Mutating commands return `data.action` (for example `desktop.remove`) and `data.dryRun`, plus details specific to the action.

## Prompts and non-interactive use

- `vd` never reads stdin.
- Only `desktop remove` asks for confirmation, and only when all of these hold: human mode, no `--quiet`, and stdin and stderr are both terminals. The prompt goes to stderr.
- Otherwise it refuses with exit 2 and the hint *"Re-run with --dry-run to preview, or --yes to confirm."*
- Answering *no* is an explicit cancellation (exit 10).
- `--dry-run` wins over `--yes`.

## Exit codes

| Code | Meaning | `error.kind` |
|---|---|---|
| 0 | Success | |
| 1 | Shell call failed or unexpected error (a diagnostic log is written) | `shell_error`, `internal` |
| 2 | Usage error, ambiguous selector, or confirmation required but not possible | `usage`, `interaction_required` |
| 5 | Desktop, window or file not found | `not_found` |
| 6 | Precondition failed: only one desktop left, window refuses to move, Windows build unsupported | `conflict`, `unsupported` |
| 10 | Cancelled (declined the prompt, Ctrl+C) | `cancelled` |

## Errors and diagnostics

Every error says what failed and gives a `hint:` with the next step. Shell or unexpected failures also write `%LOCALAPPDATA%\vd\logs\vd-error-<timestamp>.log`, which contains the command line, the resolved output mode, the Windows build, the COM apartment and the full exception. Human mode prints that path to stderr; JSON mode puts it in `meta.diagnosticLog`. `--verbose` adds resolved settings and the exception detail on stderr. `--quiet` suppresses both.

## Layout

```text
src/Vd.Cli/
  Program.cs            command tree (the whole product surface in one place)
  Common/               global flags, output runtime + JSON envelope, confirmation, errors, DI bridge
  Desktops/             one file per desktop command + selector + formatting
  Windows/              one file per window command + selector + formatting
  Doctor/
  Shell/                IVirtualDesktopShell abstraction + COM implementation
    Interop/            ported COM interfaces, HSTRING marshalling, P/Invoke
tests/Vd.Cli.Tests/     runs the real command tree against an in-memory FakeShell
```

## Porting notes (vs. MScholtes/VirtualDesktop)

- On .NET 5+, `UnmanagedType.HString` and `InterfaceIsIInspectable` are not supported. HSTRINGs are therefore marshalled through `combase.dll`, and `IApplicationView` declares the three IInspectable slots by hand.
- App-id parameters are declared `LPWStr`, matching the native `PCWSTR`. The original passed BSTRs, which happens to work.
- `vd` enumerates windows through the shell's application-view collection, which is what Alt+Tab uses, instead of `EnumDesktopWindows` plus title heuristics.
- Only Windows 11 24H2+ is supported. Older builds have the same interface GUID with a different vtable, so `vd` refuses to run on them instead of calling the wrong slots.
