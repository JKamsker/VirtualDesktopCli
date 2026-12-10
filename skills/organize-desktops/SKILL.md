---
name: organize-desktops
description: Tidy up Windows 10/11 virtual desktops with the `vd` CLI. Takes a snapshot of every desktop, window, browser tab and Windows Terminal tab, proposes a grouping into named virtual desktops as an ASCII map plus a `vd` layout file whose numbered change list comes from `vd layout plan`, lets the user adjust it, then applies it in one journaled step (creates and names desktops, moves windows, splits browser tabs into per-group windows, names generic Terminal tabs), verifies the result and offers a one-command rollback. Use this whenever the user wants to organize, sort, group, declutter or clean up their desktops, windows or tabs, says they have too many tabs or windows open, wants one desktop per project or topic, asks where things should go, or wants Terminal tabs named after what they do, even if they never say "vd" or "virtual desktop".
---

# Organize desktops

Turn a messy set of virtual desktops into a few named ones, each holding one project or topic, in three steps: **look**, **propose**, **apply**. Nothing changes on the machine until the user accepts the proposal.

The `vd` CLI does all the work; the commands you need are under **Command reference** at the end. Flags always go after the command (`vd tab list --json`).

## 0. Preconditions

1. `vd layout --help` must succeed: this skill needs the layout commands, which `vd` has from 0.2.0 on. If `vd` is missing, install it with `dotnet tool install -g VirtualDesktopCli` (needs .NET 10). If `vd` runs but `vd layout --help` fails, it is too old: run `dotnet tool update -g VirtualDesktopCli`. Without .NET, use the standalone zip from https://github.com/JKamsker/VirtualDesktopCli/releases/latest. Check `vd layout --help` again afterwards, and don't go on until it works.
2. Read `data.capabilities` from `vd doctor --json`. It says what this Windows can do, and the plan must stay inside it:
   - `desktopNames: false` (Windows 10 before 2004): desktops can't be created with a name or renamed. Plan only placements onto existing desktops, each claimed with `from: N` and named `Desktop N` (e.g. `- name: Desktop 3` + `from: 3`). Don't create desktops (suggest the user adds more first if needed), and never write `order: true`.
   - `reorderDesktops: false` (Windows 10, Server 2016 to 2022): never write `options: { order: true }`.
   Say in the proposal what this Windows can't do.
3. `vd doctor` shows which browsers are connected (`Tabs: Edge ok`). A running browser that isn't connected can still be organized, but only as whole windows; its tabs can't be split. Mention `vd setup` once (it walks the user through adding the browser extension) and carry on. Don't block on it.

## 1. Understand what the user wants

Read the preferences from the request. Ask only about what actually blocks you; otherwise go with the defaults and **state them in the proposal**, where the user can correct them.

| Preference | Default |
|---|---|
| Number of desktops | As many as there are real groups, usually 3–7. A specific number from the user is a hard limit. |
| Rename or repurpose existing desktops | Allowed. "No repurposing" means every existing desktop keeps both its name and its topic: you may add things that fit its topic or tidy within it, but not turn Main into "Main + Comms". |
| Name generic Terminal tabs (`PowerShell`, `cmd`, `Ubuntu`…) | Yes, after what they do. |
| Things to leave alone | Pinned windows, plus anything the user names. |

When preferences contradict each other, for example "at most 4 desktops, don't rename or repurpose" with 6 named desktops already there, no plan satisfies all of them. Say so first, in one or two sentences, and offer the two or three ways out ("remove Comms and Tickets after moving their windows", "allow 6", "allow merging Comms into Main"). Draft the full map for the option you'd recommend, and mark any desktop removal as needing an explicit yes.

## 2. Look

Run the bundled snapshot script, which prints one outline of desktops, windows and tabs:

```powershell
pwsh -NoProfile -ExecutionPolicy Bypass -File <skill-dir>/scripts/snapshot.ps1 -Content
```

