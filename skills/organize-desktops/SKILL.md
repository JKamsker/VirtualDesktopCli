---
name: organize-desktops
description: Tidy up Windows 11 virtual desktops with the `vd` CLI. Takes a snapshot of every desktop, window, browser tab and Windows Terminal tab, proposes a grouping into named virtual desktops as an ASCII map with a numbered change list, lets the user adjust it, then applies it (creates and names desktops, moves windows, splits browser tabs into per-group windows, names generic Terminal tabs) and verifies the result. Use this whenever the user wants to organize, sort, group, declutter or clean up their desktops, windows or tabs, says they have too many tabs or windows open, wants one desktop per project or topic, asks where things should go, or wants Terminal tabs named after what they do, even if they never say "vd" or "virtual desktop".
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
- Keep the `-Json` output of the same script (`snapshot.ps1 -Json > before.json`, in a scratch folder) if you want to offer an undo later.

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

Show the target layout as an ASCII map, one block per desktop. Then show a numbered change list and your assumptions. Use plain box-drawing characters and no emoji, so columns stay aligned in any terminal. Example:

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

Changes (6)
  1. create desktop "Tickets"
  2. rename desktop 4 "Desktop 4" → "Orion"
  3. rename tab   terminal:0x82020E:1 "PowerShell"     → "sandbox"
  4. move tabs    edge:1128593928,…  (4, new window)   → Tickets
  5. move window  VS Code 0x109D8                      → Tickets
  6. move window  Teams 0x20688                        → Comms

Assumptions: up to 7 desktops; existing desktops may be renamed; this terminal stays on "vd".
Duplicates (not touched): Notifications ×2, Timesheet ×2.
```

End with a short question that invites changes. For example: *"Apply this? Or adjust: 'merge Tickets into Main', 'only 4 desktops', 'leave Teams where it is', 'call it Bugs'."* Then **stop and wait.** The user owns their desktops, and a wrong move scatters their work.

When the user adjusts, update the plan and show the map again (the changed blocks are enough if it's long). Repeat until they accept.

## 5. Apply

Desktop numbers shift when desktops are created, so after step 1 refer to desktops **by name**. Window handles and tab ids stay valid throughout. The exception is `terminal:0x…:active`: it means "the tab selected in that window", so it follows the selection, and once the window is on the current desktop `vd tab list` shows its real tab numbers instead.

Apply in this order:

1. **Desktops:** `vd desktop create --name "Tickets"`, `vd desktop rename 4 "Orion"`. Reorder only if the user asked (`vd desktop move "Comms" 2`).
2. **Terminal tabs first, before anything moves:** `vd tab rename terminal:0x40E0E:2 "sandbox dev server"`. Renaming only works while the window is on the current desktop, so a Terminal window you are about to move away can only be renamed now. For windows already on other desktops, list the renames as follow-ups (`vd tab focus <id>` takes the user there, after which the rename works). Don't switch desktops on your own.
3. **Tabs**, one command per group. A comma-separated id list moves exactly those tabs into one window, without `--all`:
   ```
   vd tab move edge:11,edge:12,edge:13 "Tickets" --json
   ```
   `vd` picks the gentlest route. It joins a browser window already on that desktop, moves a whole window when all of its tabs are listed, or opens a new window and moves it. Add `--new-window` to split tabs into their own window on a desktop that already has one of that browser. That includes the desktop they're on now, e.g. separating "Reviews" from leftovers on Main.
4. **Windows:** `vd window move 0x109D8 "Tickets"`. Several at once: one command per handle.

Run with `--json` and read `ok` and `data` instead of parsing text. When some steps of one command fail, `ok` is `false` but `data` still lists what moved (`data.failed` holds the rest, with reasons). `vd` keeps the user on the desktop they're looking at; never add `--follow` unless asked. Unless asked, never run `vd desktop remove`, `vd tab close` or anything else that deletes. If a step fails, carry on with the rest and report it.

## 6. Verify and report

Run the snapshot again and show the final map. If anything is not where the plan said, say what and why:
- a tab in an unidentified window,
- a partial Terminal window that moved with tabs you couldn't see,
- a browser without the extension.

Finish with what's left for the user: Terminal tabs to rename after visiting their desktop, duplicates, and `vd setup` for unconnected browsers. If you kept `before.json`, offer to undo.

## Command reference

Everything the skill needs, so there's no need to check `--help`. DESKTOP is a number, a name, a unique part of a name, or `current` / `next` / `prev` / `first` / `last`.

| Purpose | Command |
|---|---|
| Desktops | `vd desktop list` · `create --name N` · `rename DESKTOP NAME` · `move DESKTOP POSITION` |
| Windows | `vd window list [--desktop D]` · `show HANDLE` · `move HANDLE DESKTOP` |
| Tabs | `vd tab list [SELECTOR] [--app edge\|firefox\|terminal] [--desktop D] [--group-by domain\|desktop\|window\|app\|group]` |
| Tab moves | `vd tab move ID[,ID…] DESKTOP [--new-window]` · pattern selectors (`domain:`, `url:`, `title:`, `group:`, `window:0x…`) need `--all` |
| Terminal tabs | `vd tab show ID --content [--lines N]` · `vd tab rename ID "TITLE"` · `--clear` restores the shell's title |
| Safety | every changing command takes `--dry-run`; all take `--json` |

## Gotchas

| Symptom | Cause and what to do |
|---|---|
| Tab shows desktop `?` | Two browser windows have identically titled active tabs, so `vd` won't guess. Address the tabs by id; use `--new-window` if needed. |
| `partial (other tabs hidden)` | Terminal window on another desktop, listed as `terminal:0x…:active`. Moving that tab moves the whole window, hidden tabs included. Say so in the proposal. |
| `'edge:5' names 2 tabs` | Two instances of one browser (Edge and Edge Beta, or two user-data folders) share tab ids. Select those tabs by `title:` or `url:` instead. |
| A single Terminal tab can't move | Terminal can't detach a tab from outside. Only whole windows move. Suggest the user drag the tab out first. |
| `vd tab move … ` says "matches N tabs" | A pattern selector like `domain:github.com` matched several. Use an id list, or add `--all` on purpose. |
| Browser tabs missing entirely | That browser has no extension connected. Move its windows whole; mention `vd setup`. |
| Pinned window | Shown on all desktops. `vd` skips it. Leave it. |
