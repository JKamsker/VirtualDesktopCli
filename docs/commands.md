# Commands

This page lists every `vd` command and flag, and explains how to point a command at the right desktop, window or tab. If you are new to `vd`, start with the walkthrough in the [README](../README.md). Each command also prints its own help with `--help`, for example `vd tab move --help`.

## Command tree

Commands are grouped by the thing you act on. The verbs at the leaves repeat across groups. Short aliases are in parentheses: `vd d ls` is the same as `vd desktop list`.

```text
vd
├── desktop (d)              List, create, name, switch, reorder and remove virtual desktops
│   ├── list (ls)            default for `vd desktop`
│   ├── switch (go) <DESKTOP>        [--no-animation]
│   ├── create (new)                 [-n|--name N] [-s|--switch]
│   ├── rename (name) <DESKTOP> [NAME] [--clear]
│   ├── show <DESKTOP>               desktop details + its windows
│   ├── move <DESKTOP> <POSITION>    reorder (1-based, or first|last)
│   ├── wallpaper <DESKTOP> <IMAGE>
│   └── remove (rm) <DESKTOP>        DESTRUCTIVE  [--fallback D] [-y|--yes]
├── window (w)               List windows and move or pin them across desktops
│   ├── list (ls) [WINDOW]           default for `vd window`  [-d|--desktop D] [--pinned]
│   ├── move (mv) <WINDOW> <DESKTOP> [-a|--all] [-f|--follow]
│   ├── show <WINDOW>
│   ├── pin <WINDOW>                 [--app] [-a|--all]
│   └── unpin <WINDOW>               [--app] [-a|--all]
├── tab (t)                  List browser and Windows Terminal tabs, and move them across desktops
│   ├── list (ls) [TAB]              default for `vd tab`  [--app A] [-d|--desktop D] [-g|--group-by KEY]
│   ├── move (mv) <TAB> <DESKTOP>    [-a|--all] [--new-window] [-f|--follow]
│   ├── show <TAB>                   [--content [--lines N]]   (what a Terminal tab is doing)
│   ├── rename (name) <TAB> [TITLE]  [--clear]   (Windows Terminal tabs)
│   ├── focus (go) <TAB>             switch to its desktop and bring it up
│   └── close <TAB>                  DESTRUCTIVE  [-a|--all] [-y|--yes]   (browser tabs only)
├── layout (l)               Arrange desktops, windows and tabs from a layout file, and roll it back
│   ├── plan <FILE>                  numbered changes; changes nothing  [--no-launch]
│   ├── apply <FILE>                 journaled, asks first  [--dry-run] [-y|--yes] [--expect PLANID] [--no-launch]
│   ├── rollback [ID]                undo the latest (or given) apply  [--dry-run] [-y|--yes] [--force] [--abandon]
│   ├── save <FILE>                  current state as a layout file  [--force]
│   ├── history                      past applies and watch sessions
│   └── watch [FILE]                 keep placing new windows until Ctrl+C  [--interval S] [--existing] [--create-desktops] [--dry-run]
│                                    [--install | --uninstall | --status]
├── setup [BROWSER...]       Connect browsers for `vd tab`  [--remove] [--no-open] [--no-wait]
├── doctor                   Check whether vd works with this Windows build (and which browsers are connected)
└── completion <SHELL>       Print the tab-completion script (powershell)
```

A few details the tree leaves out:

