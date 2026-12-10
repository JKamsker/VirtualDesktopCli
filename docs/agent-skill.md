# Agent skill: organize-desktops

[`skills/organize-desktops`](../skills/organize-desktops/SKILL.md) is a Claude skill built on `vd`. You tell Claude, in your own words, how you want your desktops sorted. Claude looks at everything that's open, proposes a set of named desktops, and only changes things after you agree. This page explains what the skill does, how to install it, and how it keeps your desktops safe. For `vd` itself, see the [README](../README.md).

## What it does

1. **Look.** It takes a snapshot of all desktops, windows, browser tabs and Windows Terminal tabs (with [`scripts/snapshot.ps1`](../skills/organize-desktops/scripts/snapshot.ps1)). It can also read what generic Terminal tabs (`PowerShell`, `cmd`…) are doing: their folder and last command. That text ends up in the conversation and can include whatever was on screen (a token on a command line, say), so the skill mentions it, and asks first or skips it if you prefer.
2. **Propose.** It groups things by project or topic and proposes named desktops, as an ASCII map plus a [layout file](layouts.md). It shows the numbered change list that `vd layout plan` makes of that file, and the assumptions it made. You can say how many desktops you want, and whether existing ones may be renamed or repurposed.
3. **Apply.** After you accept or adjust the plan, it applies the layout file in one journaled step: it creates and names desktops, moves windows and tabs, and names generic Terminal tabs after what they do. Then it shows the result and offers `vd layout rollback` if you don't like it.

## Install

1. Install `vd` 0.2.0 or newer, which has `vd layout` (see the [README](../README.md#install)): `dotnet tool install -g VirtualDesktopCli`, or `dotnet tool update -g VirtualDesktopCli` if you have an older `vd`. The skill checks this first.
2. Optional: run `vd setup` so the skill can split browser tabs, not just move whole browser windows.
3. Install the skill from the [JKamsker/Skills](https://github.com/JKamsker/Skills) marketplace. In Claude Code:

   ```text
   /plugin marketplace add JKamsker/Skills
   /plugin install organize-desktops@jkamsker-skills
   ```

   Codex works the same way (`codex plugin marketplace add JKamsker/Skills`, then `codex plugin add organize-desktops@jkamsker-skills`). For other agents, or to try local changes, copy the `skills/organize-desktops` folder into the agent's skills directory (for Claude Code: `~/.claude/skills/`).

Then ask Claude to "sort my desktops".

The skill's source of truth is [`skills/organize-desktops`](../skills/organize-desktops/SKILL.md) in this repository, because it changes together with `vd`. The marketplace carries a copy (without the evals), kept in sync by the `skill-sync` workflow: when a push to `main` changes `SKILL.md` or `scripts/`, it copies both to `plugins/organize-desktops/skills/organize-desktops/` in JKamsker/Skills, bumps the plugin's patch version in `plugin.json` and `marketplace.json`, and opens a pull request there. Users get the update once that pull request is merged. The workflow needs a token; see [development.md](development.md#skill-sync).

## Example prompts

- "My virtual desktops are a total mess, too many windows and like 30 browser tabs everywhere. Can you sort everything into sensible desktops?"
- "Group my windows and tabs into at most 4 virtual desktops. Don't rename or repurpose my existing desktops, I like their names."
- "Half my Windows Terminal tabs are just called PowerShell. Figure out what each one is doing and suggest better names, and put all the Jira stuff on its own desktop."

## Safety rules

The skill follows these rules (they are spelled out in [SKILL.md](../skills/organize-desktops/SKILL.md)):

- **Nothing changes until you say yes.** It proposes, then stops and waits.
- **It applies exactly the plan you saw.** It runs `vd layout apply FILE --expect <plan id> --yes`. If anything changed in the meantime, `vd` refuses, and the skill shows you the new plan and asks again.
- **Everything can be undone.** Every change is journaled, and `vd layout rollback` reverses it.
- **It never deletes.** It never closes tabs or removes desktops unless you explicitly ask. Duplicates are pointed out, not closed.
- **It leaves the window hosting it alone** (its terminal, or an agent app like Claude, Codex or Cursor), so the conversation doesn't vanish to another desktop. Pinned windows stay where they are.
- **It doesn't switch desktops on its own.**
- **It stays inside what your Windows can do.** It reads `vd doctor --json` first. Without desktop names (Windows 10 before 2004) it only places things onto the desktops you have; without reordering it never asks for a new order.
- Layout files go in a scratch folder, never in your project.

## Evals

[`skills/organize-desktops/evals`](../skills/organize-desktops/evals/README.md) has test cases for the skill. They run against the **real** desktops, windows and tabs of the machine they run on, and nothing technical stops a misbehaving run from moving things. Run them only on a machine where that would be harmless, such as a test VM, and with the baseline pass disabled:

```text
claude plugin eval . --ablation none
```

The evals README explains the details.
