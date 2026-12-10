# Development

This page is for working on `vd` itself: building and testing it, finding your way around the source, and cutting a release. It ends with notes on how the COM interop differs from the project it was ported from. If you just want to use `vd`, the [README](../README.md) is the place to start.

## Build from source

You need the .NET 10 SDK (see `global.json`). The result runs on Windows 10 1607 / Windows Server 2016 and newer; see [windows-versions.md](windows-versions.md) for what works where.

```powershell
dotnet build
dotnet test
dotnet pack src/Vd.Cli -o artifacts
dotnet tool install -g VirtualDesktopCli --add-source artifacts
```

The debug build lands in `src\Vd.Cli\bin\Debug\net10.0\vd.exe`, which you can run directly.

A standalone, self-contained `vd.exe` (what the release zips contain) is built like this:

```powershell
dotnet publish src/Vd.Cli -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish/win-x64
```

## Tests

- `dotnet test` runs `tests/Vd.Cli.Tests`. The tests run the real command tree against in-memory fakes for the shell, the browsers and Windows Terminal, so they never touch your desktops.
- The browser extension has its own tests, run with Node.js (22 or newer) against a fake tabs API:

  ```powershell
  node --test "extension/test/*.test.mjs"
  ```

CI runs both. `.github/workflows/windows-smoke.yml` also runs `tests/smoke/windows-smoke.ps1` on hosted Windows runners (`windows-2025`, `windows-2022`, `windows-11-arm`, all must pass): a live test that creates, switches and removes real desktops. `build.yml` runs it on `windows-2025` too, before it publishes. It changes desktops and windows, so run it yourself only on a throwaway VM.

`.github/workflows/e2e-tabs.yml` runs `tests/e2e/tabs-e2e.ps1` on `windows-2025`: an end-to-end test of `vd tab` against a real Microsoft Edge. It runs `vd setup edge`, starts Edge with a fresh profile, the unpacked extension (`--load-extension`, or `Extensions.loadUnpacked` over the DevTools pipe where a browser ignores that flag) and local test pages. It then checks `tab list`, `tab move` (new window on a new desktop, a comma list, `--new-window`), `tab focus`, `tab close`, `layout save`/`plan` and `layout apply`/`rollback`. It also installs the portable Windows Terminal from its GitHub release and checks `tab list --app terminal`, `tab rename` and `tab show --content`; if that install fails, the Terminal part is skipped. Like the smoke test, it registers a native host and changes desktops, so it is only for throwaway machines.

## Source layout

```text
src/Vd.Cli/
  Program.cs            command tree (the whole product surface in one place)
  Common/               global flags, output runtime + JSON envelope, confirmation, errors, DI bridge
  Desktops/             one file per desktop command + selector + formatting
  Windows/              one file per window command + selector + formatting
  Tabs/                 one file per tab command + selector, catalog, move planner + mover, window matcher
    Bridge/             native-messaging host (vd.exe started by the browser) and named-pipe client
    Terminal/           Windows Terminal tabs via UI Automation
    Setup/              extension install + native-host registration
  Layouts/              one file per layout command + parser, planner, executor, undo, journal, exporter
  Setup/                the `vd setup` command
  Doctor/
  Shell/                IVirtualDesktopShell abstraction + COM implementation, variant selection, capabilities
    Interop/            shared COM interfaces, HSTRING marshalling, P/Invoke, UI Automation
      Variants/         the interfaces that change between Windows builds, one file per layout
extension/              the browser extension (one background.js, a manifest per browser family)
  test/                 node --test against a fake tabs API
tests/Vd.Cli.Tests/     runs the real command tree against in-memory fakes (shell, browsers, Terminal)
tests/smoke/            live smoke test for CI runners and throwaway VMs
skills/organize-desktops/   the Claude skill (see agent-skill.md)
```

## Releasing

`.github/workflows/build.yml` builds and tests every pull request and every push. What it publishes depends on what was pushed:

| Push | Version | nuget.org | GitHub release |
| --- | --- | --- | --- |
| Pull request | csproj `<Version>` | no | no |
| `main` | `<base>-ci.<run number>`, e.g. `0.2.0-ci.57` | yes, as a prerelease (skipped if only docs changed) | no |
| Tag `v1.2.3` / `v1.2.3-beta.1` | `1.2.3` / `1.2.3-beta.1` | yes | yes |

Every run also keeps its `.nupkg` and zips as the `packages` workflow artifact, downloadable from the run's page on the Actions tab.

### Builds from `main`

Every push to `main` publishes a new prerelease, so the latest `main` build is always one command away:

```powershell
dotnet tool update -g VirtualDesktopCli --prerelease
```

The version is `<base>-ci.<run number>`. `<base>` is the largest of:

- the `<Version>` in `src/Vd.Cli/Vd.Cli.csproj`,
- the patch after the latest stable tag: with `<Version>0.2.0</Version>` and the tag `v0.2.0` already out, `main` builds are `0.2.1-ci.N`,
- the version of the latest prerelease tag without its suffix: after `v0.3.0-beta.1`, `main` builds are `0.3.0-ci.N`.

