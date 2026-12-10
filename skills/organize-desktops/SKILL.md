---
name: organize-desktops
description: Tidy up Windows 11 virtual desktops with the `vd` CLI. Takes a snapshot of every desktop, window, browser tab and Windows Terminal tab, proposes a grouping into named virtual desktops as an ASCII map plus a `vd` layout file whose numbered change list comes from `vd layout plan`, lets the user adjust it, then applies it in one journaled step (creates and names desktops, moves windows, splits browser tabs into per-group windows, names generic Terminal tabs), verifies the result and offers a one-command rollback. Use this whenever the user wants to organize, sort, group, declutter or clean up their desktops, windows or tabs, says they have too many tabs or windows open, wants one desktop per project or topic, asks where things should go, or wants Terminal tabs named after what they do, even if they never say "vd" or "virtual desktop".
---

# Organize desktops

Turn a messy set of virtual desktops into a few named ones, each holding one project or topic, in three steps: **look**, **propose**, **apply**. Nothing changes on the machine until the user accepts the proposal.

The `vd` CLI does all the work; the commands you need are under **Command reference** at the end. Flags always go after the command (`vd tab list --json`).

## 0. Preconditions

1. `vd --version` must work. If it doesn't: `dotnet tool install -g VirtualDesktopCli` (needs .NET 10), or the standalone zip from https://github.com/JKamsker/VirtualDesktopCli/releases.
2. `vd doctor` shows which browsers are connected (`Tabs: Edge ok`). A running browser that isn't connected can still be organized, but only as whole windows; its tabs can't be split. Mention `vd setup` once (it walks the user through adding the browser extension) and carry on. Don't block on it.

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
pwsh -NoProfile -File <skill-dir>/scripts/snapshot.ps1 -Content
```

Without PowerShell 7 (`pwsh` not found), use the Windows PowerShell 5.1 that every Windows has:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File <skill-dir>/scripts/snapshot.ps1 -Content
```

- `-Content` reads what generic Terminal tabs are doing: the working folder (`cwd=`) and the last command (`last=`). Terminal only lets other programs see tabs of windows **on the current desktop**. Entries elsewhere are marked `partial (other tabs hidden)`: you only know their active tab, and its id is `terminal:0x…:active` ("whichever tab is selected"), not a tab number.
- `UNKNOWN DESKTOP` lists windows `vd` could not place on a desktop. Leave them out of the plan, or move them by handle if the user wants.
- `<- this session` marks the foreground window, normally the terminal running you. Moving it takes the conversation out of the user's sight, so keep it where it is unless the user agrees. If nothing is marked (another window was in front), leave every terminal that looks like an agent session (Claude Code titles start with ✳ ◐ ◑) where it is, and say which one you assumed is yours.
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
- **Name a Terminal tab after its job:** the repo or folder plus what's running there ("sandbox dev server", "orion tests", "devtools"). Tabs that only show a prompt get the folder name. If two idle tabs in one folder have nothing to tell them apart, name only one and say so; "devtools 2" tells the user nothing.

## 4. Propose

Write the proposal **as a layout file** and let `vd` turn it into the change list. That gives exact numbering, conflict checks and notes, and the same file is what gets applied.