- `desktop create` adds the desktop at the end of the list.
- `desktop rename --clear` removes the name, so Windows shows "Desktop N" again.
- `desktop remove` moves the desktop's windows to `--fallback`. By default that is the desktop to the left (or to the right, for desktop 1).
- `window pin --app` pins every window of the window's app, now and in the future. `unpin --app` undoes that. A window whose app is pinned only lets go through `unpin --app`.
- `tab list --app` takes `edge`, `chrome`, `firefox`, `brave`, `opera`, `vivaldi` or `terminal`. `--group-by` takes `domain`, `desktop`, `window`, `app` or `group` and prints one summary row per value.
- `tab show --content` prints the last lines of a Windows Terminal tab. `--lines` sets how many (default 15).
- `tab rename --clear` gives a Terminal tab's title back to the shell.
- `setup` takes `edge`, `chrome`, `brave` or `firefox`; with none it connects every installed browser. See [tabs.md](tabs.md#setup).
- The layout commands need vd 0.2.0 or newer. See [layouts.md](layouts.md).
- `layout rollback --abandon` gives up on the steps of a journal that can't be undone. See [layouts.md](layouts.md#journal-and-rollback).
- `layout apply --no-launch` applies a layout without starting the programs of its `launch:` entries. See [layouts.md](layouts.md#starting-programs-launch).
- `layout watch` runs until Ctrl+C and moves each new window that matches a rule once. `--install` starts it at every sign-in. See [layouts.md](layouts.md#watch).

## Shell completion

`vd` completes commands, aliases, flags and many values in PowerShell (Windows PowerShell 5.1 and PowerShell 7) when you press Tab. To turn it on for every session, add this line to your profile (`notepad $PROFILE`):

```powershell
vd completion powershell | Out-String | Invoke-Expression
```

Try it in the current session by running the same line. Then, for example:

```text
vd d<Tab>                        → desktop
vd desktop sw<Tab> M<Tab>        → vd desktop switch Mail
vd layout apply wo<Tab>          → vd layout apply work.vd.yaml
vd tab list --app <Tab>          → edge, chrome, firefox, brave, opera, vivaldi, terminal
```

What completes:

- commands and their aliases (`vd d ls` works the same as `vd desktop list`), and each command's flags;
- desktops (names, numbers and `current`, `next`, …) wherever a command takes a `DESKTOP`;
- layout files (`*.vd.yaml`, `*.yaml`, `*.json`) and folders for `FILE`, and journal ids for `layout rollback`;
- `--app`, `--output`, `--group-by`, the browsers of `vd setup`, and selector prefixes for `WINDOW` (`proc:` also completes the running process names) and `TAB`.

The script calls `vd __complete` on every Tab; it reads vd's own command tree, so it never goes out of date. Only desktop names and process names ask Windows; everything else answers without touching the shell. `vd completion powershell` only prints the script; it changes nothing on your machine.

## Selectors

Most commands take a `DESKTOP`, `WINDOW` or `TAB` argument. These are the forms each one accepts. The first form that matches wins.

### DESKTOP

- a 1-based number: `2`
- a GUID: the full id from `vd desktop list --json`
- a keyword: `current`, `next`, `prev`, `first`, `last`
- an exact name: `Mail`
- a unique part of a name: `Ma` (if no other desktop name contains it)

Keywords win over names. A desktop literally named `next` has to be addressed by its number.

### WINDOW

- `active`: the foreground window
- a handle: `0x1A2B` or its decimal form
- `pid:1234`: windows of that process
- `proc:chrome`: windows of that process name
- `title:Inbox`: title contains "Inbox"
- `proc:explorer&title:Cloud`: both at once, here Explorer windows whose title contains "Cloud". A title rule saved by `vd layout save` looks like this, so it can't catch a browser or Terminal window whose tab title has the same word.
- any other text: title contains that text

`window list` shows only the windows that Alt+Tab shows. Browser-tab proxy entries (`Windows.Internal.Shell.TabProxyWindow`) are left out, because they can't be moved on their own.

### TAB

- `active`: the active tab of the foreground window
- an id from `vd tab list`: `edge:123`, `terminal:0x1A2B:2`
- `terminal:0x1A2B:active`: whichever tab is selected in that Terminal window (see [tabs.md](tabs.md#windows-terminal))
- several ids separated by commas: `edge:1,edge:2`
- `domain:github.com`: that domain, including subdomains
- `url:TEXT`: the URL contains TEXT
- `url=https://…`: exactly this URL
- `title:TEXT`: the title contains TEXT
- `group:NAME`: a browser tab group
- `window:0x1A2B`: every tab of that window
- any other text: the title or URL contains that text

`APP:REST` counts as a tab id only when REST is a number (`edge:123`) or the Terminal form (`terminal:0x1A2B:2`, `terminal:0x1A2B:active`). Anything else, like `edge://settings`, is text.

### Empty selectors

A prefix with nothing after it (`title:`, `proc:`, `url:`, `url=`, `domain:`, `group:`) is a usage error (exit 2), not "match everything". In a layout file the error gives the line.

### When a selector matches more than one thing

- If a name or part of a name matches more than one desktop, you get a usage error (exit 2), not a guess.
- The same goes for a tab id that two instances of one browser share. Edge and Edge Beta, or two user-data folders, number their tabs independently. Select such a tab by `title:` or `url:` instead.
- If a `WINDOW` or `TAB` selector matches several items, commands that change something refuse unless you pass `--all`. A comma-separated id list counts as naming each tab on purpose.

## Global flags

All flags come **after** the command: `vd desktop list --json`, not `vd --json desktop list`. This is a Spectre.Console.Cli constraint. An unknown flag is a usage error (exit 2), so a typo like `--dryrun` never runs the command for real. So is anything after `--`, which no command takes.

| Flag | Where | Meaning |
|---|---|---|
| `--json` | all | JSON envelope on stdout. Same as `--output json` |
| `--output human\|json` | all | Explicit output mode. Overrides `VD_OUTPUT` |
| `-q`, `--quiet` | all | No status chatter, no prompts. Mutations succeed silently |
| `--verbose` | all | Diagnostic detail on stderr |
| `--no-color` | all | Plain output. `NO_COLOR` is honored too |
| `--dry-run` | every command that changes desktops, windows or tabs, and `setup` (also `tab focus`) | Print the plan and exit. Changes nothing, never prompts, never starts a program. `layout watch --dry-run` keeps watching and only logs what it would move |
| `-y`, `--yes` | `desktop remove`, `tab close`, `layout apply`, `layout rollback` | Confirm without prompting |
| `-h`, `--help` / `-v`, `--version` | all / root | Print to stdout, exit 0 |

How these combine, what JSON looks like and which exit codes to expect: [scripting.md](scripting.md).
