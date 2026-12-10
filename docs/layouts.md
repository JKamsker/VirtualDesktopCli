# Layouts

A layout file says where things belong; `vd` works out the moves. You can preview the changes, apply them in one step, and roll them back if you don't like the result. This page covers the file format, how `vd` turns it into changes, and the `plan`, `apply`, `rollback`, `save`, `history` and `watch` commands. For the basics, see the [README](../README.md). The layout commands need vd 0.2.0 or newer.

The quickest way to get a valid file is to save what you have now and edit it:

```powershell
vd layout save example.vd.yaml
```

## The file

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
      - proc:explorer&title:orion-billing   # Explorer windows whose title contains this
    tabs:
      - match: url:github.com/northwind/orion-billing
        window: own             # these tabs get a browser window of their own
      - domain:claude.ai        # short for { match: domain:claude.ai, window: any }
    launch:                     # start these when they are missing (see "Starting programs" below)
      - run: code
        args: ['C:\src\orion-billing']
        window: proc:code&title:orion-billing
terminal:                       # Windows Terminal tab titles
  - tab: terminal:0x1A2B:1
    title: devtools claude
options:
  others: stay                  # or a desktop name: every window no rule matched goes there
  order: false                  # true: reorder desktops to the order above
```

JSON with the same shape works too (`work.json`). Files can end in `.vd.yaml`, `.yaml` or `.json`. The selectors are the same ones the commands take; see [commands.md](commands.md#selectors).

## Commands

```text
vd layout plan work.vd.yaml              # numbered changes + notes + "Plan id: 3f9a1c07b2"; changes nothing
vd layout apply work.vd.yaml --dry-run   # the same plan, as apply reports it
vd layout apply work.vd.yaml             # shows the plan, then asks "Apply N changes?"
vd layout apply work.vd.yaml --expect 3f9a1c07b2 --yes   # scripts and agents: only the plan that was reviewed
vd layout rollback                       # undo the latest apply (shows the steps, asks; --yes, --dry-run, --force)
vd layout rollback 20261210-101500 --abandon   # give up on the steps that can't be undone; changes nothing
vd layout history                        # past applies: id, time, file, changes, failed, rolled back
vd layout save today.vd.yaml             # the current state as a layout file (--force to overwrite)
vd layout apply work.vd.yaml --no-launch # everything but the programs of 'launch:' entries
vd layout watch work.vd.yaml             # keep placing new windows by the rules, until Ctrl+C
```

A plan looks like this:

```text
Changes (3) for work.vd.yaml (5 already in place)
  1. create desktop 'Orion'
  2. move tabs edge:221,edge:222 (2 tabs, own window) → Orion
  3. move window 0x1A2B3C rider64 'orion-billing – JetBrains Rider' → Orion
Plan id: 3f9a1c07b2
```

### Plan ids and `--expect`

`apply` plans again against the state of that moment, which may differ from the plan you looked at. The plan id (`data.planId` in JSON) fingerprints the change list. With `--expect PLANID`, `apply` refuses (exit 6, nothing changed) when the fresh plan is a different one.

Only one `apply` or `rollback` runs at a time. A second one fails right away (exit 6).

## How a layout is resolved

- Only what a rule matches moves. Everything else stays where it is, unless `options.others` names a desktop. Even then the foreground window (normally the terminal running `vd`) stays, with a note.
- A desktop entry matches a desktop by its real name, case-insensitively. A different case never renames it. An unnamed desktop has no name to match ("Desktop 3" is only its position), so claim it with `from:` (its number, or its id, which survives reordering). Two entries may share a name if each has a `from:`.
- `from:` can't point at a desktop another entry claims or names, and can't rename a desktop to a name an unlisted desktop already has.
- New desktops are created at the end. The listed order is only enforced with `options.order: true`.
- An item matched by rules of two different desktops is an error (exit 2) that names the item and both rules with their lines. Overlapping rules within one desktop are fine.
- Tab rules win over window rules for the tabs they match. A browser window matched by a window rule moves with its other tabs, after the matched ones have left. A window whose every tab is matched by tab rules is placed by those alone.
- Tabs move the way `vd tab move` moves them: into a window of that browser already on the target desktop, as a whole window, or in a new window (see [tabs.md](tabs.md#how-vd-tab-move-moves-tabs)). Tabs are never added to a window that is about to leave the desktop. `window: own` always gives the matched tabs a window of their own; once they have one there, applying again leaves them alone.
- A pattern selector (`domain:`, `url:`, `title:`…) in a layout file always means every match; no `--all` needed.
- Pinned windows are skipped with a note. Tabs of browsers without the extension can't match; the plan says so.
- Terminal tabs are renamed only in windows on the current desktop. The others (also numbered ids like `terminal:0x1A2B:2` of a window elsewhere) become notes. Two `terminal:` entries that name the same tab with different titles are an error.
- A layout never removes a desktop. Use `vd desktop remove` for that.
- Mistakes in the file (unknown keys, wrong types, bad selectors, YAML syntax) are usage errors (exit 2) that give the line. That includes empty selectors like `title:` or `domain:`, which would otherwise match everything.

## Starting programs (`launch:`)

A desktop entry can list programs and pages to start when they are missing. `apply` starts each one, waits for its window or tab, and moves it to the entry's desktop the way any other rule moves things.

```yaml
desktops:
  - name: Orion
    launch:
      - run: code                              # a program: a name on PATH (or in App Paths), a full path,
        args: ['C:\src\orion-billing']         #   or a path relative to the layout file; args are passed one by one
        window: proc:code&title:orion-billing  # how to recognize its window (required)
        timeout: 30                            # seconds to wait for it (default 20, 1 to 300)
      - url: https://example.com/board         # a page: opens in a new window of the default browser
        browser: edge                          # or edge, chrome, firefox, brave, opera, vivaldi
        tab: domain:example.com                # how to recognize its tab (default: its host and path, see below)