Without PowerShell 7 (`pwsh` not found), use the Windows PowerShell 5.1 that every Windows has:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File <skill-dir>/scripts/snapshot.ps1 -Content
```

- `-Content` reads what generic Terminal tabs are doing: the working folder (`cwd=`) and the last command (`last=`). To read a background tab, `vd` selects it for a moment and then selects the previous tab again, so the user may see their Terminal tabs flicker. Terminal only lets other programs see tabs of windows **on the current desktop**. Entries elsewhere are marked `partial (other tabs hidden)`: you only know their active tab, and its id is `terminal:0x…:active` ("whichever tab is selected"), not a tab number.
- **Privacy of `-Content`:** it reads the last lines of each generic Terminal tab, and the folder and last command it finds end up in this conversation. Those can hold things the user never meant to share: a token or password typed on a command line, a customer name in a path, output that happened to be on screen. Say so in one sentence when you use it. If the user seems privacy-sensitive, or asked you not to read their terminals, ask first, or run the script without `-Content` and name those tabs from their titles and folders only. The same goes for `vd tab show ID --content`.
- `UNKNOWN DESKTOP` lists windows `vd` could not place on a desktop. Leave them out of the plan, or move them by handle if the user wants.
- `<- this session` marks the foreground window when it is a window that can host you: a terminal (Windows Terminal, a console…) or an agent app or editor (the Claude desktop app, Codex, Cursor, VS Code, Windsurf, ChatGPT…). That is normally the window hosting you. Moving it takes the conversation out of the user's sight, so keep it where it is unless the user agrees. If nothing is marked (another app was in front), or the marked window plainly isn't yours, ignore the mark: leave every window that looks like an agent session where it is (Claude Code titles start with ✳ ◐ ◑; agent apps like Claude, Codex or Cursor), and say which one you assumed is yours.
- You don't need to keep a "before" snapshot for undo: `vd layout apply` journals every change, and `vd layout rollback` reverses it.

## 3. Find the groups

Think like the user would: *which of these do I use together?* Useful signals, roughly by strength:

1. **Same project or repository:** GitHub `org/repo` in tab URLs, Explorer folder names, VS Code titles (`file - <workspace> - Visual Studio Code`), Rider solution names, Terminal working folders.
2. **Same ticket or topic:** ticket keys (`ABC-123`) in Jira tabs, editor files and PR titles; matching words across titles.
3. **Communication and admin:** mail, chat, calendar, notifications, time tracking, meeting windows.
4. **Base tools:** password manager, music, settings, calculator, Docker, general searches and empty new tabs. They go on the first desktop ("Main") rather than getting a desktop of their own.

Rules of thumb, and why they matter:
- **Prefer existing desktops whose content already fits a group** (rename them if allowed). Every move is something the user has to relearn.
- **A group needs substance.** Two related items or one clearly separate project. Single stragglers go to Main; a desktop with one tab is clutter.
- **Respect the desktop limit** by merging the smallest or most related groups, not by dropping items.
- **Split a browser window only when it mixes groups.** Moving whole windows is cheaper and keeps the user's arrangement.
- **Never close anything.** Point out duplicates (the same URL twice) and let the user decide.
- **Name desktops in 1–2 words** the user would use: the project ("Orion", "Helpdesk"), the topic ("Tickets", "Comms"). Desktop names must be unique, because the plan refers to desktops by name.
- **Name a Terminal tab after its job:** the repo or folder plus what's running there ("webshop dev server", "orion tests", "devtools"). Tabs that only show a prompt get the folder name. If two idle tabs in one folder have nothing to tell them apart, name only one and say so; "devtools 2" tells the user nothing.

## 4. Propose

Write the proposal **as a layout file** and let `vd` turn it into the change list. That gives exact numbering, conflict checks and notes, and the same file is what gets applied.

**a. Write the layout file** in a scratch folder (your scratchpad, or `$env:TEMP\organize-desktops\`), never in the user's project. Name the desktops; under each, list what goes there. Use the exact handles and tab ids from the snapshot: the file is applied minutes later, so precision beats durable patterns.

```yaml
# proposal.vd.yaml
version: 1
desktops:
  - name: Main                      # existing desktop, matched by name: kept
    tabs:
      - edge:201             # joins the Edge window already on Main
  - name: Orion
    from: 4                         # existing desktop 4, renamed "Orion" (only if renaming is allowed)
    windows:
      - 0x1A2B3C
  - name: Tickets                   # not there yet: created
    windows:
      - 0x2B3C4D
    tabs:
      - edge:211,edge:212,edge:213,edge:214
  - name: Reviews
    tabs:
      - match: edge:221,edge:222
        window: own                 # a window of their own, even where Edge already has one
terminal:
  - tab: terminal:0x3C4D5E:1
    title: webshop
