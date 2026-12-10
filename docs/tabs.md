# Tabs

`vd tab` lists browser and Windows Terminal tabs and moves them between desktops. This page explains how that works for each app, how to connect your browsers with `vd setup`, and what to do when tabs are missing. For the basics, see the [README](../README.md). For the full list of tab commands and selectors, see [commands.md](commands.md).

## How it works

Windows can only move whole windows between desktops. To move a tab, `vd` asks the browser to put it in a window first, then moves that window.

| App | How vd sees tabs | list | move | focus | close | rename |
|---|---|---|---|---|---|---|
| Edge, Chrome, Brave | the *vd tabs bridge* extension | yes | yes | yes | yes | – |
| Firefox | the same extension (a temporary add-on until a signed build ships, see [Setup](#setup)) | yes | yes | yes | yes | – |
| Windows Terminal | UI Automation (no setup) | yes | whole window only | yes | – | yes |

`vd tab list --app` also knows `opera` and `vivaldi`, but `vd setup` does not connect those browsers.

### How `vd tab move` moves tabs

It picks the least disruptive way:

1. If the target desktop already has a window of that browser, the tabs are added to it. `--new-window` turns this off.
2. If you selected every tab of a window, the window itself moves.
3. Otherwise the tabs go into a new window, which `vd` moves to the target desktop.

Tab groups are recreated in the target window. Private and normal tabs never share a window.

## Windows Terminal

Terminal tabs need no setup. Terminal does have a few limits:

- **One tab can't move on its own.** Windows Terminal has no way to detach a single tab from outside, so `vd` tells you to drag the tab out instead of guessing. Whole Terminal windows move fine.
- **Tabs on other desktops.** Terminal only shows its tabs to other programs while the window is on the current desktop. For Terminal windows elsewhere, `vd tab list` shows only the active tab, marked `(+hidden?)` (`"partial": true` in JSON). Its position is unknown, so its id is `terminal:0x1A2B:active`, meaning "whichever tab is selected". `vd tab focus` on it switches to the desktop and brings the window up without changing the selection. Afterwards the same id resolves to that selected tab, for example in `vd tab rename`.
- **Renaming** goes through the tab's own *Rename tab* menu: `vd tab rename terminal:0x1A2B:2 "sandbox dev server"`. `--clear` gives the title back to the shell.
- **Reading.** `vd tab show <tab> --content` shows the tab's last lines, so you can see its folder and recent commands. To read a background tab, `vd` selects it for a moment and then restores the previous selection.
- **Windows on other desktops.** Renaming or reading a tab in a window on another desktop (by `:active` or by number, like `terminal:0x1A2B:2`) asks you to switch to that desktop first. `vd tab focus terminal:0x1A2B:2` does that for you: it switches there, then selects tab 2.

## Setup

Browsers need the *vd tabs bridge* extension. Run this once per browser (for Firefox, see the note below the table):

```powershell
vd setup                # every installed browser
vd setup edge firefox   # or just these (edge, chrome, brave, firefox)
```

Browsers never let a program install an extension silently, so `vd setup` asks each browser in the friendliest way it allows, then waits until the extension connects:

| Browser | What `vd setup` does | What you do |
|---|---|---|
| Edge, Chrome (store listing) | Registers the store extension, so the browser offers it, and opens the store page | Click *Get* / accept |
| Edge, Chrome, Brave (no listing yet) | Copies the extension folder path to the clipboard. Browsers refuse to open `edge://extensions` for other programs | Open `edge://extensions` (or `chrome://extensions`, `brave://extensions`), turn on *Developer mode*, click *Load unpacked*, paste |
| Firefox (release with a signed `.xpi`) | Opens the bundled `vd-tabs-firefox.xpi` in Firefox | Click *Add* |
| Firefox (no signed `.xpi`, including 0.2.0) | Opens `about:debugging` with the manifest path in the clipboard | *Load Temporary Add-on*, paste. Lasts until Firefox restarts |

**Firefox today:** Firefox keeps only add-ons signed by Mozilla, and no release has a signed `.xpi` yet (0.2.0 included). So Firefox gets a temporary add-on, which it removes on every restart: run `vd setup firefox` again after each Firefox restart. Edge, Chrome and Brave keep the extension, so for them setup is one-time. Releases sign the add-on once the repository has addons.mozilla.org API keys: a maintainer adds the `AMO_JWT_ISSUER` and `AMO_JWT_SECRET` secrets, and the next stable tag ships a signed `vd-tabs-firefox.xpi` (see [development.md](development.md#stable-releases)).

The extension is not listed in the Edge or Chrome stores yet, so today Edge, Chrome and Brave use the *Load unpacked* route. The store route turns on once it is listed: set `BrowserSetup.EdgeStoreId` / `ChromeStoreId` to the store-assigned ids. The native host then accepts those ids alongside the unpacked one.

Options:

- `--no-open` only prints the steps. `--no-wait` doesn't wait for the extension to connect. `--dry-run` shows what would change.
- In scripts (`--json`, `--quiet`, or no terminal) `vd setup` never opens anything.
- `vd setup --remove` undoes it: it unregisters `vd` from the browsers. Then remove the extension in the browser.
- `vd doctor` shows which browsers are connected.

Run `vd setup` again after you update, move or reinstall `vd`.

### What `vd setup` changes on your machine

- It copies the extension to `%LOCALAPPDATA%\vd\extension`.
- It registers `vd` as the extension's native-messaging host under `HKCU` (no admin rights needed).
- The browser runs a copy of `vd` from `%LOCALAPPDATA%\vd\host\<version>`, not the installed tool. That way a running browser never blocks `dotnet tool update`.

After an update, `vd` warns that the browser's helper is outdated, and `vd setup` restarts it. The extension reconnects within a minute.

### Privacy

The extension can read every tab's title and URL. It talks only to the `vd.exe` the browser starts on this machine. That process talks only to `vd` commands run by the same Windows user, over a named pipe restricted to that user. Nothing is sent anywhere else.

## Troubleshooting

Start with `vd doctor`. It lists each running browser and whether its extension is connected.

| You see | What it means and what to do |
|---|---|
| `Edge is running, but its vd extension is not connected, so its tabs are missing` | The extension isn't installed or hasn't connected yet. Run `vd setup edge` (or the browser named). Its windows can still be moved whole. |
| `Edge runs vd 0.1.0 as its helper, but this is vd 0.2.0` | You updated `vd`, and the browser still runs the old helper. Run `vd setup`. |
| `The edge extension speaks bridge protocol N, but this vd needs M` | The extension and `vd` don't match. Run `vd setup` and reload the extension in the browser. |
| `vd runs elevated (as administrator) and cannot talk to the browser extension` | The extension's pipe only accepts your normal user. Run `vd` from a normal (not elevated) terminal. |
| `Could not …: access denied` for a Terminal tab | Windows Terminal runs as administrator. Run `vd` from an elevated terminal too. |
| A tab's desktop shows `?` | Two browser windows have identically titled active tabs, so `vd` won't guess which window is which. Address the tabs by id. |
| `'edge:5' names 2 tabs` | Two instances of one browser (Edge and Edge Beta, or two user-data folders) share tab ids. Select the tab by `title:` or `url:`. |
| `'domain:github.com' matches 7 tabs` | A pattern like `domain:github.com` matched several. Use an id list, or add `--all` on purpose. |
| Only one tab of a Terminal window is listed, marked `(+hidden?)` | The window is on another desktop. Switch there (or `vd tab focus` it) to see all its tabs. |

If the browser side fails, the helper writes `%LOCALAPPDATA%\vd\logs\native-host.log`. Other failures are covered in [scripting.md](scripting.md#errors-and-diagnostics).
