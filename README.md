# vd: virtual desktops from the command line

`vd` manages Windows 11 virtual desktops. It can list, create, name, switch, reorder and remove desktops, and move or pin windows across them. It is built on .NET 10 and Spectre.Console.Cli. The COM interop is ported from [MScholtes/VirtualDesktop](https://github.com/MScholtes/VirtualDesktop).

```text
vd desktop list                          # table of desktops, current marked with *
vd window move active 2 --follow         # send this window to desktop 2 and go there
vd desktop create --name Work --switch
vd desktop rename current Mail
vd window list proc:code --json          # machine-readable
vd tab list --group-by domain            # what are all those tabs?
vd tab move domain:atlassian.net Orion --all   # Jira tabs → the "Orion" desktop
vd layout apply work.vd.yaml                 # arrange everything from a file; undo with: vd layout rollback
```

**Requires Windows 11 24H2 (build 26100) or newer.** The shell API is undocumented, and its vtable layout changes between releases. Run `vd doctor` to check your machine.

## Install

```powershell
dotnet tool install -g VirtualDesktopCli     # puts `vd` on PATH
vd setup                                     # optional: connect browsers for the tab commands
```

Already installed? `dotnet tool update -g VirtualDesktopCli` brings it up to date (the `vd layout` commands need 0.2.0 or newer), then run `vd setup` again so browsers use the new version too.

No .NET? Every [release](https://github.com/JKamsker/VirtualDesktopCli/releases/latest) also has a standalone `vd-<version>-win-x64.zip` (and `win-arm64`). Unzip it anywhere and run `vd.exe`.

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

The same workflow then:
1. Stamps the version into the extension manifests. Browsers only take dotted numbers, and addons.mozilla.org signs each version once, so a prerelease tag gets a unique number just below its release: `v1.2.3-beta.1` stamps `1.2.2.<run number>` (`v1.2.0-…` stamps `1.1.65535.<run>`).
2. Builds and tests, then signs the Firefox add-on for stable tags, if `AMO_JWT_ISSUER` / `AMO_JWT_SECRET` secrets exist (only after the tests pass, since each version can be signed once). These are free API keys from addons.mozilla.org; the add-on is signed as unlisted, with no public listing. Prereleases are not signed.
3. Packs, and pushes to nuget.org via [Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing), so no API key is stored.
4. Creates a GitHub release with:
   - the `.nupkg`
   - standalone `win-x64` and `win-arm64` zips
   - `vd-tabs-chromium.zip` and `vd-tabs-firefox.zip`
   - the signed `vd-tabs-firefox.xpi`

The signed `.xpi` is also bundled inside the tool, so `vd setup` can hand it straight to Firefox. This relies on a nuget.org Trusted Publishing policy for this repo, workflow `build.yml` and environment `production`, plus a `NUGET_USER` secret holding the nuget.org username. Renaming the workflow file or the environment breaks publishing.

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
├── tab (t)                  List browser and Windows Terminal tabs, and move them across desktops
│   ├── list (ls) [TAB]              default for `vd tab`  [--app A] [--desktop D] [--group-by KEY]
│   ├── move (mv) <TAB> <DESKTOP>    [--all] [--new-window] [--follow]
│   ├── show <TAB>                   [--content [--lines N]]   (what a Terminal tab is doing)
│   ├── rename (name) <TAB> [TITLE]  [--clear]   (Windows Terminal tabs)
│   ├── focus (go) <TAB>             switch to its desktop and bring it up
│   └── close <TAB>                  DESTRUCTIVE  [--all] [--yes]   (browser tabs only)
├── layout (l)               Arrange desktops, windows and tabs from a layout file, and roll it back
│   ├── plan <FILE>                  numbered changes; changes nothing
│   ├── apply <FILE>                 journaled, asks first  [--dry-run] [--yes] [--expect PLANID]
│   ├── rollback [ID]                undo the latest (or given) apply  [--dry-run] [--yes] [--force]
│   ├── save <FILE>                  current state as a layout file  [--force]
│   └── history                      past applies
├── setup [BROWSER...]       Connect browsers for `vd tab`  [--remove] [--no-open] [--no-wait]
└── doctor                   Check whether vd works with this Windows build (and which browsers are connected)
```

### Selectors

| Argument | Accepted forms (first match wins) |
|---|---|
| `DESKTOP` | 1-based number · GUID · `current` `next` `prev` `first` `last` · exact name · unique part of a name |
| `WINDOW` | `active` (foreground window) · handle `0x1A2B` or decimal · `pid:1234` · `proc:chrome` · `title:Inbox` · any other text = title contains |
| `TAB` | `active` (active tab of the foreground window) · id from `vd tab list` (`edge:123`, `terminal:0x1A2B:2`, `terminal:0x1A2B:active` = that window's selected tab), or several ids separated by commas (`edge:1,edge:2`) · `domain:github.com` (includes subdomains) · `url:TEXT` (URL contains) · `url=https://…` (exactly this URL) · `title:TEXT` · `group:NAME` (browser tab group) · `window:0x1A2B` (every tab of that window) · any other text = title or URL contains |

If a name or part of a name matches more than one desktop, you get a usage error (exit 2), not a guess. The same goes for a tab id that two instances of one browser share (Edge and Edge Beta, or two user-data folders, number their tabs independently): select such a tab by `title:` or `url:`. If a `WINDOW` or `TAB` selector matches several items, the commands that change something refuse unless you pass `--all`.

The keywords win over names. A desktop literally named `next` has to be addressed by its number.

`window list` shows only the windows that Alt+Tab shows. Browser-tab proxy entries (`Windows.Internal.Shell.TabProxyWindow`) are left out, because they can't be moved on their own.

## Tabs

Windows can only move whole windows between desktops. To move a tab, `vd` asks the browser to put it in a window first, then moves that window.

| App | How vd sees tabs | list | move | focus | close | rename |
|---|---|---|---|---|---|---|
| Edge, Chrome, Brave | the *vd tabs bridge* extension | ✓ | ✓ | ✓ | ✓ | – |
| Firefox | the same extension, signed for Firefox | ✓ | ✓ | ✓ | ✓ | – |
| Windows Terminal | UI Automation (no setup) | ✓ | whole window only | ✓ | – | ✓ |

**Windows Terminal specifics:**
- **Tabs on other desktops:** Terminal only shows its tabs to other programs while the window is on the current desktop. For Terminal windows elsewhere, `vd tab list` shows the active tab, marked `(+hidden?)` (`"partial": true` in JSON). Its position is unknown, so its id is `terminal:0x1A2B:active`, meaning "whichever tab is selected": `vd tab focus` on it switches to the desktop and brings the window up without changing the selection, and afterwards the same id resolves to that selected tab (for example in `vd tab rename`).
- **Renaming** goes through the tab's own *Rename tab* menu: `vd tab rename terminal:0x1A2B:2 "sandbox dev server"`. `--clear` gives the title back to the shell.
- **Reading:** `vd tab show <tab> --content` shows the tab's last lines, i.e. its folder and recent commands. To read a background tab, `vd` selects it for a moment and then restores the previous selection.
- **Off-desktop windows:** renaming or reading a tab in a window on another desktop (by `:active` or by number, like `terminal:0x1A2B:2`) asks you to switch to that desktop first. `vd tab focus terminal:0x1A2B:2` does that for you: it switches there, then selects tab 2.

`vd tab move` picks the least disruptive way:
1. If the target desktop already has a window of that browser, the tabs are added to it. `--new-window` turns this off.
2. If you selected every tab of a window, the window itself moves.
3. Otherwise the tabs go into a new window, which `vd` moves to the target desktop.

Tab groups are recreated in the target window. Private and normal tabs never share a window. Windows Terminal has no way to detach a single tab from outside, so `vd` tells you to drag the tab out instead of guessing.

**Setup** (once per browser):

```powershell
vd setup                # every installed browser; or: vd setup edge firefox
```

`vd setup` copies the extension to `%LOCALAPPDATA%\vd\extension` and registers `vd` as its native-messaging host under `HKCU`. The browser runs a copy of `vd` from `%LOCALAPPDATA%\vd\host\<version>` rather than the installed tool, so `dotnet tool update` is never blocked by a running browser. After an update, `vd` warns that the browser's helper is outdated, and `vd setup` restarts it. The extension reconnects within a minute. Browsers never let a program install an extension silently, so `vd setup` asks each browser in the friendliest way it allows, then waits until the extension connects:

| Browser | What `vd setup` does | What you do |
|---|---|---|
| Edge, Chrome (store listing) | Registers the store extension, so the browser offers it, and opens the store page | Click *Get* / accept |
| Edge, Chrome, Brave (no listing yet) | Copies the extension folder path to the clipboard. Browsers refuse to open `edge://extensions` for other programs | Open `edge://extensions`, turn on *Developer mode*, click *Load unpacked*, paste |
| Firefox (signed release) | Opens the bundled `vd-tabs-firefox.xpi` in Firefox | Click *Add* |
| Firefox (unsigned dev build) | Opens `about:debugging` with the manifest path in the clipboard | *Load Temporary Add-on*, paste. Lasts until Firefox restarts |

`--no-open` only prints the steps. `--no-wait` doesn't wait. In scripts (`--json`, `--quiet`, or no terminal) `vd setup` never opens anything. Run it again after moving or reinstalling `vd`. `vd setup --remove` undoes it, and `vd doctor` shows which browsers are connected.

The store route turns on once the extension is listed: set `BrowserSetup.EdgeStoreId` / `ChromeStoreId` to the store-assigned ids. The native host then accepts those ids alongside the unpacked one.

**Privacy:** the extension can read every tab's title and URL. It talks only to the `vd.exe` the browser starts on this machine. That process talks only to `vd` commands run by the same Windows user, over a named pipe restricted to that user. Nothing is sent anywhere else.

## Layout files

A layout file says where things belong; `vd` works out the moves. Apply it, and if you don't like the result, roll it back.

```yaml
# work.vd.yaml
version: 1
desktops:                       # listed order = target order (only enforced with options.order: true)
  - name: Main                  # matched by its real name, case-insensitively; created if missing
    windows:                    # WINDOW selectors, as in `vd window list`
      - proc:spotify
      - proc:1password
    tabs:                       # TAB selectors, as in `vd tab list`
      - domain:bing.com
  - name: Orion
    from: 4                     # claim existing desktop 4 (number, name or id) and rename it
    windows:
      - proc:rider64
      - title:orion-billing
    tabs:
      - match: url:github.com/northwind/orion-billing
        window: own             # these tabs get a browser window of their own
      - domain:claude.ai        # short for { match: domain:claude.ai, window: any }
terminal:                       # Windows Terminal tab titles
  - tab: terminal:0x40E0E:1
    title: devtools claude
options:
  others: stay                  # or a desktop name: every window no rule matched goes there
  order: false                  # true: reorder desktops to the order above
```

JSON with the same shape works too (`work.json`).

```text
vd layout plan work.vd.yaml              # numbered changes + notes + "Plan id: 3f9a1c07b2"; changes nothing
vd layout apply work.vd.yaml --dry-run   # the same plan, as apply reports it
vd layout apply work.vd.yaml             # shows the plan, then asks "Apply N changes?"
vd layout apply work.vd.yaml --expect 3f9a1c07b2 --yes   # scripts and agents: only the plan that was reviewed
vd layout rollback                       # undo the latest apply (shows the steps, asks; --yes, --dry-run, --force)
vd layout history                        # past applies: id, time, file, changes, failed, rolled back
vd layout save today.vd.yaml             # the current state as a layout file (--force to overwrite)
```

`apply` plans again against the state of that moment, which may differ from the plan you looked at. The plan id (`data.planId` in JSON) fingerprints the change list; with `--expect PLANID`, `apply` refuses (exit 6, nothing changed) when the fresh plan is a different one. Only one `apply` or `rollback` runs at a time; a second one fails right away (exit 6).

**How a layout is resolved:**
- Only what a rule matches moves. Everything else stays where it is, unless `options.others` names a desktop. Even then the foreground window (normally the terminal running `vd`) stays, with a note.
- A desktop entry matches a desktop by its real name, case-insensitively; a different case never renames it. An unnamed desktop has no name to match ("Desktop 3" is only its position), so claim it with `from:` (its number, or its id, which survives reordering). Two entries may share a name if each has a `from:`.
- An item matched by rules of two different desktops is an error (exit 2) that names the item and both rules with their lines. Overlapping rules within one desktop are fine.
- Tab rules win over window rules for the tabs they match. A browser window matched by a window rule moves with its other tabs, after the matched ones have left. A window whose every tab is matched by tab rules is placed by those alone.
- Tabs move the way `vd tab move` moves them: into a window of that browser already on the target desktop, as a whole window, or in a new window. Tabs are never added to a window that is about to leave the desktop. `window: own` always gives the matched tabs a window of their own; once they have one there, applying again leaves them alone.
- `from:` can't point at a desktop another entry claims or names, and can't rename a desktop to a name an unlisted desktop already has.
- Pinned windows are skipped with a note. Tabs of browsers without the extension can't match; the plan says so.
- Terminal tabs are renamed only in windows on the current desktop; the others (also numbered ids like `terminal:0x1A2B:2` of a window elsewhere) become notes. Two `terminal:` entries that name the same tab with different titles are an error.
- Mistakes in the file (unknown keys, wrong types, bad selectors, YAML syntax) are usage errors (exit 2) that give the line.

**Apply** makes the changes in this order: desktops (create, rename, reorder), Terminal titles (before their windows can leave the current desktop), tabs, windows. You stay on the desktop you were looking at. A Terminal tab is renamed only if the tab at its position still has the title the plan saw. A failing change does not stop the rest: `data.failed` lists it with the reason, and the exit code is non-zero. In a terminal, `apply` shows the plan and asks; otherwise it needs `--yes` (see [Prompts](#prompts-and-non-interactive-use)).

**Journal and rollback.** Before each change, `apply` records it, together with what it takes to undo it, in `%LOCALAPPDATA%\vd\layouts\journal\<yyyyMMdd-HHmmss>.json` (the newest 20 are kept). Even an interrupted or partly failed apply can therefore be rolled back. `vd layout rollback [ID]` undoes the latest apply that wasn't rolled back yet (or the one you name), newest change first:
- windows go back to their desktop, unless they were closed;
- tabs go back into their browser window, at its end; if that window has closed, they are gathered in a new window on its desktop;
- Terminal titles and desktop names go back, unless you changed them since;
- the desktop order goes back;
- desktops the layout created are removed, but only if they are empty.

Every undo checks the live state first, so rolling back a journal again only undoes what is left of it. In particular:
- **Only what the apply moved, and only where it put it.** A window must still belong to the same process (handles are reused once a window closes); a tab must still show the same page, unless the browser has not restarted since (its tab ids start over). Something you moved on since the apply stays; `--force` takes it back anyway.
- **After a restart** of Windows, `rollback` warns that the journal predates it, and only undoes what it can still identify.
- **Not yet is not never.** A step that can't be undone right now (the browser's extension is not connected, a Terminal window is on another desktop, a created desktop still has windows) is reported as *not yet* (`data.blocked`). The journal then counts as partly rolled back (`vd layout history` says so), and a plain `vd layout rollback` keeps picking it, never an older apply, until it is done. Only things that are gone for good count as done.

In a terminal, `rollback` lists what it would undo before it asks.

**Save** writes one entry per desktop, and only rules that last. Desktops are saved by name; unnamed ones, and ones whose name another desktop shares, also by id (`from: <GUID>`). Windows become `proc:NAME` when all of an app's windows share a desktop, otherwise `title:` with spinner glyphs (`✳`, `⠋`…) and app suffixes (` - Visual Studio Code`, ` – File Explorer`) stripped. Browser tabs become `url=<exact URL>`, or `url:` without the query string when that still matches only that tab; new-tab pages are left out, and their windows get no window rule. Handles and tab ids are never written: a window or tab with nothing lasting to go by (also Terminal and unconnected browser windows, which are titled after their selected tab) is left out, listed in the file's header and in the output (`data.unsaved`). Pinned windows and Terminal titles are not saved. Before writing, `save` reads the file back and checks that planning it right away changes nothing; it never writes a file it can't read.

## Agent skill: organize-desktops

[`skills/organize-desktops`](skills/organize-desktops/SKILL.md) is a Claude skill built on `vd`. It works like this:
1. It takes a snapshot of all desktops, windows and tabs.
2. It proposes named desktops per project or topic, as an ASCII map plus a layout file, and shows the numbered change list `vd layout plan` makes of it. You can say how many desktops you want, and whether existing ones may be renamed or repurposed.
3. After you accept or adjust the plan, it applies the layout file (creating desktops, moving windows and tabs, naming generic Terminal tabs after what they do) and offers `vd layout rollback` if you don't like the result.

To use it, copy the folder to `~/.claude/skills/`, then ask Claude to "sort my desktops".

## Flags, environment and precedence

All flags come **after** the command (`vd desktop list --json`, not `vd --json desktop list`). This is a Spectre.Console.Cli constraint. An unknown flag is a usage error (exit 2), so a typo like `--dryrun` never runs the command for real; so is anything after `--`, which no command takes.

| Flag | Where | Meaning |
|---|---|---|
| `--json` | all | JSON envelope on stdout. Same as `--output json` |
| `--output human\|json` | all | Explicit output mode |
| `-q`, `--quiet` | all | No status chatter, no prompts. Mutations succeed silently |
| `--verbose` | all | Diagnostic detail on stderr |
| `--no-color` | all | Plain output. `NO_COLOR` is honored too |
| `--dry-run` | mutating (and `tab focus`) | Print the plan and exit. Changes nothing, never prompts |
| `-y`, `--yes` | `desktop remove`, `tab close`, `layout apply`, `layout rollback` | Confirm without prompting |
| `-h`, `--help` / `-v`, `--version` | all / root | Print to stdout, exit 0 |

**Output-mode precedence:** `--json` / `--output` → `VD_OUTPUT` env var (`human`/`json`) → `human`.
`--json` combined with `--output human` is a usage error, and so is an invalid `VD_OUTPUT` (exit 2).

There is no config file: everything `vd` needs is read live from the shell. The only state `vd` keeps is the layout journal (see [Layout files](#layout-files)) and a cache of browser window handles, both under `%LOCALAPPDATA%\vd`.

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

On failure, `ok` is `false`, `data` is `null`, and `error` is `{ "kind", "message", "hint", "exitCode" }`. Two failures still carry `data`: a command that changes several things and got only part of the way (`data` lists what changed, `data.failed` what did not and why), and `vd doctor` reporting an unhealthy machine (`data` is the full report). In JSON mode, warnings go to `meta.warnings` instead of stderr. Within v1, fields are only ever added.

Mutating commands return `data.action` (for example `desktop.remove`) and `data.dryRun`, plus details specific to the action.

## Prompts and non-interactive use

- `vd` never reads stdin.
- Only `desktop remove`, `tab close`, `layout apply` and `layout rollback` ask for confirmation, and only when all of these hold: human mode, no `--quiet`, and stdin and stderr are both terminals. The prompt goes to stderr.
- Otherwise it refuses with exit 2 and the hint *"Re-run with --dry-run to preview, or --yes to confirm."*
- Answering *no* is an explicit cancellation (exit 10).
- `--dry-run` wins over `--yes`.

## Exit codes

| Code | Meaning | `error.kind` |
|---|---|---|
| 0 | Success | |
| 1 | Shell call failed or unexpected error (a diagnostic log is written), the browser extension failed or did not answer, or the layout journal could not be written | `shell_error`, `internal`, `browser_error`, `journal_error` |
| 2 | Usage error, ambiguous selector, or confirmation required but not possible | `usage`, `interaction_required` |
| 5 | Desktop, window or file not found | `not_found` |
| 6 | Precondition failed: only one desktop left, window refuses to move, Windows build unsupported, `vd doctor` found vd cannot work here, a layout plan differs from `--expect`, another `layout apply`/`rollback` is running | `conflict`, `unsupported` |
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
  Tabs/                 one file per tab command + selector, catalog, move planner + mover, window matcher
    Bridge/             native-messaging host (vd.exe started by the browser) and named-pipe client
    Terminal/           Windows Terminal tabs via UI Automation
    Setup/              extension install + native-host registration
  Layouts/              one file per layout command + parser, planner, executor, undo, journal, exporter
  Doctor/
  Shell/                IVirtualDesktopShell abstraction + COM implementation
    Interop/            ported COM interfaces, HSTRING marshalling, P/Invoke, UI Automation
extension/              the browser extension (one background.js, a manifest per browser family)
  test/                 node --test against a fake tabs API
tests/Vd.Cli.Tests/     runs the real command tree against in-memory fakes (shell, browsers, Terminal)
```

## Porting notes (vs. MScholtes/VirtualDesktop)

- On .NET 5+, `UnmanagedType.HString` and `InterfaceIsIInspectable` are not supported. HSTRINGs are therefore marshalled through `combase.dll`, and `IApplicationView` declares the three IInspectable slots by hand.
- App-id parameters are declared `LPWStr`, matching the native `PCWSTR`. The original passed BSTRs, which happens to work.
- `vd` enumerates windows through the shell's application-view collection, which is what Alt+Tab uses, instead of `EnumDesktopWindows` plus title heuristics.
- Only Windows 11 24H2+ is supported. Older builds have the same interface GUID with a different vtable, so `vd` refuses to run on them instead of calling the wrong slots.