```

- Only what a rule names moves; everything else stays. Leave out anything that stays where it is, and never list the window hosting you. Leave `options.others` at its default (`stay`) unless the user asks to sweep leftovers somewhere; if you do use `others`, list the window hosting you under the desktop it is on now, so it cannot be swept away (`vd` also leaves the foreground window alone, with a note).
- A comma-separated id list is one rule. `vd` moves tabs the gentlest way: it joins a browser window already on that desktop, moves a whole window when all of its tabs are listed, or opens a new window. `window: own` keeps tabs in a window of their own, e.g. separating "Reviews" from leftovers on Main.
- Existing desktops: list them by their real name (case doesn't matter). An unnamed desktop shown as "Desktop 4" has no name: claim it with `from: 4` plus a `name:`, which renames it. New desktops are created at the end; add `options: { order: true }` only if the user asked for an order and `reorderDesktops` is true.
- Terminal titles go under `terminal:`. Only write `terminal:` ids (there or as tab rules) for tabs on the **current** desktop; elsewhere Terminal hides its tabs, so `vd` can only note them. They become follow-ups (step 6). Titles are set before any window moves, so a Terminal window that moves away still gets its name.
- A layout never removes a desktop. If the plan needs one gone, that is a separate `vd desktop remove`, only with the user's explicit yes, after the apply.

**b. Run `vd layout plan <file> --json`.** It only reads. `data.changes` are the numbered changes in the order they will be applied, `data.notes` the notes (rules that match nothing, pinned windows, Terminal tabs on other desktops, browsers without the extension), and `data.planId` a fingerprint of exactly this change list: keep it for step 5. If it reports an error (an item matched by rules of two desktops, an unknown key, a bad selector), the message names the line: fix the file and plan again.

**c. Show** the target layout as an ASCII map, one block per desktop, then the change list exactly as `vd layout plan` prints it (run it once without `--json` for the text), then your assumptions and the plan's notes. Use plain box-drawing characters and no emoji, so columns stay aligned in any terminal. For the file above:

```
┌─ 1  Main ──────────────────────────────────── keep
│  windows   Claude, 1Password ×2, Docker, Spotify, Settings
│  tabs      Edge: 2 searches, new tab, + Release notes
│  terminal  PowerShell (C:\src\webshop)  →  "webshop"
└
┌─ 4  Orion ───────────────────────────── renamed from Desktop 4
│  windows   VS Code orion-billing
└
┌─ 5  Tickets ───────────────────────────────── NEW
│  windows   VS Code issue-42-export-button
│  tabs      Edge (new window): PROJ-101, PROJ-102, PROJ board, PROJ-103
└
┌─ 6  Reviews ───────────────────────────────── NEW
│  tabs      Edge (own window): webshop PR #12, orion PR #89
└

Changes (9) for proposal.vd.yaml                  (from 'vd layout plan')
  1. create desktop 'Tickets'
  2. create desktop 'Reviews'
  3. rename desktop 4 'Desktop 4' → 'Orion'
  4. rename tab terminal:0x3C4D5E:1 'PowerShell' → 'webshop'
  5. move tabs edge:201 (1 tab) into Edge window 0x4D5E6F → Main
  6. move tabs edge:211,edge:212,edge:213,edge:214 (4 tabs, new window) → Tickets
  7. move tabs edge:221,edge:222 (2 tabs, own window) → Reviews
  8. move window 0x1A2B3C Code 'orion-billing - Visual Studio Code' → Orion
  9. move window 0x2B3C4D Code 'issue-42-export-button - …' → Tickets
Plan id: 3f9a1c07b2

