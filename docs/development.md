# Development

This page is for working on `vd` itself: building and testing it, finding your way around the source, and cutting a release. It ends with notes on how the COM interop differs from the project it was ported from. If you just want to use `vd`, the [README](../README.md) is the place to start.

## Build from source

You need the .NET 10 SDK (see `global.json`). The result runs on Windows 10 1607 / Windows Server 2016 and newer; see [windows-versions.md](windows-versions.md) for what works where.

```powershell
dotnet build
dotnet test
dotnet pack src/Vd.Cli -o artifacts -p:Version=0.2.1-local
dotnet tool install -g VirtualDesktopCli --add-source artifacts --version 0.2.1-local   # or: dotnet tool update -g …, same flags
```

Give the local package a version of its own and ask for exactly that one: `--add-source` adds the folder to nuget.org rather than replacing it, so without `--version` the tool would come from nuget.org whenever it has the same or a higher version (a plain `dotnet pack` builds the csproj `<Version>`, which nuget.org already has once it is released). To go back to the published tool, run `dotnet tool update -g VirtualDesktopCli --version <published version> --allow-downgrade`, or uninstall and install it again.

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

CI runs both. `.github/workflows/windows-smoke.yml` also runs `tests/smoke/windows-smoke.ps1` on hosted Windows runners (`windows-2025`, `windows-2022`, `windows-11-arm`): a live test that creates, switches and removes real desktops. That matrix is a status check for pull requests and `main`; it does not gate publishing. What gates publishing is the `smoke` job in `build.yml`, which runs the same script on `windows-2025` only. So a failure that shows only on `windows-2022` or `windows-11-arm` does not stop a release; check the matrix before you tag. The script changes desktops and windows, so run it yourself only on a throwaway VM.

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
packaging/              release notes from CHANGELOG.md; Scoop and winget manifest templates and their generator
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
- for each stable tag, the patch after it: with `<Version>0.2.0</Version>` and the tag `v0.2.0` already out, `main` builds are `0.2.1-ci.N`,
- for each prerelease tag whose label sorts below `ci` (`alpha`, `beta`, a number), its version without the label: after `v0.3.0-beta.1`, `main` builds are `0.3.0-ci.N`, which sorts above that beta,
- for each prerelease tag whose label sorts at or above `ci` (`rc`, `preview`), the patch after it: after `v0.3.0-rc.1`, `main` builds are `0.3.1-ci.N`, because `0.3.0-ci.N` would sort below the rc.

Tags on every branch count, not only those merged into `main`: nuget.org sorts all versions of the package together, so a `main` build must never sort below a release or prerelease that is already out, wherever it was tagged (a `v0.2.1` hotfix tagged on a side branch makes `main` builds `0.2.2-ci.N`). The run number only ever grows, so each build sorts above the one before. Every prerelease sorts below its stable release, so `dotnet tool update` without `--prerelease` keeps users on stable versions.

| Tags (csproj `0.2.0`) | `main` builds |
| --- | --- |
| `v0.1.0`, `v0.2.0-beta.1` | `0.2.0-ci.N` |
| … and `v0.2.0` | `0.2.1-ci.N` |
| … and `v0.3.0-rc.1` | `0.3.1-ci.N` |
| `v0.1.0`, `v0.2.0-beta.1`, `v0.2.0`, and `v0.2.1` on a side branch | `0.2.2-ci.N` |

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

Two rules for tags:

- **Tag only commits on `main` that contain the current `build.yml`.** A tag runs the workflow file of the commit it points to, so tagging an older commit releases with the old pipeline (older version rules, older checks).
- **Never move or re-push a published tag.** nuget.org never replaces a version, so for a tag whose version is already there, the publish job fails with a message saying so instead of skipping it (only `main` builds skip duplicates). Fix forward: tag the next version. If only the GitHub release failed (say, an asset upload), use *Re-run failed jobs*: when the release already exists, the release job uploads the assets again with `gh release upload --clobber` instead of failing on `gh release create`.

For tags and `main` builds, the workflow:

