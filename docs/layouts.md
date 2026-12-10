# Layouts

A layout file says where things belong; `vd` works out the moves. You can preview the changes, apply them in one step, and roll them back if you don't like the result. This page covers the file format, how `vd` turns it into changes, and the `plan`, `apply`, `rollback`, `save` and `history` commands. For the basics, see the [README](../README.md). The layout commands need vd 0.2.0 or newer.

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

## Apply

`apply` makes the changes in this order:

1. desktops (create, rename, reorder),
2. Terminal titles (before their windows can leave the current desktop),
3. tabs,
4. windows.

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
- Pinned windows and Terminal titles are not saved.
- `options.order: true` is written only when this Windows can reorder desktops (see [windows-versions.md](windows-versions.md#what-works-where)), so a saved file applies on the machine that saved it.
- Before writing, `save` reads the file back and checks that planning it right away changes nothing. It never writes a file it can't read.
- It refuses to overwrite an existing file unless you pass `--force`.

## History

`vd layout history` lists past applies: id, time, file, number of changes, failed changes, and whether (and how far) each was rolled back or abandoned. Pass an id from this list to `vd layout rollback`.