Assumptions: up to 7 desktops; existing desktops may be renamed; the window hosting this session stays on Main.
Duplicates (not touched): Notifications ×2, Timesheet ×2.
Layout file: C:\Users\me\AppData\Local\Temp\organize-desktops\proposal.vd.yaml
```

End with a short question that invites changes. For example: *"Apply this? Or adjust: 'merge Tickets into Main', 'only 4 desktops', 'keep the reviews on Main', 'call it Bugs'."* Then **stop and wait.** The user owns their desktops, and a wrong move scatters their work.

When the user adjusts, edit the layout file, run `vd layout plan` again, and show the map again (the changed blocks are enough if it's long) with the new change list. Repeat until they accept.

## 5. Apply

Once the user accepts, apply exactly the plan they saw, in one step:

```
vd layout apply <file> --expect <planId> --yes --json
```

`--yes` is needed because you are not at an interactive terminal; the user's acceptance is the confirmation. `vd` plans again against the current state; `--expect` makes it refuse (exit 6, `error.kind` `conflict`, nothing changed) if that plan is no longer the one with this id, e.g. because a window closed or the user moved something meanwhile. Then run `vd layout plan` again, show the user the new change list, and ask again. Otherwise `vd` makes the changes in the plan's order (desktops, Terminal titles, tabs, windows). Before each change it writes a journal entry, so everything it did can be undone. It keeps the user on the desktop they're looking at.

Read `ok` and `data` instead of parsing text. `data.journal` is the id of this run. If some changes fail, `ok` is `false`, but the others were still made: `data.changes` has each one's `status` (`done` or `failed`), and `data.failed` lists the failures with reasons. Report them; don't retry blindly.

Unless asked, never run `vd desktop remove`, `vd tab close` or anything else that deletes. Never add `--follow` or switch desktops on your own.

## 6. Verify and report

Run the snapshot again and show the final map. If anything is not where the plan said, say what and why:
- a change that failed (from `data.failed`),
- a tab in an unidentified window,
- a partial Terminal window that moved with tabs you couldn't see,
- a browser without the extension.

Finish with what's left for the user: Terminal tabs to rename after visiting their desktop (`vd tab focus <id>` takes them there; then `vd tab rename`), duplicates, and `vd setup` for unconnected browsers.

Always offer the undo: *"Not what you wanted? I can roll all of it back with `vd layout rollback`."* If the user says yes, preview with `vd layout rollback --dry-run --json`, then run `vd layout rollback --yes --json`. It undoes the latest apply, newest change first: windows and tabs go back, names and titles go back, and desktops the layout created are removed if they are empty. Things the user moved again since the apply stay put (`data.skipped` says so; `--force` overrides, only with the user's yes). Steps that can't be undone *yet* are in `data.blocked`, with the reason: a browser not connected, a Terminal window on another desktop, a created desktop that still has windows. Tell the user what to do; the journal then stays first in line, so `vd layout rollback <journal> --yes --json` later finishes it (steps already undone are skipped). If a blocked step can never work, `vd layout rollback <journal> --abandon --json` gives it up, only with the user's yes; it changes nothing on the desktops. `vd layout history` lists past applies.

## Command reference

Everything the skill needs, so there's no need to check `--help`. DESKTOP is a number, a name, a unique part of a name, or `current` / `next` / `prev` / `first` / `last`.

| Purpose | Command |
|---|---|
| Layouts | `vd layout plan FILE [--json]` (read-only; `data.planId`) · `vd layout apply FILE --expect PLANID --yes --json` · `vd layout rollback [ID] --yes --json [--force]` · `vd layout history` · `vd layout save FILE` (current state as a layout file) |
| Layout rules | windows: `0x…` handle, `proc:NAME`, `title:TEXT`, `proc:NAME&title:TEXT` (both) · tabs: ids (`edge:1,edge:2`), `domain:`, `url:TEXT`, `url=EXACT-URL`, `title:`, `group:`, `window:0x…`, or `{ match: …, window: own }` · `from: N` (number, name or id) claims and renames an existing desktop |
| Desktops | `vd desktop list` · `create --name N` · `rename DESKTOP NAME` · `move DESKTOP POSITION` |
| Windows | `vd window list [--desktop D]` · `show HANDLE` · `move HANDLE DESKTOP` |
| Tabs | `vd tab list [SELECTOR] [--app edge\|firefox\|terminal] [--desktop D] [--group-by domain\|desktop\|window\|app\|group]` |
| Tab moves | `vd tab move ID[,ID…] DESKTOP [--new-window]` · pattern selectors (`domain:`, `url:`, `title:`, `group:`, `window:0x…`) need `--all` |
| Terminal tabs | `vd tab show ID --content [--lines N]` · `vd tab rename ID "TITLE"` · `--clear` restores the shell's title |
| Safety | every changing command takes `--dry-run`; all take `--json` |

## Gotchas

| Symptom | Cause and what to do |
|---|---|
| Tab shows desktop `?` | Two browser windows have identically titled active tabs, so `vd` won't guess. Address the tabs by id; give them `window: own` if needed. |
| `partial (other tabs hidden)` | Terminal window on another desktop, listed as `terminal:0x…:active`. Moving that tab moves the whole window, hidden tabs included. Say so in the proposal. |
| `'edge:5' names 2 tabs` | Two instances of one browser (Edge and Edge Beta, or two user-data folders) share tab ids. Select those tabs by `title:` or `url:` instead. |
| A single Terminal tab can't move | Terminal can't detach a tab from outside. Only whole windows move. Suggest the user drag the tab out first. |
| `vd tab move … ` says "matches N tabs" | A pattern selector like `domain:github.com` matched several. Use an id list, or add `--all` on purpose. In a layout file a pattern always means every match. |
| `vd layout plan` says "matched by rules of two desktops" | Two desktops' rules both match the item named in the error (with both lines). Make one rule more specific (an id or handle), then plan again. |
| A plan note says a rule "matches no window/tab" | The item closed or changed since the snapshot. Take a fresh snapshot if several do. |
| `layout apply --expect` fails with exit 6 | The state changed since the plan, so the plan did too. Plan again, show the new list, ask again. |
| Browser tabs missing entirely | That browser has no extension connected. Move its windows whole; mention `vd setup`. |
| Pinned window | Shown on all desktops. `vd` skips it. Leave it. |
