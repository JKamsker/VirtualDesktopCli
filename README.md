# vd

[![Build](https://github.com/JKamsker/VirtualDesktopCli/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/JKamsker/VirtualDesktopCli/actions/workflows/build.yml?query=branch%3Amain) [![NuGet](https://img.shields.io/nuget/v/VirtualDesktopCli?logo=nuget&label=nuget)](https://www.nuget.org/packages/VirtualDesktopCli) [![NuGet prerelease](https://img.shields.io/nuget/vpre/VirtualDesktopCli?logo=nuget&label=nuget%20pre)](https://www.nuget.org/packages/VirtualDesktopCli#versions-body-tab) [![Downloads](https://img.shields.io/nuget/dt/VirtualDesktopCli?logo=nuget&label=downloads)](https://www.nuget.org/packages/VirtualDesktopCli) [![Release](https://img.shields.io/github/v/release/JKamsker/VirtualDesktopCli?label=release)](https://github.com/JKamsker/VirtualDesktopCli/releases/latest) [![License: MIT](https://img.shields.io/github/license/JKamsker/VirtualDesktopCli)](https://github.com/JKamsker/VirtualDesktopCli/blob/main/LICENSE)

**Windows virtual desktops, windows and browser/Terminal tabs, from the command line.**

Too many windows and tabs on one desktop? `vd` lets you sort them into named desktops, one command at a time or all at once from a file you can undo.

- Create, name, switch, reorder and remove virtual desktops.
- Move windows to another desktop, or pin them to all desktops. Pick them by app, title or handle.
- Move browser tabs (Edge, Chrome, Brave, Firefox) and Windows Terminal tabs between desktops, and give Terminal tabs useful names.
- Write down where everything belongs in a layout file, apply it in one step, and roll it back if you don't like the result.

```text
> vd desktop list
      #   Name      Windows   Id
───────────────────────────────────────
  *   1   Main           12   3ccfff2a
      2   Mail            3   9e60bd71
      3   Orion             4   f47bf3f3

> vd window move proc:rider64 Orion
Moved 0x5D0A12 rider64 'orion-billing – JetBrains Rider' to desktop 3 'Orion'

> vd tab move domain:atlassian.net Orion --all
Moved 3 tabs to desktop 3 'Orion':
  Edge: 3 tabs into a new window 0x7A0C2
    edge:1128594230 'PROJ-603 Receipt export - Jira'
    edge:1128594231 'OPS-65 Retry failed uploads - Jira'
    edge:1128594240 'BILL-316 Sandbox certificates - Jira'

> vd layout apply work.vd.yaml --yes
Applied 4 of 4 changes from work.vd.yaml. Undo with 'vd layout rollback' (journal 20261210-101500).
```

## Install

```powershell
dotnet tool install -g VirtualDesktopCli     # puts `vd` on your PATH
```

To update later, run `dotnet tool update -g VirtualDesktopCli`. For the latest build from `main`, add `--prerelease` to either command.

No .NET? Every [release](https://github.com/JKamsker/VirtualDesktopCli/releases/latest) has a standalone `vd-<version>-win-x64.zip` (and `win-arm64`). Unzip it anywhere and run `vd.exe`.

Then run `vd doctor` to check that your machine is supported.

## Your first five minutes

**1. See your desktops.** The current one is marked with `*`.

```powershell
vd desktop list
```

**2. Make a desktop and name it.** `--switch` takes you there.

```powershell
vd desktop create --name Work --switch
vd desktop rename 1 Main                     # name an existing one
```

**3. Move a window.** `active` is the window in front. `--follow` switches to the target desktop too.

```powershell
vd window list                               # every window, with its desktop
vd window move active Work --follow
vd window move proc:code Work --all          # all VS Code windows
```

**4. Look at your tabs.** Windows Terminal tabs work right away. Browsers need a one-time `vd setup` (see below).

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

Every command has `--help`, and every command that changes something has `--dry-run`.

## Browser tabs

To see and move browser tabs, `vd` needs a small browser extension. Run this once:

```powershell
vd setup                                     # every installed browser; or: vd setup edge firefox
```

It registers `vd` with each browser and walks you through adding the extension (browsers never let a program do that silently). Run it again after you update `vd`. The extension talks only to `vd` on your machine. Details: [docs/tabs.md](https://github.com/JKamsker/VirtualDesktopCli/blob/main/docs/tabs.md).

## Use it from an AI agent

The [organize-desktops](https://github.com/JKamsker/VirtualDesktopCli/blob/main/skills/organize-desktops/SKILL.md) skill lets Claude tidy up your desktops for you. It looks at everything that's open, proposes named desktops as a map and a layout file, and changes nothing until you say yes. Afterwards it offers a one-command rollback. Copy the folder to `~/.claude/skills/` and ask Claude to "sort my desktops". Details: [docs/agent-skill.md](https://github.com/JKamsker/VirtualDesktopCli/blob/main/docs/agent-skill.md).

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
