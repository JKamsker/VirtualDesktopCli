# vd

[![Build](https://github.com/JKamsker/VirtualDesktopCli/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/JKamsker/VirtualDesktopCli/actions/workflows/build.yml?query=branch%3Amain) [![NuGet](https://img.shields.io/nuget/v/VirtualDesktopCli?logo=nuget&label=nuget)](https://www.nuget.org/packages/VirtualDesktopCli) [![NuGet prerelease](https://img.shields.io/nuget/vpre/VirtualDesktopCli?logo=nuget&label=nuget%20pre)](https://www.nuget.org/packages/VirtualDesktopCli#versions-body-tab) [![Release](https://img.shields.io/github/v/release/JKamsker/VirtualDesktopCli?label=release)](https://github.com/JKamsker/VirtualDesktopCli/releases/latest) [![License: MIT](https://img.shields.io/github/license/JKamsker/VirtualDesktopCli)](https://github.com/JKamsker/VirtualDesktopCli/blob/main/LICENSE)

**Windows virtual desktops, windows and browser/Terminal tabs, from the command line.**

Too many windows and tabs on one desktop? `vd` lets you sort them into named desktops, one command at a time or all at once from a file you can undo.

- Create, name, switch, reorder and remove virtual desktops.
- Move windows to another desktop, or pin them to all desktops. Pick them by app, title or handle.
- Move browser tabs (Edge, Chrome, Brave, Firefox) and Windows Terminal tabs between desktops, and give Terminal tabs useful names.
- Write down where everything belongs in a layout file, apply it in one step, and roll it back if you don't like the result.
- Start the programs and pages a desktop needs (`launch:` in a layout file), and keep new windows on their desktop with `vd layout watch` (optionally at every sign-in).

```text
> vd desktop list
      #   Name    Windows   Id
────────────────────────────────────
  *   1   Main         12   1a2b3c4d
      2   Mail          3   5e6f7a8b
      3   Orion         4   9c0d1e2f

> vd window move proc:rider64 Orion
Moved 0x1A2B3C rider64 'orion-billing – JetBrains Rider' to desktop 3 'Orion'

> vd tab move domain:atlassian.net Orion --all
Moved 3 tabs to desktop 3 'Orion':
  Edge: 3 tabs into a new window 0x4D5E6F
    edge:101 'PROJ-101 Export settings page - Jira'
    edge:102 'PROJ-102 Dark mode toggle - Jira'
    edge:103 'PROJ-103 Update onboarding copy - Jira'

> vd layout apply work.vd.yaml --yes
Applied 4 of 4 changes from work.vd.yaml. Undo with 'vd layout rollback' (journal 20261210-101500).
```

## Install

```powershell
dotnet tool install -g VirtualDesktopCli     # puts `vd` on your PATH
```

To update later, run `dotnet tool update -g VirtualDesktopCli`. For the latest build from `main`, add `--prerelease`.

Other ways to install, no .NET needed:

- [Scoop](https://scoop.sh): `scoop install https://github.com/JKamsker/VirtualDesktopCli/releases/latest/download/vd.json` (update with `scoop update vd`).
- Standalone: download `vd-<version>-win-x64.zip` (or `win-arm64`) from the [releases page](https://github.com/JKamsker/VirtualDesktopCli/releases/latest), unzip it anywhere and run `vd.exe`.

Then run `vd doctor` to check that your machine is supported.

**Tab completion.** Add `vd completion powershell | Out-String | Invoke-Expression` to your `$PROFILE` to complete commands, flags, desktop names and layout files.

## Your first five minutes

**1. See your desktops.** The current one is marked with `*`.

```powershell
vd desktop list
```

**2. Make a desktop and name it.** It is added at the end; you stay where you are.

```powershell
vd desktop create --name Work
vd desktop rename 1 Main                     # name an existing one
```

**3. Move a window.** `active` is the window in front. `--follow` switches to the target desktop too.

```powershell
vd window list                               # every window, with its desktop
vd window move active Work --follow
vd window move proc:code Work --all          # all VS Code windows
```

**4. Look at your tabs.** Windows Terminal tabs work right away. Browsers need `vd setup` first (see below).

```powershell
vd tab list
vd tab list --group-by domain                # where did all those tabs come from?
vd tab move domain:github.com Work --all --dry-run   # preview, change nothing
```

**5. Save, apply and undo a layout.** Save what you have, edit the file, and apply it. `plan` shows the changes first.

```powershell
vd layout save today.vd.yaml
vd layout plan today.vd.yaml
vd layout apply today.vd.yaml
vd layout rollback                           # changed your mind? undo the last apply
```

Every command has `--help`, and every command that changes desktops, windows or tabs has `--dry-run`.

## Browser tabs

To see and move browser tabs, `vd` needs a small browser extension:

```powershell
vd setup                                     # every installed browser; or: vd setup edge firefox
```

It registers `vd` with each browser and walks you through adding the extension (browsers never let a program do that silently). Run it again after you update `vd`. The extension talks only to `vd` on your machine. Details: [docs/tabs.md](https://github.com/JKamsker/VirtualDesktopCli/blob/main/docs/tabs.md).

For Edge, Chrome and Brave this is a one-time step. Firefox keeps only add-ons that Mozilla has signed. Until a release ships a signed build (0.2.0 doesn't), `vd setup firefox` adds the extension as a temporary add-on: Firefox removes it when it restarts, so run `vd setup firefox` again after each restart.

## Use it from an AI agent

The [organize-desktops](https://github.com/JKamsker/VirtualDesktopCli/blob/main/skills/organize-desktops/SKILL.md) skill lets Claude tidy up your desktops for you. It looks at everything that's open, proposes named desktops as a map and a layout file, and changes nothing until you say yes. Afterwards it offers a one-command rollback. Install it from the [JKamsker/Skills](https://github.com/JKamsker/Skills) marketplace in Claude Code:

```text
/plugin marketplace add JKamsker/Skills
/plugin install organize-desktops@jkamsker-skills
```

Then ask Claude to "sort my desktops". Details, including Codex and other agents: [docs/agent-skill.md](https://github.com/JKamsker/VirtualDesktopCli/blob/main/docs/agent-skill.md).

## Learn more

| Page | What's in it |
|---|---|
| [Commands](https://github.com/JKamsker/VirtualDesktopCli/blob/main/docs/commands.md) | Every command and flag, and how to pick desktops, windows and tabs |
| [Tabs](https://github.com/JKamsker/VirtualDesktopCli/blob/main/docs/tabs.md) | Browser and Windows Terminal tabs, `vd setup`, troubleshooting |
| [Layouts](https://github.com/JKamsker/VirtualDesktopCli/blob/main/docs/layouts.md) | The layout file format, plan, apply, rollback, save and history |
| [Scripting](https://github.com/JKamsker/VirtualDesktopCli/blob/main/docs/scripting.md) | JSON output, exit codes, prompts, `--dry-run`, diagnostics |
| [Agent skill](https://github.com/JKamsker/VirtualDesktopCli/blob/main/docs/agent-skill.md) | The organize-desktops skill for Claude |
| [Windows versions](https://github.com/JKamsker/VirtualDesktopCli/blob/main/docs/windows-versions.md) | Which Windows builds work, which features need newer ones, what CI tests |
| [Development](https://github.com/JKamsker/VirtualDesktopCli/blob/main/docs/development.md) | Building, testing, releasing, source layout, porting notes |

## Requirements

- Windows 10 1607 or newer, Windows 11, or Windows Server 2016 and later. The virtual desktop API is undocumented and changes between Windows releases, so `vd` picks the right variant for your build; a few features (desktop names, reordering, wallpapers) need newer versions. `vd doctor` shows what works on your machine, and [Windows versions](https://github.com/JKamsker/VirtualDesktopCli/blob/main/docs/windows-versions.md) has the full table.
- For the `dotnet tool` install: the .NET 10 SDK. The standalone zip needs nothing.

## License

MIT, see [LICENSE](https://github.com/JKamsker/VirtualDesktopCli/blob/main/LICENSE). The virtual desktop COM interop is ported from [MScholtes/VirtualDesktop](https://github.com/MScholtes/VirtualDesktop), see [THIRD-PARTY-NOTICES.md](https://github.com/JKamsker/VirtualDesktopCli/blob/main/THIRD-PARTY-NOTICES.md).
