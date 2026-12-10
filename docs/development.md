# Development

This page is for working on `vd` itself: building and testing it, finding your way around the source, and cutting a release. It ends with notes on how the COM interop differs from the project it was ported from. If you just want to use `vd`, the [README](../README.md) is the place to start.

## Build from source

You need the .NET 10 SDK (see `global.json`) and Windows 11 24H2 or newer to run the result.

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

CI runs both.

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
  Shell/                IVirtualDesktopShell abstraction + COM implementation
    Interop/            ported COM interfaces, HSTRING marshalling, P/Invoke, UI Automation
extension/              the browser extension (one background.js, a manifest per browser family)
  test/                 node --test against a fake tabs API
tests/Vd.Cli.Tests/     runs the real command tree against in-memory fakes (shell, browsers, Terminal)
skills/organize-desktops/   the Claude skill (see agent-skill.md)
```

## Releasing

`.github/workflows/build.yml` builds, tests and packs every push to `main` and every pull request. To publish, push a version tag:

```powershell
git tag v0.2.0
git push origin v0.2.0
```

The same workflow then:

1. **Stamps the version** into the extension manifests. Browsers only take dotted numbers, and addons.mozilla.org signs each version once, so a prerelease tag gets a unique number just below its release: `v1.2.3-beta.1` stamps `1.2.2.<run number>` (`v1.2.0-…` stamps `1.1.65535.<run>`, `v1.0.0-…` stamps `0.65535.65535.<run>`). Tags must look like `v1.2.3` or `v1.2.3-beta.1`.
2. **Builds and tests**, then signs the Firefox add-on for stable tags, if the `AMO_JWT_ISSUER` / `AMO_JWT_SECRET` secrets exist. Signing comes only after the tests pass, since each version can be signed once. These are free API keys from addons.mozilla.org (Developer Hub > Manage API Keys); the add-on is signed as unlisted, with no public listing. Prereleases are not signed.
3. **Packs**, and pushes to nuget.org via [Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing), so no API key is stored.
4. **Creates a GitHub release** with:
   - the `.nupkg`
   - standalone `vd-<version>-win-x64.zip` and `vd-<version>-win-arm64.zip`
   - `vd-tabs-chromium.zip` and `vd-tabs-firefox.zip`
   - the signed `vd-tabs-firefox.xpi` (stable releases, when signing is configured)

   Tags with a `-` (like `v1.2.3-beta.1`) become GitHub prereleases.

The signed `.xpi` is also bundled inside the tool, so `vd setup` can hand it straight to Firefox.

Publishing relies on a nuget.org Trusted Publishing policy for this repo, workflow `build.yml` and environment `production`, plus a `NUGET_USER` secret holding the nuget.org username. Renaming the workflow file or the environment breaks publishing.

## Porting notes (vs. MScholtes/VirtualDesktop)

The COM interop in `src/Vd.Cli/Shell/Interop` is ported from [MScholtes/VirtualDesktop](https://github.com/MScholtes/VirtualDesktop) (see [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md)). The differences:

- On .NET 5+, `UnmanagedType.HString` and `InterfaceIsIInspectable` are not supported. HSTRINGs are therefore marshalled through `combase.dll`, and `IApplicationView` declares the three IInspectable slots by hand.
- App-id parameters are declared `LPWStr`, matching the native `PCWSTR`. The original passed BSTRs, which happens to work.
- `vd` enumerates windows through the shell's application-view collection, which is what Alt+Tab uses, instead of `EnumDesktopWindows` plus title heuristics.
- Only Windows 11 24H2+ is supported. Older builds have the same interface GUID with a different vtable, so `vd` refuses to run on them instead of calling the wrong slots.