Only tags merged into the built commit count (`git tag --merged HEAD`), so a tag on another branch doesn't move `main`. The run number only ever grows, so each build sorts above the one before. `ci.N` sorts above `alpha.N` and `beta.N` of the same base (but below `rc.N`), and every prerelease sorts below its stable release, so `dotnet tool update` without `--prerelease` keeps users on stable versions.

A push that only changes documentation (`docs/`, `*.md`, `skills/`, `LICENSE`, `.github/ISSUE_TEMPLATE/`) is built and tested but not published. These builds are not signed for Firefox and get no GitHub release. `README.md` and `THIRD-PARTY-NOTICES.md` don't count as documentation here: they are packed into the package, so a change to them publishes.

When pushes to `main` pile up, not every one is published. Only one publish job runs at a time, and GitHub keeps at most one more waiting behind it. A newer run's publish cancels the one already waiting and takes its place. So once the running publish is done, only the newest waiting run publishes; the builds in between are skipped (their publish job shows as cancelled). Their packages are still in their `packages` workflow artifact.

To start the next minor or major line, bump `<Version>` in the csproj (say to `0.3.0`). From then on `main` builds are `0.3.0-ci.N`.

### Stable releases

To publish a release, push a version tag on the commit you want to ship:

```powershell
git tag v0.2.0
git push origin v0.2.0
```

After that, `main` builds continue as `0.2.1-ci.N`, unless the csproj already names a higher version.

For tags and `main` builds, the workflow:

1. **Stamps the version** into the extension manifests. Browsers only take dotted numbers, and addons.mozilla.org signs each version once, so a prerelease (a beta tag or a `main` build) gets a unique number just below its release: `v1.2.3-beta.1` and `1.2.3-ci.N` stamp `1.2.2.<run number>` (`1.2.0-…` stamps `1.1.65535.<run>`, `1.0.0-…` stamps `0.65535.65535.<run>`). Tags must look like `v1.2.3` or `v1.2.3-beta.1`.
2. **Builds and tests**, and runs the live smoke test (`tests/smoke/windows-smoke.ps1`) on a `windows-2025` runner; nothing is published unless it passes. Then it signs the Firefox add-on for stable tags, if the `AMO_JWT_ISSUER` / `AMO_JWT_SECRET` secrets exist. Signing comes only after the tests pass, since each version can be signed once. These are free API keys from addons.mozilla.org (Developer Hub > Manage API Keys); the add-on is signed as unlisted, with no public listing. Prereleases and `main` builds are not signed.
3. **Packs**, and pushes to nuget.org via [Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing), so no API key is stored. Only one publish per branch or tag runs at a time, and a running one is never cancelled (see above for what happens to waiting ones).
4. **Creates a GitHub release** (tags only) with:
   - the `.nupkg`
   - standalone `vd-<version>-win-x64.zip` and `vd-<version>-win-arm64.zip`
   - `vd-tabs-chromium.zip` and `vd-tabs-firefox.zip`
   - the signed `vd-tabs-firefox.xpi` (stable releases, when signing is configured)

   Tags with a `-` (like `v1.2.3-beta.1`) become GitHub prereleases.

The signed `.xpi` is also bundled inside the tool, so `vd setup` can hand it straight to Firefox.

Publishing relies on a nuget.org Trusted Publishing policy for this repo, workflow `build.yml` and environment `production`, plus a `NUGET_USER` secret holding the nuget.org username. Renaming the workflow file or the environment breaks publishing. Pull requests never publish and never see these secrets: only pushes to this repository's `main` and `v*` tags reach the publish job.

## Porting notes (vs. MScholtes/VirtualDesktop)

The COM interop in `src/Vd.Cli/Shell/Interop` is ported from [MScholtes/VirtualDesktop](https://github.com/MScholtes/VirtualDesktop) (see [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md)). The differences:

- On .NET 5+, `UnmanagedType.HString` and `InterfaceIsIInspectable` are not supported. HSTRINGs are therefore marshalled through `combase.dll`, and `IApplicationView` declares the three IInspectable slots by hand.
- App-id parameters are declared `LPWStr`, matching the native `PCWSTR`. The original passed BSTRs, which happens to work.
- `vd` enumerates windows through the shell's application-view collection, which is what Alt+Tab uses, instead of `EnumDesktopWindows` plus title heuristics. The exception is variant A (Windows 10 1607 to 1709, Server 2016), whose view layout is unverified: there `vd` uses `EnumWindows` and the documented `IVirtualDesktopManager`, and never calls a view method (see [windows-versions.md](windows-versions.md#what-ci-covers)).
- Upstream ships one executable per Windows release. `vd` carries every layout (`Shell/Interop/Variants/`) and picks one at startup from the build number and update revision, then confirms it by asking explorer for the interfaces. Some releases changed the vtable without changing the GUID, so the build number decides between those. See [windows-versions.md](windows-versions.md).
- Parameters that take an `IApplicationView` are raw interface pointers, because the view GUID changed in 1803 and 1809 while the interfaces that take views did not.