**a. Write the layout file** in a scratch folder (your scratchpad, or `$env:TEMP\organize-desktops\`), never in the user's project. Name the desktops; under each, list what goes there. Use the exact handles and tab ids from the snapshot: the file is applied minutes later, so precision beats durable patterns.

```yaml
# proposal.vd.yaml
version: 1
desktops:
  - name: Main                      # existing desktop, matched by name: kept
    tabs:
      - edge:1128593905             # joins the Edge window already on Main
  - name: Orion
    from: 4                         # existing desktop 4, renamed "Orion" (only if renaming is allowed)
    windows:
      - 0x5D0A12
  - name: Tickets                   # not there yet: created
    windows:
      - 0x109D8
    tabs:
      - edge:1128593928,edge:1128593931,edge:1128593940,edge:1128593944
  - name: Reviews
    tabs:
      - match: edge:1128594065,edge:1128594106
        window: own                 # a window of their own, even where Edge already has one
terminal:
  - tab: terminal:0x82020E:1
    title: sandbox
```

- Only what a rule names moves; everything else stays. Leave out anything that stays where it is, and never list this session's terminal. Leave `options.others` at its default (`stay`) unless the user asks to sweep leftovers somewhere.
- A comma-separated id list is one rule. `vd` moves tabs the gentlest way: it joins a browser window already on that desktop, moves a whole window when all of its tabs are listed, or opens a new window. `window: own` keeps tabs in a window of their own, e.g. separating "Reviews" from leftovers on Main.
- Existing desktops: list them by their current name. Renaming one is `from: <number>` plus the new `name:`. New desktops are created at the end; add `options: { order: true }` only if the user asked for an order.
- Terminal titles go under `terminal:`. They can only be set in windows on the current desktop; `vd` turns the others into notes, which become follow-ups (step 6). Titles are set before any window moves, so a Terminal window that moves away still gets its name.
- A layout never removes a desktop. If the plan needs one gone, that is a separate `vd desktop remove`, only with the user's explicit yes, after the apply.

**b. Run `vd layout plan <file>`.** It only reads. It prints the numbered changes in the order they will be applied, plus notes: rules that match nothing, pinned windows, Terminal tabs on other desktops, browsers without the extension. Add `--json` to read it as data. If it reports an error (an item matched by rules of two desktops, an unknown key, a bad selector), the message names the line: fix the file and plan again.

**c. Show** the target layout as an ASCII map, one block per desktop, then the change list exactly as `vd layout plan` printed it, then your assumptions and the plan's notes. Use plain box-drawing characters and no emoji, so columns stay aligned in any terminal. Example:

```
┌─ 1  Main ──────────────────────────────────── keep
│  windows   Claude, 1Password ×2, Docker, Spotify, Settings, GitCraft
│  tabs      Edge: 2 searches, new tab
│  terminal  PowerShell (E:\Git\sandbox)  →  "sandbox"
└
┌─ 2  Atlas Builder ───────────────────────────── keep
│  windows   VS Code sandbox, Explorer sandbox, Atlas Version Selector
│  tabs      Edge: sandbox PR #276
└
┌─ 5  Tickets ───────────────────────────────── NEW
│  windows   VS Code issue-4711-receipt-total
│  tabs      Edge (new window): PROJ-603, BILL list, OPS-65, Business Cases
└

Changes (6) for proposal.vd.yaml                  (from 'vd layout plan')
  1. create desktop 'Tickets'
  2. rename desktop 4 'Desktop 4' → 'Orion'
  3. rename tab terminal:0x82020E:1 'PowerShell' → 'sandbox'
  4. move tabs edge:1128593928,edge:1128593931,… (+2) (4 tabs, new window) → Tickets
  5. move window 0x109D8 Code 'issue-4711-receipt-total - …' → Tickets
  6. move window 0x20688 ms-teams 'Teams' → Comms

Assumptions: up to 7 desktops; existing desktops may be renamed; this terminal stays on "vd".
Duplicates (not touched): Notifications ×2, Timesheet ×2.
Layout file: C:\Users\me\AppData\Local\Temp\organize-desktops\proposal.vd.yaml
```

End with a short question that invites changes. For example: *"Apply this? Or adjust: 'merge Tickets into Main', 'only 4 desktops', 'leave Teams where it is', 'call it Bugs'."* Then **stop and wait.** The user owns their desktops, and a wrong move scatters their work.

When the user adjusts, edit the layout file, run `vd layout plan` again, and show the map again (the changed blocks are enough if it's long) with the new change list. Repeat until they accept.

## 5. Apply

Once the user accepts, apply the file in one step:

```
vd layout apply <file> --yes --json
```

`--yes` is needed because you are not at an interactive terminal; the user's acceptance is the confirmation. `vd` plans again against the current state, then makes the changes in the plan's order (desktops, Terminal titles, tabs, windows). Before each change it writes a journal entry, so everything it did can be undone. It keeps the user on the desktop they're looking at.

Read `ok` and `data` instead of parsing text. `data.journal` is the id of this run. If some changes fail, `ok` is `false`, but the others were still made: `data.changes` has each one's `status` (`done` or `failed`), and `data.failed` lists the failures with reasons. Report them; don't retry blindly. If something changed since the plan (a window closed, a tab moved), the new plan reflects it, and `data.notes` says what no longer matched.

Unless asked, never run `vd desktop remove`, `vd tab close` or anything else that deletes. Never add `--follow` or switch desktops on your own.

## 6. Verify and report

Run the snapshot again and show the final map. If anything is not where the plan said, say what and why:
- a change that failed (from `data.failed`),
- a tab in an unidentified window,
- a partial Terminal window that moved with tabs you couldn't see,
- a browser without the extension.

Finish with what's left for the user: Terminal tabs to rename after visiting their desktop (`vd tab focus <id>` takes them there; then `vd tab rename`), duplicates, and `vd setup` for unconnected browsers.

Always offer the undo: *"Not what you wanted? I can roll all of it back with `vd layout rollback`."* If the user says yes, preview with `vd layout rollback --dry-run --json`, then run `vd layout rollback --yes --json`. It undoes the latest apply, newest change first: windows and tabs go back, names and titles go back, and desktops the layout created are removed if they are empty. A desktop the user has since put windows on is kept, and the rollback says so. `vd layout history` lists past applies.

## Command reference

Everything the skill needs, so there's no need to check `--help`. DESKTOP is a number, a name, a unique part of a name, or `current` / `next` / `prev` / `first` / `last`.

| Purpose | Command |
|---|---|
| Layouts | `vd layout plan FILE [--json]` (read-only) · `vd layout apply FILE --yes --json` · `vd layout rollback [ID] --yes --json` · `vd layout history` · `vd layout save FILE` (current state as a layout file) |
| Layout rules | windows: `0x…` handle, `proc:NAME`, `title:TEXT` · tabs: ids (`edge:1,edge:2`), `domain:`, `url:`, `title:`, `group:`, `window:0x…`, or `{ match: …, window: own }` · `from: N` claims and renames an existing desktop |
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
| Browser tabs missing entirely | That browser has no extension connected. Move its windows whole; mention `vd setup`. |
| Pinned window | Shown on all desktops. `vd` skips it. Leave it. |