1. **Stamps the version** into the extension manifests. Browsers only take dotted numbers, and addons.mozilla.org signs each version once, so a prerelease (a beta tag or a `main` build) gets a unique number just below its release: `v1.2.3-beta.1` and `1.2.3-ci.N` stamp `1.2.2.<run number>` (`1.2.0-…` stamps `1.1.65535.<run>`, `1.0.0-…` stamps `0.65535.65535.<run>`). Tags must look like `v1.2.3` or `v1.2.3-beta.1`.
2. **Builds and tests**, and runs the live smoke test (`tests/smoke/windows-smoke.ps1`) on a `windows-2025` runner; nothing is published unless it passes. The other images of `windows-smoke.yml` are not part of this gate (see [Tests](#tests)). Then it signs the Firefox add-on for stable tags, if the `AMO_JWT_ISSUER` / `AMO_JWT_SECRET` secrets exist. Signing comes only after the tests pass, since each version can be signed once. These are free API keys from addons.mozilla.org (Developer Hub > Manage API Keys); the add-on is signed as unlisted, with no public listing. Prereleases and `main` builds are not signed.
3. **Packs**, and pushes to nuget.org via [Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing), so no API key is stored. Only one publish per branch or tag runs at a time, and a running one is never cancelled (see above for what happens to waiting ones).
4. **Creates a GitHub release** (tags only) with:
   - the `.nupkg`
   - standalone `vd-<version>-win-x64.zip` and `vd-<version>-win-arm64.zip` (`vd.exe` signed, when [code signing](#code-signing) is configured)
   - `vd-tabs-chromium.zip` and `vd-tabs-firefox.zip`
   - the signed `vd-tabs-firefox.xpi` (stable releases, when signing is configured)
   - `vd.json`, the [Scoop](#scoop) manifest, and `winget-manifests-<version>.zip`, the [winget](#winget) manifests
   - `SHA256SUMS.txt`, the SHA-256 of every asset

   Tags with a `-` (like `v1.2.3-beta.1`) become GitHub prereleases. The release text is the `## <version>` section of `CHANGELOG.md` (so write it before tagging), followed by install notes. A tag without such a section, like most betas, gets GitHub's generated notes instead. To preview the text: `./packaging/Get-ChangelogSection.ps1 -Version 0.2.0`.
5. **Submits to winget** (stable tags, when `WINGET_TOKEN` is set; see [winget](#winget)).

### Package managers and signing

All of these are optional. Each one checks for its secrets first and is skipped, with a notice in the run, when they are missing. None of them run for pull requests, so pull requests never see the secrets. Secrets and variables live under Settings > Secrets and variables > Actions.

#### Scoop

Needs nothing. The release job fills `packaging/scoop/vd.json` (a template) with the version and the hashes of the two zips, and attaches it to the release, so users install with:

```powershell
scoop install https://github.com/JKamsker/VirtualDesktopCli/releases/latest/download/vd.json
```

Scoop remembers that URL, so `scoop update vd` picks up the next stable release. The manifest also has `checkver` and `autoupdate` (hashes from `SHA256SUMS.txt`), in case it is ever added to a bucket. To build the manifests from local zips: `./packaging/New-PackageManifests.ps1 -Version 0.2.0 -ZipDir artifacts -OutDir manifests`.

#### winget

The release job fills the templates in `packaging/winget/` (package `JKamsker.VirtualDesktopCli`, schema 1.10, a zip with a portable `vd.exe` and the command alias `vd`, x64 and arm64) and attaches them as `winget-manifests-<version>.zip`. Check them locally with `winget validate --manifest <folder>`.

To submit stable releases to winget automatically:

1. Create a **classic** personal access token with the `public_repo` scope (wingetcreate doesn't accept fine-grained tokens). The account it belongs to gets a fork of `microsoft/winget-pkgs`.
2. Add it as the repository secret `WINGET_TOKEN`.

From then on, the `winget` job of every stable tag runs `wingetcreate submit` (a pinned version, checked by its hash), which opens a pull request in [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs). Microsoft's validation bots and moderators review it; the first submission of the package takes the longest. Once merged, `winget install JKamsker.VirtualDesktopCli` works. Prereleases are never submitted. To submit a release that is already out, download its manifests zip and run `wingetcreate submit <folder>` yourself.

#### Code signing

The standalone `vd.exe` of a tag can be signed with [Azure Artifact Signing](https://learn.microsoft.com/azure/artifact-signing/) (formerly Trusted Signing) before it is zipped. The `.nupkg` and `main` builds are not signed. You need a signing account with a certificate profile, and an app registration (service principal) with the *Artifact Signing Certificate Profile Signer* role on that profile. Then add:

| Name | Kind | Value |
| --- | --- | --- |
| `AZURE_TENANT_ID` | secret | the tenant (directory) id |
| `AZURE_CLIENT_ID` | secret | the app registration's client id |
| `AZURE_CLIENT_SECRET` | secret | a client secret of the app registration |
| `AZURE_SIGNING_ENDPOINT` | variable | the account's region endpoint, e.g. `https://weu.codesigning.azure.net/` |
| `AZURE_SIGNING_ACCOUNT` | variable | the signing account name |
| `AZURE_SIGNING_CERT_PROFILE` | variable | the certificate profile name |

With all six, tags sign both `vd.exe` files and check the signatures; with some missing, the run warns and stays unsigned. Once configured, a failed signature fails the build, so nothing is published. The workflow uses a client secret rather than OIDC: OIDC would need `id-token: write` on the build job, which also builds pull requests.

#### Skill sync

`.github/workflows/skill-sync.yml` keeps the [organize-desktops](agent-skill.md) copy in [JKamsker/Skills](https://github.com/JKamsker/Skills) up to date. When a push to `main` changes `skills/organize-desktops/SKILL.md` or `skills/organize-desktops/scripts/`, it copies both to `plugins/organize-desktops/skills/organize-desktops/` there, bumps the plugin's patch version in `plugins/organize-desktops/.claude-plugin/plugin.json` and in the organize-desktops entry of `.claude-plugin/marketplace.json`, and opens a pull request from the branch `skill-sync/<commit>`, linking the source commit. If the files are already identical it stops with a notice. Older open skill-sync pull requests are closed, since the newest one carries the whole skill; only those this workflow opened (a branch of JKamsker/Skills itself, authored by the token's account), never one from a fork. It can also be started by hand (Actions > Skill sync > Run workflow).

It needs the secret `SKILLS_SYNC_TOKEN`: a fine-grained personal access token for JKamsker/Skills only, with *Contents: Read and write* and *Pull requests: Read and write*. Without it the workflow only leaves a notice.

The signed `.xpi` is also bundled inside the tool, so `vd setup` can hand it straight to Firefox, and the add-on stays installed. Without the `AMO_JWT_ISSUER` / `AMO_JWT_SECRET` secrets a stable release has no signed `.xpi`, and `vd setup firefox` falls back to a temporary add-on that Firefox removes on every restart. This repository has no such secrets yet, so to ship a permanent Firefox add-on, a maintainer adds them (Settings > Secrets and variables > Actions) before tagging.

Publishing relies on a nuget.org Trusted Publishing policy for this repo, workflow `build.yml` and environment `production`, plus a `NUGET_USER` secret holding the nuget.org username. Renaming the workflow file or the environment breaks publishing. Pull requests never publish and never see these secrets: the publish job only runs for pushes to this repository's `main` and `v*` tags. Two repository settings enforce that beyond the workflow's own `if:`, since anyone who can push a branch could otherwise edit the workflow in that branch:

- **Environment `production`** (Settings > Environments) has a deployment branch and tag policy that allows only the branch `main` and tags matching `v*`. A job from any other ref that names the environment is refused before it starts, so it never gets the environment's secrets or the OIDC token that nuget.org Trusted Publishing trusts. Keep `NUGET_USER` as an environment secret there.
- **A tag ruleset** (Settings > Rules > Rulesets) targets `v*` tags and blocks updating and deleting them (with tag creation restricted to maintainers). A published version can therefore never be moved to another commit; tag the fix as the next version instead.

If you fork or rename the repository, set both up again before tagging.

## Porting notes (vs. MScholtes/VirtualDesktop)

The COM interop in `src/Vd.Cli/Shell/Interop` is ported from [MScholtes/VirtualDesktop](https://github.com/MScholtes/VirtualDesktop) (see [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md)). The differences:

- On .NET 5+, `UnmanagedType.HString` and `InterfaceIsIInspectable` are not supported. HSTRINGs are therefore marshalled through `combase.dll`, and `IApplicationView` declares the three IInspectable slots by hand.
- App-id parameters are declared `LPWStr`, matching the native `PCWSTR`. The original passed BSTRs, which happens to work.
- `vd` enumerates windows through the shell's application-view collection, which is what Alt+Tab uses, instead of `EnumDesktopWindows` plus title heuristics. The exception is variant A (Windows 10 1607 to 1709, Server 2016), whose view layout is unverified: there `vd` uses `EnumWindows` and the documented `IVirtualDesktopManager`, and never calls a view method (see [windows-versions.md](windows-versions.md#what-ci-covers)).
- Upstream ships one executable per Windows release. `vd` carries every layout (`Shell/Interop/Variants/`) and picks one at startup from the build number and update revision, then confirms it by asking explorer for the interfaces. Some releases changed the vtable without changing the GUID, so the build number decides between those. See [windows-versions.md](windows-versions.md).
- Parameters that take an `IApplicationView` are raw interface pointers, because the view GUID changed in 1803 and 1809 while the interfaces that take views did not.
