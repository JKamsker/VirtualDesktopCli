# Windows versions

`vd` runs on Windows 10 1607 / Windows Server 2016 (build 14393) and every newer release, including Windows 11 and Windows Server 2025. The virtual desktop API it uses is undocumented, and Microsoft changes it between releases. So `vd` carries one interface layout per release family (a *variant*), picks the right one at startup, and tells you clearly when your Windows cannot do something.

Run `vd doctor` to see which variant your machine uses and which features it has.

## Supported versions

| Variant | Windows | Builds | Tested |
|---|---|---|---|
| A | Windows 10 1607, 1703, 1709; Windows Server 2016 | 14393 to 16299 | unit tests only |
| B | Windows 10 1803 | 17134 | unit tests only |
| C | Windows 10 1809 to 22H2; Windows Server 2019 | 17763 to 19045 | unit tests only |
| D | Windows Server 2022 | 20348 | live in CI (`windows-2022`) |
| E | Windows 11 21H2 | 22000 | unit tests only |
| F | Windows 11 22H2 before update 2215 | 22449 to 22621.2214 | unit tests only |
| G | Windows 11 22H2 / 23H2, updates 2215 to 3084 | 22621.2215 to 22631.3084 | unit tests only |
| H | Windows 11 22H2 / 23H2, update 3085 (January 2024) and later | 22621.3085+, 22631.3085+ | unit tests only |
| I | Windows 11 24H2, 25H2 and later; Windows Server 2025 | 26100+ | live in CI (`windows-2025`, `windows-11-arm`) and daily use |

Not supported:

- Windows 10 1507 and 1511 (builds 10240 and 10586). No maintained source documents their interfaces.
- Pre-release Insider builds between 22636 and 26099 (the 2023 Canary builds). They used a short-lived layout of their own.

Builds newer than the newest one `vd` was checked against (26300) use variant I, with a safety catch:

- Commands that only read (`list`, `show`, `doctor`, `layout plan`…) work.
- Commands that switch, create, rename, remove or reorder desktops, or move or pin windows (including `tab move`, `tab focus`, `layout apply` and `layout rollback`), refuse with `unsupported` (exit 6), because Microsoft may have changed the interface in a way `vd` can't detect. `--dry-run` previews still work, and so do `tab close`, `tab rename` and `vd setup`, which never go through the desktop interface. Set the environment variable `VD_ALLOW_UNKNOWN_BUILD=1` to run them anyway.
- `vd doctor` shows a warning.
- If explorer does not have the expected interfaces at all, every command fails with a clear `unsupported` error instead of calling into the wrong place.

## What works where

| Feature | A, B | C before 2004 | C 2004 to 22H2 | D (Server 2022) | E, F (Win 11 21H2/22H2) | G, H, I (Win 11 22H2 .2215+) |
|---|---|---|---|---|---|---|
| List, create, switch, remove desktops | yes | yes | yes | yes | yes | yes |
| Move windows | yes | yes | yes | yes | yes | yes |
| Pin and unpin windows and apps | B only† | yes | yes | yes | yes | yes |
| Browser and Terminal tabs, layouts | yes* | yes* | yes* | yes* | yes | yes |
| Desktop names (`--name`, `rename`, select by name) | no | no | yes | yes | yes | yes |
| Reorder desktops (`desktop move`, layout `order: true`) | no | no | no | no | yes | yes |
| Per-desktop wallpaper (`desktop wallpaper`) | no | no | no | no | yes | yes |
| Slide animation when switching | no | no | no | no | no | yes |

\* Layouts that create or rename desktops need desktop names, and layouts with `order: true` need reordering. Layouts that only place windows and tabs onto existing desktops work everywhere: without desktop names, give each entry `from:` (the desktop number or id) and the name `Desktop N`, which is what `vd layout save` writes for unnamed desktops.

† Variant A (Windows 10 1607 to 1709, Windows Server 2016) can't pin; see [known uncertainties](#what-ci-covers).

When a feature is missing, the command fails before changing anything, with error kind `unsupported` and exit code 6. The message names your Windows version, and the hint says what to do instead. For example, on Windows Server 2022:

```text
$ vd desktop move Mail 1
error: Reordering desktops is not available on Windows Server 2022 (build 20348.2227).
hint: Only Windows 11 can reorder desktops. Remove a desktop and create it again to put it last.
```

`--dry-run` fails the same way, so a preview never promises something the real run cannot do. Switching never fails for lack of animation: without it, `vd` simply switches instantly.

## How detection works

