# Scripting

`vd` is meant to be scripted as well as typed. Every command can print JSON, nothing ever waits for input it can't get, and exit codes tell you what went wrong. This page covers output modes, the JSON envelope, prompts, exit codes and diagnostics. For the basics, see the [README](../README.md). The flags themselves are listed in [commands.md](commands.md#global-flags).

```powershell
$desktops = (vd desktop list --json | ConvertFrom-Json).data
$desktops | Where-Object isCurrent | Select-Object number, name
```

## Flags, environment and precedence

All flags come **after** the command (`vd desktop list --json`). An unknown flag is a usage error (exit 2), so a typo never runs the command for real.

**Output mode** is decided in this order:

1. `--json` or `--output human|json`
2. the `VD_OUTPUT` environment variable (`human` or `json`)
3. `human`

`--json` combined with `--output human` is a usage error, and so is an invalid `VD_OUTPUT` (exit 2). `NO_COLOR` turns off colors, like `--no-color`.

`VD_ALLOW_UNKNOWN_BUILD=1` lets commands that change desktops or move windows (including `tab move`, `tab focus` and `layout apply`/`rollback`) run on a Windows build newer than the newest one `vd` was checked against. Without it they refuse with `unsupported` (exit 6); read-only commands work either way. See [windows-versions.md](windows-versions.md#supported-versions).

**There is no config file.** Everything `vd` needs is read live from the shell. What `vd` keeps lives under `%LOCALAPPDATA%\vd`:

- `layouts\journal\`: the layout journal (see [layouts.md](layouts.md#journal-and-rollback)),
- `window-hints.json`: a cache of browser window handles,
- `logs\`: diagnostic logs (see below),
- `extension\` and `host\`: written by `vd setup` (see [tabs.md](tabs.md#what-vd-setup-changes-on-your-machine)).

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

- On failure, `ok` is `false`, `data` is `null`, and `error` is `{ "kind", "message", "hint", "exitCode" }`.
- Two failures still carry `data`:
  - a command that changes several things and got only part of the way: `data` lists what changed, and `data.failed` what did not and why;
  - `vd doctor` reporting an unhealthy machine: `data` is the full report.
- In JSON mode, warnings go to `meta.warnings` instead of stderr.
- Mutating commands return `data.action` (for example `desktop.remove`) and `data.dryRun`, plus details specific to the action.
- Within v1, fields are only ever added.
- Two commands print something else on stdout: `vd layout watch --json` streams one JSON object per event (JSON Lines, see [layouts.md](layouts.md#watch)), and `vd completion powershell` prints the script itself (with `--json`, the script is `data.script`).

## Prompts and non-interactive use

- `vd` never reads stdin.
- Only `desktop remove`, `tab close`, `layout apply` and `layout rollback` ask for confirmation. They ask only when all of these hold: human mode, no `--quiet`, and stdin and stderr are both terminals. The prompt goes to stderr.
- Otherwise they refuse with exit 2 and the hint *"Re-run with --dry-run to preview, or --yes to confirm."* Pass `--yes` to confirm up front.
- Answering *no* is an explicit cancellation (exit 10).
- `--dry-run` wins over `--yes`. It prints the plan, changes nothing and never prompts.
- `--quiet` drops status chatter and prompts. Successful changes print nothing.
- `vd setup` never opens a browser or the clipboard in scripts (`--json`, `--quiet`, or no terminal).

For layouts, the safe pattern for scripts and agents is: run `vd layout plan FILE --json`, review `data.changes`, then `vd layout apply FILE --expect <data.planId> --yes --json`. See [layouts.md](layouts.md#plan-ids-and---expect).

## Exit codes

| Code | Meaning | `error.kind` |
|---|---|---|
| 0 | Success | |
| 1 | Shell call failed or unexpected error (a diagnostic log is written), the browser extension failed or did not answer, or the layout journal could not be written | `shell_error`, `internal`, `browser_error`, `journal_error` |
| 2 | Usage error (including an empty selector like `title:`), ambiguous selector, or confirmation required but not possible | `usage`, `interaction_required` |
| 5 | Desktop, window or file not found | `not_found` |
| 6 | Precondition failed: only one desktop left, window refuses to move, Windows build unsupported (or newer than `vd` knows, for changing commands), `vd doctor` found vd cannot work here, a layout plan differs from `--expect`, another `layout apply`/`rollback` is running | `conflict`, `unsupported` |
| 10 | Cancelled (declined the prompt, Ctrl+C) | `cancelled` |

## Errors and diagnostics

Every error says what failed and gives a `hint:` with the next step.

Shell or unexpected failures also write `%LOCALAPPDATA%\vd\logs\vd-error-<timestamp>.log`. It contains the command line, the resolved output mode, the Windows build, the COM apartment and the full exception. Human mode prints that path to stderr; JSON mode puts it in `meta.diagnosticLog`.

`--verbose` adds resolved settings and the exception detail on stderr. `--quiet` suppresses both.

The browser helper logs its own failures to `%LOCALAPPDATA%\vd\logs\native-host.log`. See [tabs.md](tabs.md#troubleshooting) for tab problems.