```

- **Only what is missing starts.** If a window matches `window:` (or a tab matches `tab:`), nothing is started and the plan says so in a note. That window or tab is still placed on the entry's desktop: the `window:` of a launch entry counts as a window rule of its desktop, the `tab:` as a tab rule.
- **The plan shows the exact command**, with the program's full path and quoted arguments, e.g. `launch "C:\Tools\VS Code\bin\code.cmd" C:\src\orion-billing → Orion (waits up to 30s for 'proc:code&title:orion-billing')`. In JSON it is `data.changes[].command`. A program vd cannot find, or a browser that is not installed, is a note instead of a change.
- **Pages** open in a new window of their browser (`--new-window`), so they appear on the current desktop and move from there. When vd does not know the default browser, Windows opens the URL. If a browser runs without the vd extension, vd cannot see whether the page is open already, so it opens nothing and says to run `vd setup`.
- **How a page is recognized.** Without `tab:`, a page entry matches tabs by host and path, not by the exact URL, because sites redirect: `url: http://example.com/board` becomes `url:example.com/board`, which also matches `https://www.example.com/board/?view=week`. A URL without a path matches the whole site (`url: https://outlook.office.com` becomes `domain:outlook.office.com`). A page that ends up somewhere else entirely, like a sign-in page on another host, is never found by its URL: apply then fails that change after `timeout:` (the page stays open), and the next apply would open it again. Give such an entry a `tab:` that matches what the tab shows once it has loaded, e.g. `tab: domain:example.com` or `tab: title:Board`.
- **Batch files** (`.cmd`, `.bat`, such as VS Code's `code.cmd`) are run by cmd.exe, which reads their arguments a second time as a command line. An argument with `&`, `|`, `<`, `>`, `^`, `%`, `!`, `"` or a line break could therefore run a command of its own, so vd refuses such an entry: plan and apply fail with the line of the entry, and nothing is started. Leave those characters out of `args:`, or point `run:` at the program the script starts (an `.exe`), which gets its arguments exactly as written.
- **Launches come last**, after every other change. A window that does not show up within `timeout:` fails that change (the program keeps running); the rest of the apply is not affected.
- In YAML, write Windows paths in single quotes (`'C:\src\x'`) or double the backslashes (`"C:\\src\\x"`): inside double quotes, `\t` and `\n` are a tab and a new line.
- `run:` entries need a `window:` that names a program, not a moment: `proc:NAME`, `title:TEXT` or `proc:NAME&title:TEXT`. `active`, handles and `pid:` are errors, because vd could never tell whether the program runs already. Mistakes give the line, like every other error in the file.

**A layout file can run programs.** Only apply files you trust, the same way you would treat a script:

- `vd layout plan` and `apply` list every command before anything runs, and `apply` in a terminal asks first (*"Apply 3 changes? 1 of them starts a program."*).
- `apply --yes` (and JSON mode) still prints the commands it starts before it starts them, as a warning on stderr (even with `--quiet`) or in `meta.warnings`.
- `--dry-run` never starts anything. `--no-launch` applies the rest of the layout and lists the programs as notes.
- `layout watch` never starts programs, and `layout save` never writes `launch:` entries (its header points here).
- `rollback` moves a launched window back to where it appeared, but **never closes a program**; its output says so (`leave … running`).

## Apply

`apply` makes the changes in this order:

1. desktops (create, rename, reorder),
2. Terminal titles (before their windows can leave the current desktop),
3. tabs,
4. windows,
5. programs and pages of `launch:` entries.

You stay on the desktop you were looking at. A Terminal tab is renamed only if the tab at its position still has the title the plan saw.

A failing change does not stop the rest. `data.failed` lists it with the reason, and the exit code is non-zero.

In a terminal, `apply` shows the plan and asks. Otherwise it needs `--yes` (see [scripting.md](scripting.md#prompts-and-non-interactive-use)).

## Journal and rollback

Before each change, `apply` records it, together with what it takes to undo it, in `%LOCALAPPDATA%\vd\layouts\journal\<yyyyMMdd-HHmmss>.json`. The newest 20 journals are kept. Even an interrupted or partly failed apply can therefore be rolled back.

`vd layout rollback [ID]` undoes the latest apply that wasn't rolled back yet (or the one you name), newest change first:

- windows go back to their desktop, unless they were closed;
- tabs go back into their browser window, at its end; if that window has closed, they are gathered in a new window on its desktop;
- Terminal titles and desktop names go back, unless you changed them since;
- the desktop order goes back;
- desktops the layout created are removed, but only if they are empty.

Every undo checks the live state first, so rolling back a journal again only undoes what is left of it. In particular:

- **Only what the apply moved, and only where it put it.** A window must still belong to the same process (handles are reused once a window closes). A tab must still show the same page, unless the browser has not restarted since (its tab ids start over). Something you moved on since the apply stays (`data.skipped`); `--force` takes it back anyway.
- **After a restart** of Windows, `rollback` warns that the journal predates it, and only undoes what it can still identify.
- **Not yet is not never.** A step that can't be undone right now is reported as *not yet* (`data.blocked`). Examples: the browser's extension is not connected, a Terminal window is on another desktop, a created desktop still has windows. The journal then counts as partly rolled back (`vd layout history` says so), and a plain `vd layout rollback` keeps picking it, never an older apply, until it is done. Only things that are gone for good count as done.
- **A retry picks up where it stopped.** The journal records each step as soon as it is undone, so running `rollback` again skips those steps, even after an interrupted run.
- **Giving up.** If a blocked step will never work (say, you uninstalled the browser), `vd layout rollback <ID> --abandon` marks the remaining steps as abandoned. That journal then stops being first in line, so a plain `vd layout rollback` moves on to the apply before it. `--abandon` changes nothing on your desktops, previews with `--dry-run`, and can't be combined with `--force`. `vd layout history` then shows the journal as abandoned.

In a terminal, `rollback` lists what it would undo before it asks.

## Save

`vd layout save FILE` writes the current state as a layout file: YAML, or JSON when the name ends in `.json`. It writes one entry per desktop, and only rules that last.

- Desktops are saved by name. Unnamed ones, and ones whose name another desktop shares, are also saved by id (`from: <GUID>`).
- Windows become `proc:NAME` when all of an app's windows share a desktop. Processes that host other apps' windows (`ApplicationFrameHost` for every Store app, `dllhost`, `rundll32`, `java`/`javaw`, `python`/`pythonw`, `node`, `electron`, `mmc`, `conhost`…) never get a bare `proc:` rule, since it would catch whatever they host next. Otherwise, and for those, they become a title rule scoped to the app, like `proc:explorer&title:Cloud`, with spinner glyphs (`✳`, `⠋`…) and app suffixes (` - Visual Studio Code`, ` – File Explorer`) stripped. Because of the `proc:` part, a saved Explorer folder title can't catch a browser or Terminal window whose tab title has the same word.
- Browser tabs become `url=<exact URL>`, or `url:` without the query string when that still matches only that tab. New-tab pages are left out, and their windows get no window rule.
- Handles and tab ids are never written. A window or tab with nothing lasting to go by is left out and listed in the file's header and in a note of the output. `data.unsaved` in the JSON output is how many were left out (a number, not a list). That includes Terminal windows and unconnected browser windows, which are titled after their selected tab.
- Pinned windows and Terminal titles are not saved, and neither are `launch:` entries: a saved file never starts a program. Its header says where to add them.
- `options.order: true` is written only when this Windows can reorder desktops (see [windows-versions.md](windows-versions.md#what-works-where)), so a saved file applies on the machine that saved it.
- Before writing, `save` reads the file back and checks that planning it right away changes nothing. It never writes a file it can't read.
- It refuses to overwrite an existing file unless you pass `--force`.

## History

`vd layout history` lists past applies and watch sessions (marked `(watch)`): id, time, file, number of changes, failed changes, and whether (and how far) each was rolled back or abandoned. Pass an id from this list to `vd layout rollback`.

## Watch

`vd layout watch FILE` keeps a layout's window rules working for windows that open later, until you press Ctrl+C. It is for rules like "the team chat always goes to Comms":

```yaml
# comms.vd.yaml
desktops:
  - name: Comms
    windows:
      - proc:ms-teams
      - proc:olk
  - name: Orion
    windows:
      - proc:code&title:orion-billing
```

```text
> vd layout watch comms.vd.yaml
10:15:00 Watching comms.vd.yaml every 2s for new windows. Ctrl+C stops.
10:21:42 moved 0x2B3C4D ms-teams 'Chat | Microsoft Teams' → Comms (rule 'proc:ms-teams', line 5)
10:40:03 Stopped watching comms.vd.yaml: moved 1 window. Undo with 'vd layout rollback 20261210-101500'.
```

It never fights you:

- **New windows only.** Windows that are open when it starts are left alone; `--existing` places those too, once each.
- **Once per window.** A window is moved the first time it matches a rule, if that happens within a minute of it appearing (titles often change while an app starts) and it is still on the desktop where it appeared. A window you moved yourself, or one vd placed already, is never touched again.
- Pinned windows that a rule matches, windows that match rules of two desktops, and `active` rules are left alone (with a note).
- **Missing desktops** are only noted. `--create-desktops` creates one the first time a window needs it.
- **Only window rules** are watched, including the `window:` of `launch:` entries. Tab rules, Terminal titles, `options.others` and `options.order` are left to `vd layout apply`, and watch never starts programs. Each is listed as a note when the watch starts.
- It looks at the windows every `--interval` seconds (default 2, 0.5 to 60). Between two looks it sleeps; it does not poll in a tight loop. An edited layout file takes effect on the next look; one with a mistake keeps the old rules and says why.
- While a `layout apply` or `rollback` runs, the watch waits for it before it moves anything.
- Only one watch runs per Windows session; a second one fails (exit 6).
- **It survives Explorer restarts.** A look at the windows that fails (Explorer restarted, the shell is busy, the journal could not be written) is reported as a `failed` event, and the watch connects to the shell anew and tries again after 2s, then 4s, 8s, 16s and every 30s. Once a look works again it says so and goes back to `--interval`. After 10 failed looks in a row (about three minutes) it stops with an error (exit 1) that says why.

Every move is journaled, like an apply. `vd layout history` marks the session with `(watch)`, and `vd layout rollback <ID>` undoes it (if the session is still running, its next move starts a new journal). `--dry-run` watches and logs `would move …` lines without moving or journaling anything.

Output: one line per event (`moved`, `created desktop`, notes and failures on stderr). With `--json`, every event is one JSON object per line (JSON Lines), for example `{"event":"window.move","time":"…","text":"…","window":"0x2B3C4D","process":"ms-teams","desktop":"Comms","rule":"proc:ms-teams","line":5,"journal":"20261210-101500",…}`; the last line is the `stopped` event with `moved` and `failed`. Errors before the watch starts (a broken file, a second watch), and the error of a watch that gave up, are the usual JSON envelope.

Every watch (except `--dry-run`) also writes its events to a log, `%LOCALAPPDATA%\vd\logs\watch-<yyyyMMdd>.log`, one file per day. The newest 7 files are kept, and a file that grows past 1 MB is moved aside to `watch-<yyyyMMdd>.1.log`. `vd layout watch --status` shows the newest one.

### Start it at sign-in

```text
vd layout watch comms.vd.yaml --install      # add the autostart (keeps --interval, --existing, --create-desktops)
vd layout watch --status                     # installed? what does it run? is a watch running now? where is its log?
vd layout watch --uninstall                  # remove it
```

`--install` checks the file, then writes `vd-layout-watch.cmd` to your Startup folder (`shell:startup`, `%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup`). It is a plain text file: Task Manager lists it under Startup apps, and deleting it is all `--uninstall` does. At sign-in it runs `vd layout watch <full path of the file> --background`, which starts the watch as a hidden process (no window; a console may flash for a moment) and exits. There is one autostart per user; installing again replaces it. Nothing starts right away: run `vd layout watch FILE` to start watching now. `--uninstall` does not stop a watch that is running; sign out or end `vd.exe` in Task Manager.

`--background` waits up to 5 seconds for the hidden watch to start (to hold the one-watch lock) and only then says it is watching; a watch still starting after that is reported with a warning. If another watch runs already, it starts nothing and says so (exit 6), and if the new watch ends at once it fails (exit 6) with the path of its log. It does not go with `--dry-run` (exit 2). The hidden watch has no console, so its log (see above) is the place to look for what it moved and why it failed. To see what it would do, run the same file in a terminal with `--dry-run`.