1. `vd` reads the build number from the OS version and the update revision (UBR) from `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\UBR`.
2. It picks the variant for that build. On Windows 11 22H2/23H2 (builds 22621 to 22631) the UBR decides between F, G and H.
3. It asks explorer for that variant's interfaces with `QueryService`. Explorer answers `E_NOINTERFACE` for interfaces it does not have, so a wrong guess is caught before any call.
4. If the variant does not answer, `vd` tries its neighbours with *different* interface IDs (for example G and H when the UBR could not be read). `vd doctor` notes when it fell back.
5. Two pairs share interface IDs but not their layout: E/F (build 22449 added a method without changing the ID) and H/I (build 26100 did the same). For these, only the build number decides. `vd` never falls back from one to the other.
6. If no variant answers, commands fail with `unsupported` and a pointer to this page.

`vd doctor` shows both halves: the *Windows build* row names the platform `vd` predicts from the build number, and the *Shell interface* row names the variant it actually connected to. After a fallback the two differ.

The layouts live in `src/Vd.Cli/Shell/Interop/Variants/`, one file per layout: `Win10Interop.cs` (A to C), `Server2022Interop.cs` (D), `Win11v21H2Interop.cs` (E, F), `Win11v23H2Interop.cs` (G, H), `Win11v24H2Interop.cs` (I), and the three view families `Views1607.cs` (A), `Views1803.cs` (B) and `ViewsModern.cs` (C to I). The selection logic is `src/Vd.Cli/Shell/ShellVariants.cs`.

## What CI covers

GitHub's hosted Windows runners are throwaway VMs with an interactive desktop and explorer running. The **Windows smoke** workflow (`.github/workflows/windows-smoke.yml`) builds `vd`, runs the unit tests, and then runs `tests/smoke/windows-smoke.ps1` live on each image. The script checks `vd doctor`, then creates, renames, reorders, switches to and removes a desktop, moves a window onto it, and pins and unpins that window. Each feature the variant lacks must fail with `unsupported` instead. If a step fails, the script still removes the desktop it created. The **Build** workflow runs the same script on `windows-2025` before it publishes anything.

| Runner | Windows | Variant | Notes |
|---|---|---|---|
| `windows-2025` | Windows Server 2025, build 26100 | I | must pass |
| `windows-2022` | Windows Server 2022, build 20348 | D | must pass |
| `windows-11-arm` | Windows 11 ARM64, build 26200 | I | must pass; programs cannot take the foreground there, so nothing checks focus |

GitHub retired its Windows Server 2019 image in 2025 and never offered Windows 10 or Windows 11 21H2 to 23H2. Variants A, B, C, E, F, G and H are therefore covered by unit tests of the selection and feature logic only. Their interface declarations follow MScholtes/VirtualDesktop and were cross-checked against symbol dumps of `twinui.pcshell.dll` for builds 17763, 20348, 22000, 22483, 22621, 22631 and 26100 (FuPeiJiang/Windows-BuildNumber-VirtualDesktop).

Known uncertainties on the untested variants:

- **A (Windows 10 1607 to 1709, Server 2016):** sources disagree on the layout of `IApplicationView` for this build, so `vd` never calls a method on a window view there. It lists windows with `EnumWindows` and asks the documented `IVirtualDesktopManager` (`GetWindowDesktopId`) which desktop each one is on. The list follows the Alt+Tab rules as far as they are known (best effort): visible and titled; no UWP `Windows.UI.Core.CoreWindow` (its frame window is the entry); nothing cloaked by its app or its owner (`DWMWA_CLOAKED` 1 or 4), while windows cloaked by the shell (2, which is what windows on other desktops are) stay; `WS_EX_APPWINDOW` always counts, otherwise no tool windows, no `WS_EX_NOACTIVATE` windows and no windows owned by a visible window. An owned window whose owner is hidden (WinForms, Java) counts. To move a window it first tries the documented `MoveWindowToDesktop`; if that is refused, it hands explorer its own view of the window for the internal move call, so `vd` still calls nothing on the view itself. Pinning windows and apps to all desktops needs view methods, so it fails with `unsupported` (exit 6). `vd doctor` shows "Window views: unverified on this build, using the public API".
- **A versus B:** both use the same view collection, so `vd` tells them apart by asking one open window for the view interface. With no windows open, it trusts the build number.
- **C (Windows 10 2004 and later):** desktop names are read from the registry, like upstream does, and set through `IVirtualDesktopManagerInternal2`.
- **G versus H:** the switch happened with update 3085 (January 2024 preview). Some sources say 3155 (February 2024). Either way, `vd` tries both.
- **A to H:** to keep taskbar buttons from flashing, `vd` hands the focus to "Program Manager" during a switch, as upstream does on those builds. On 24H2 and later it uses the XAML host window instead.

## Reporting a broken build

If `vd` fails on your Windows version, please open an issue at <https://github.com/JKamsker/VirtualDesktopCli/issues> with:

1. the output of `vd doctor --json`, which includes the build, update revision, the variant `vd` picked, and each check;
2. the failing command, run again with `--verbose`;
3. the diagnostic log, if the error message mentions one (they are in `%LOCALAPPDATA%\vd\logs`).
