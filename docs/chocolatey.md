# Shipping BetterClipboard through Chocolatey

Researched and built on 2026-10-01; reviewed for submission on 2026-10-03. The package lives in
[`packaging/chocolatey`](../packaging/chocolatey). The release workflow builds, tests and pushes it for every stable
version, and the *Chocolatey package* workflow does the same on request for a version already released. Nothing is
published yet: that needs the community.chocolatey.org account and its API key as a GitHub secret
([section 5](#5-publishing)).

> **Never push `betterclipboard.0.2.5.nupkg`, the package attached to the v0.2.5 release.** Its install script runs
> `New-Item -Force` on `HKCU\…\Run`, which empties the key: every other app's "start with Windows" entry is lost
> ([section 5.1](#51-the-package-attached-to-v025)). The first package to push is a package-only fix of 0.2.5 built from
> `main`, or the next stable release.

This page covers:
- what the Chocolatey Community Repository (`choco install <id>` without `--source`) requires, and what Chocolatey
  itself suggests;
- how Chocolatey behaves where the package depends on it;
- the package as built, how it was verified, and the steps that remain.

**Legend.**
- **[verified]**: observed on this PC (Windows 11 26200, Chocolatey CLI 2.3.0) with
  [`tools/probes/probe_chocolatey.ps1`](../tools/probes/probe_chocolatey.ps1) or with the real package
  ([section 7](#7-verification)), or read from the live feed's API.
- **[source]**: read in Chocolatey's code at tag 2.7.4, the latest release (2026-08-19). The helpers and the shim
  code read here match the 2.3.0 installed on this PC.
- **[docs]**: docs.chocolatey.org (repo `chocolatey/docs`, master of 2026-09-28) or a Chocolatey team statement.

## TL;DR

- **Chocolatey suggests embedding the software** when its license allows, and ours does (MIT, our own code).
  "Chocolatey works best when the packages contain the software it is managing and doesn't require downloads";
  embedding "makes for the most reliable and deterministic packages".
- **Both architectures are embedded** as LZMA2 `.7z` archives: 82 MiB in all for 0.2.4, against 138.5 MiB as zips,
  under the documented 150 MB limit. The archives are GitHub release assets too, listed in `SHA256SUMS.txt`, so
  moderators can check what the package carries against official files.
- **What the package does:**
  - installs into `%ChocolateyInstall%\lib\betterclipboard\tools\app`;
  - puts `bclip` and `BetterClipboard` on the PATH;
  - adds the Start menu shortcut and "Start with Windows" for the installing user, or, when SYSTEM or another account
    installs it (or with `/AllUsersStartup`), "Start with Windows" for every user of the PC, which each user can turn
    off for themselves (since 2026-10-18);
  - starts the app unelevated, closes it before upgrades and uninstalls, and restarts it after an upgrade;
  - on uninstall, gives back Win+V and every other Win+letter shortcut BetterClipboard opens with that was released
    from Explorer, and keeps the history.

  It never takes over or removes the shortcut, startup entry or Win+V release of an `install.ps1` copy, and
  `install.ps1` now treats a Chocolatey copy the same way. Unlike `install.ps1`, it does not take Win+V over from
  Explorer at install (section 4.2): the app's keyboard hook answers Win+V anyway.
- **Tested:**
  - locally: the real package with the 0.2.4 payload, installed, upgraded with the app running, and uninstalled in a
    private Chocolatey root (28 of 28 checks);
  - in CI on every push, and in the release job before each push: a real install, upgrade and uninstall on GitHub's
    disposable runner. First run 2026-10-02 (CI run 37007600619, commit `543d2fd`): 22 of 22 checks;
  - on a disposable Windows 11 25H2 VM with Chocolatey 2.7.4 (2026-10-03), the package-only fix `0.2.5.20261003`:
    the same test, now 28 checks, all passed; installs as SYSTEM and by a second administrator on the signed-in user's
    desktop; and the original v0.2.5 package, which fails the new "other startup entries kept" check (section 7);
  - on another such VM (2026-10-18), with "Start with Windows" for every user: 32 of 32 plain and 32 of 32 with
    `/AllUsersStartup`, and an install as SYSTEM whose entry started the app at the next sign-in (section 7). CI runs
    the test twice since then, once with `-AllUsersStartup`.
- **To publish:**
  1. create the account;
  2. add the `CHOCOLATEY_API_KEY` secret;
  3. run the *Chocolatey package* workflow for version 0.2.5, or tag the next stable release;
  4. answer the first review, asking for a verifier exemption (the text is in section 5).

  Chocolatey's verifier runs Windows Server 2019 (build 17763), below our minimum of 19041; Windows Terminal and
  PowerToys are exempted for the same reason. Every version is reviewed by a human until a moderator marks the
  package *trusted*.

## 1. The Community Repository and its gates **[docs]**

Every version passes these automated checks, then a human moderator. A trusted package skips only the human.

| Gate | What it does | What it means for us |
|---|---|---|
| Validator | Static rules CPMR0001-0076 on the nuspec, the scripts and the files (section 2). | Requirements must be fixed; guidelines, suggestions and notes may be argued. |
| Verifier | A clean **Windows Server 2019** VM (updates to 2024-05-28, .NET 4.8, WSL). It runs `choco install --x86`, then upgrade, then rolls back and runs install and uninstall. Each step has 20 minutes; exit codes 0, 1605, 1614, 1641 and 3010 pass. It re-tests every package every two weeks. | Our install refuses builds before 19041 (section 3.5), so this fails by design. Ask for an exemption. Our own CI test stands in for it. |
| Scanner | VirusTotal (50-60 engines) on the package and on anything it downloads at install time. | The embedded archives are scanned; a false positive holds the version. |
| Moderator | Checks what automation can't: distribution rights, embedded binaries against official checksums, silent install, nothing malicious, no `choco` calls inside scripts. | `legal/VERIFICATION.txt` lists each archive's release URL and SHA-256. |
| Cleaner | Sends a reminder after 20 days in "Waiting for maintainer"; rejects 15 days later. | Answer review comments within 35 days. |

- **Flow:** submit → *Pending* (automated checks start after about 30 minutes) → *Ready* or *Waiting* → reviewer
  → *Approved*. A fix is resubmitted as the **same** version while under review. A package-only fix to an
  approved version takes the date notation in the fourth segment: `0.2.4.20261001`.
- **Trusted:** "a package will only be switched to trusted after a few versions have been approved by moderators
  without any changes being required". The switch is manual, also for software authors. Trusted versions are
  still validated, verified and scanned.
- **Limits:**
  - **Package size.** Rule CPMR0028 documents "up to 150MB". The server's own limit is 200 MB ("413 Request too
    large"; Chocolatey team in [org discussion #163](https://github.com/orgs/chocolatey/discussions/163); raising
    it is still open as [chocolatey/home#82](https://github.com/chocolatey/home/issues/82)). The build refuses
    anything over the documented 150 MB.
  - **No SemVer 2.0.0 versions.** "The Chocolatey Community Repository does not support SemVer 2.0.0 at this time",
    so `-rc.1` tags are left out. `choco pack` 2.3.0 accepts `9.9.4-rc.1` [verified]; the repository does not.
  - **Version normalization** in 2.x: `0.2.4` stays `0.2.4`. The docs advise scripts not to read
    `$env:ChocolateyPackageVersion` for their logic, and ours don't.
- **ID:** `betterclipboard` has no versions on the feed (checked 2026-10-01 and again 2026-10-03). The same query
  returns 40 for `ditto` [verified]. Ditto (vendor-maintained) and CopyQ are the clipboard managers already there.

## 2. Validator rules that apply to us **[docs; thresholds from the archived validator source]**

The validator's source ([chocolatey/package-validator](https://github.com/chocolatey/package-validator)) was
archived in 2021. Thresholds marked "2021" come from it and may have changed since.

**Checked against the built package (2026-10-03).** The matching logic of all 78 archived rules was read, and every
rule that inspects the scripts, the files or the nuspec was applied to `betterclipboard.0.2.5.20261003.nupkg`. No
Requirement fires. What fires: the Notes for binaries and for owners equal to authors (both expected), and the
Guidelines for scripts over 100 lines and, if `helpers.ps1` counts, a fourth automation script. Two facts from the
source:
- Which scripts count: only `chocolateyinstall.ps1`, `chocolateybeforemodify.ps1` and `chocolateyuninstall.ps1`
  (`Utility.get_chocolatey_automation_scripts`). It means to add the scripts they reference, such as `helpers.ps1`,
  but adds them under the referencing script's key, which throws and skips them. Today's closed validator may count
  `helpers.ps1`; it has none of the flagged texts either.
- Text rules lower-case the script and search it, comments included; CPMR0010 alone works on PowerShell tokens.

| Rule | Level | Asks for | The package |
|---|---|---|---|
| CPMR0009 | Requirement | `projectUrl` | `https://github.com/Nucs/BetterClipboard` |
| CPMR0002, 0032, 0026, 0030 | Requirement | A description of 30-4000 characters; Markdown headings need a space after `#` | 2,374 characters as an XML reader sees them (2026-10-03), `## ` headings. |
| CPMR0001, 0020 | Requirement | A copyright of 4+ characters; no e-mail address in `authors` or `copyright` | `Copyright (c) 2026 Eli Belash` (as in `LICENSE`). |
| CPMR0007, 0039 | Requirement, guideline | `licenseUrl`; `requireLicenseAcceptance` false unless there is a license URL | MIT `LICENSE` at the release tag, acceptance false. |
| CPMR0014, 0023, 0048 | Requirement, guideline | Tags present, space-separated, without "chocolatey" | `clipboard clipboard-manager clipboard-history win-v productivity foss` |
| CPMR0019, 0022 | Requirement | No template placeholders in the nuspec; template comments removed (2021: the text `# main helper`) | The build fills every placeholder, refuses a leftover, and strips the template's comments. |
| CPMR0005, 0006, 0060 | Requirement, note | With binaries inside the package: `LICENSE.txt` and `VERIFICATION.txt` (vendors too) | `legal/LICENSE.txt` (from `LICENSE`) and `legal/VERIFICATION.txt` (URLs + SHA-256 of both archives). |
| CPMR0027, 0073, 0055 | Requirement, guideline | Checksums on every download; no custom downloaders | The package downloads nothing. |
| CPMR0010, 0011, 0012, 0016, 0072 | Requirement | No `choco` commands, no import of Chocolatey's module, no internal or private variables (`chocolateyPackageFolder`, …), no `$env:chocolateyInstallArguments` | None used; `$MyInvocation` gives the script's folder, and the shared names are all `BetterClipboard*`. CPMR0010 looks for `choco`, `cinst` or `chocolatey` as PowerShell *command tokens* (2021 source, `ScriptsDoNotContainChocoCommandsRequirement`), so the help comments' `choco install betterclipboard --params …` is not flagged. |
| CPMR0003, 0015 | Requirement | Scripts named `chocolateyInstall.ps1` / `chocolateyUninstall.ps1` | Named as `choco new` names them (`chocolateyinstall.ps1`, `chocolateybeforemodify.ps1`, `chocolateyuninstall.ps1`). |
| CPMR0076 + moderation | Requirement | `iconUrl` through a CDN, not `raw.githubusercontent.com`; hosted where the maintainer has control; PNG preferred, 128 px or more | jsDelivr, pinned to the release tag: `.../BetterClipboard@v<version>/src/BetterClipboard.App/Assets/AppIcon.png` (256 px). It answered 200 for `v0.2.3` [verified]. |
| CPMR0040, 0047, 0049, 0042, 0057 | Guideline, suggestion | `packageSourceUrl`, `summary`, `title`, `releaseNotes`, `docsUrl` / `bugTrackerUrl` / `projectSourceUrl` | All set. |
| CPMR0041, 0050 | Guideline | `projectSourceUrl` not equal to `projectUrl`; title not equal to the ID (2021: exact, case-sensitive comparisons) | `.../tree/main/src`; title `BetterClipboard`. |
| CPMR0037 | Guideline | A script that calls a helper with no automatic undo (`Install-ChocolateyShortcut`) also ships an uninstall script | It does. |
| CPMR0046 | Guideline | Any literal `Start-Process`, even in a comment (2021) | None: the app is started through `explorer.exe` and a temporary shortcut. (The 2021 code lower-cases the script and then searches for `Start-Process` with capitals, so it never fired; today's may.) |
| CPMR0018 | Requirement | The install script must not name `chocolateyUninstall.ps1` | It does not. Only `helpers.ps1` names it, in its help text, and the rule reads only the install script. (The 2021 code compares the file *extension* with `chocolateyinstall.ps1`, so it never fired.) |
| CPMR0063, 0064 | Note | `WScript` / `.CreateShortcut` | None: `Install-ChocolateyShortcut` writes shortcuts, `Shell.Application` reads them. |
| CPMR0043, 0051 | Guideline | Scripts under 100 lines; at most 3 automation scripts (2021) | Flagged, and fine to argue: the install script (153 lines) and the uninstall script (105) are longer because every step is documented, and `helpers.ps1` (477) is a fourth file shared by the three. |
| CPMR0068 | Note | Flags `owners` = `authors` | Expected for a vendor package. |
| CPMR0008 | Requirement | No Program Files in IDs ending `.portable` (2021) | Not our ID, and the package stays in `lib`, as moderators expect of a portable package. |

Moderators also list "anything that would not work with PowerShell v2" as a requirement. The scripts use plain
syntax: `New-Object` instead of `::new()`, no ternary, no `??`. Three exceptions, all PowerShell 3+:
`Get-CimInstance` and `Invoke-CimMethod` find the session's desktop user, and `ConvertFrom-Json` reads the app's
shortcuts from its `settings.json`. Chocolatey runs the scripts in Windows PowerShell 5.1, and every Windows the app
supports has it (the install script refuses anything older than Windows 10 2004).

## 3. How Chocolatey behaves: what the package designs around

### 3.1 Shims **[source + verified]**

- **What gets shimmed:** `ShimGenerationService.Install` shims every `*.exe` under the package folder,
  recursively, into `%ChocolateyInstall%\bin` (on the machine PATH). It skips a file with `<exe>.ignore` next to it
  and makes a GUI shim (which does not wait) for `<exe>.gui`.
- **No GUI detection:** "Chocolatey will automatically detect GUI applications" in the docs is not implemented
  (`//todo: #2586 v2 be able to determine gui automatically` in the code).
- **Our payload** holds four executables: `BetterClipboard.exe`, `bclip.exe`, `createdump.exe` (the .NET
  runtime's crash dumper, part of every self-contained publish) and `RestartAgent.exe` (Windows App SDK)
  [verified, 0.2.4, 475 files, 177.8 MiB unpacked].
- **Without marker files**, `createdump` and `RestartAgent` land on every user's PATH. A shim takes its exe's name,
  so another package shipping a `createdump.exe` overwrites or deletes ours.
- **The package:**
  - `BetterClipboard.exe.gui` (so `betterclipboard --show-flyout` works from any terminal);
  - `.ignore` for every other exe except `bclip.exe`, which gets a normal console shim, so `bclip` is on the PATH
    without `-AddToPath`.

  Verified with the real package: exactly `bclip.exe` and `BetterClipboard.exe` in `bin`, and `bclip --version`
  through its shim prints `bclip 0.2.4`.
- **Paths stay real:** a shim starts the real exe as a child process. `bclip` finds `BetterClipboard.exe` in its own
  folder for auto-start, and the app's "Start with Windows" records `Environment.ProcessPath`, the real `lib` path.

### 3.2 ARM64 is "32-bit" to Chocolatey **[source + verified]**

- **The rule:** `Get-OSArchitectureWidth` returns 32 whenever `PROCESSOR_ARCHITECTURE` or
  `PROCESSOR_ARCHITEW6432` is `ARM64`. A 2019 comment in the code explains it: Microsoft had "no current plans to
  ship 64-bit emulation for ARM64". The rule is unchanged in 2.7.4.
- **Who follows it:** `Get-ChocolateyWebFile` (behind `Install-ChocolateyZipPackage -Url/-Url64bit`) and
  `Get-ChocolateyUnzip` (`-FileFullPath/-FileFullPath64`) pick their 32- or 64-bit input with that width, or with
  `--x86`.
- **Given only a 64-bit input**, an ARM64 PC fails with "This package does not support 32 bit architecture."
  The probe saw exactly that (scenario F). The PowerToys package passes only `url64`, though PowerToys ships an
  ARM64 build.
- **Given only the 32-bit-slot input** (`-File`/`-FileFullPath`, or `-Url` + `-Checksum`), the helpers use it on
  x64, on ARM64 (scenario G) and under `--x86` (scenario H, `ChocolateyForceX86='true'`).
- **The package:**
  - It asks the OS itself, like `install.ps1`: `[System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture`,
    which is right even in an emulated x64 process. `PROCESSOR_ARCHITEW6432`/`PROCESSOR_ARCHITECTURE` are the
    fallback.
  - It hands that architecture's archive to `Get-ChocolateyUnzip -FileFullPath`, the helper Chocolatey's docs name
    for embedded files.
  - `--x86` gets a warning, and the 64-bit build is installed.

### 3.3 Upgrades, uninstalls and a running app **[verified, Chocolatey's debug log]**

**What `choco upgrade` does:**
1. Runs the **installed** version's `chocolateyBeforeModify.ps1`, which sees the *old* version in
   `ChocolateyPackageVersion`.
2. Moves `lib\<id>` to `lib-bkp\<id>\<old version>`.
3. Copies every file back.
4. Deletes each file whose checksum still matches the snapshot taken after the old install
   (`.chocolatey\<id>.<version>\.files`). The extracted app is included, so files a new release drops leave
   nothing behind (probe: `only-9.9.1.txt` gone after the upgrade).
5. Unpacks the new package and runs its install script. `ChocolateyPreviousPackageVersion` is set there [docs].
6. Deletes `lib-bkp\<id>`.

**Files written after install:**
- A file that before-modify writes into the package folder is not in the snapshot, so step 4 keeps it and the new
  install script finds it (probe: "marker found (from 9.9.1)"). The package hands over "the app was running"
  this way: `tools\upgrade-state.txt`; and since 2026-12-07 the users whose copy it closed elsewhere:
  `tools\upgrade-relaunch.txt` (section 4.2).
- Uninstall also runs before-modify first, and then deletes only the snapshot's files. Such a file stays, and
  with it `lib\<id>`, while Chocolatey reports "successfully uninstalled". A later fresh install would then find
  the old file. The uninstall script deletes it; verified with the real package, whose folder was gone after
  the uninstall.

**When the app is still running:**
- A running exe can be moved but not deleted. The move succeeds, the new version installs, and only step 6 fails:
  "Access to the path 'BetterClipboard.exe' is denied" as a warning, with **exit code 0** (scenario B).
- The old binary keeps running from `lib-bkp`, and the next start finds a second instance. The new version
  starts only after the old one exits.
- `lib-bkp` (about 180 MB for us) stays until a later upgrade succeeds cleanly.

**So the package's before-modify closes the app** (probe scenario D; the real package in section 7):
1. **Graceful first:** `BetterClipboard.exe --exit` signals the session's `Local\` event, and the app saves the
   copies it has queued. It is sent only when the package's copy is the only BetterClipboard in the session,
   because the command reaches whichever instance owns the session.
   - The script runs it as `& $exe --exit | Out-Null`: a GUI program's output piped on makes PowerShell wait for it
     and set `$LASTEXITCODE` [verified 2026-10-03: 2,095 ms for a GUI program that sleeps 2 s, in Windows
     PowerShell 5.1; 2,063 ms in 7]. A plain `& $exe` or `$null = & $exe` returned after 3-164 ms with no exit code.
   - On the VM of 2026-10-03, the upgrade and the uninstall both closed the app this way ("Closing BetterClipboard"
     in Chocolatey's log, no forced stop).
2. Waits up to 15 s, then **force-stops** what is left (with another copy running in the session, at once).

What `--exit` cannot reach, and only a forced stop as administrator can:
- another user in the same session (over-the-shoulder elevation), whom the event's DACL refuses;
- other sessions.

A copy the script cannot close is reported, never fatal. Every user whose copy it closed that way is written to
`upgrade-relaunch.txt`, and the new install script starts BetterClipboard again for them (since 2026-12-07, section 4.2:
until then an upgrade run as SYSTEM left them without it until they signed in again).

**Exit codes** [source, `chocolateyScriptRunner.ps1`]: Chocolatey fails a script when PowerShell's `$?` is false
after it, i.e. when its last statement failed, or when `$env:ChocolateyExitCode` is set. `$LASTEXITCODE` is only
logged. `explorer.exe` exits with 1 even when it worked, so the scripts reset `$LASTEXITCODE` after native calls
and never end on one.

### 3.4 Who "the user" is during an install **[docs + verified]**

- **Install location:** a portable package installs machine-wide into `%ChocolateyInstall%\lib`, and moderators
  reject one that writes Program Files. Chocolatey also supports **non-admin** installs, where its root sits in
  the user's profile. The probe and the real-package test ran entirely non-elevated.
- **Our app is per user:** the history is in `%LOCALAPPDATA%\BetterClipboard`, and "Start with Windows" is
  `HKCU\…\Run`.
- **Same user (the common case):** an administrator elevates through the UAC consent prompt. HKCU, `LOCALAPPDATA`
  and the Start menu are the user's own.
- **Over-the-shoulder elevation:** a standard user types an admin's credentials. HKCU and `LOCALAPPDATA` are the
  **admin's**, and the docs call this out explicitly.
- **SYSTEM** (Intune, RMM, Ansible): HKCU is SYSTEM's, and no Explorer of that user exists.
- **The package tells these apart** by the owner of the session's `explorer.exe`:
  - the shortcut goes to every user's Start menu when elevated, else to the user's own;
  - the Run value is the desktop user's own when they install; as SYSTEM, as someone other than the desktop's user,
    or with `/AllUsersStartup`, it is the value for every user (`HKLM`, with `--all-users-startup`; since 2026-10-18,
    on the owner's request "Support user way or machine way if not the user is installing"). Without a desktop at all
    (a remote shell as a regular account) nothing tells whether the account is the one who uses the PC, so it stays
    the account's own, as before;
  - the app is started only when the installing account owns the desktop.

  Verified on the VM of 2026-10-03 (section 7) for all three: the desktop user; SYSTEM through a scheduled task; and
  a second administrator started with `Start-Process -Credential` in the desktop user's session. The last two wrote
  no Run value in any account's HKCU, started nothing, restarted no Explorer, and said so in Chocolatey's log ("Start
  it from the Start menu."). Since 2026-10-18 they write the value for every user instead (verified as SYSTEM on the
  VM of that day, section 7).

### 3.5 The verifier's Windows is older than ours **[verified]**

- **The gap:** `BetterClipboard.App.csproj` sets `SupportedOSPlatformVersion` 10.0.19041.0 (Windows 10 2004).
- **What Chocolatey asks:** "check the version of Windows and throw an error if it is not a supported version.
  Under no circumstances should you bypass with a warning". The install script does.
- **The consequence:** the verifier's Server 2019 (17763) fails our install by design.
- **The precedent:** the feed's `PackageTestResultStatus` reads **Exempted** for `microsoft-windows-terminal` and
  `powertoys`, and Passing for `ditto` and `copyq` (2026-10-01).

### 3.6 Embed or download: what Chocolatey suggests **[docs + verified sizes]**

Chocolatey's own words, everywhere it addresses the choice:
- "Chocolatey works best when the packages contain the software it is managing and doesn't require downloads.
  However most software in the Windows world requires redistribution rights…" (`Install-ChocolateyZipPackage`
  notes).
- "This makes for the most reliable and deterministic packages, but ensure you have the legal right to distribute
  the software first" (Create Packages, *Including the Software Installer in the Package*).
- "Option 2 - Embed if Software Vendor's License Allows (Recommended)" (rule CPMR0028).
- Downloads exist because of distribution rights: "many of the packages contained on the community repository
  must download actual software from official distribution points, thus creating a dependency on those internet
  locations not changing" (Community Packages Disclaimer).

We are the vendor and the license is MIT, so the package embeds. The only obstacle was size:

| 0.2.4 | x64 | arm64 | Both |
|---|---|---|---|
| Release zip (Deflate) | 70.5 MiB | 68.0 MiB | 138.5 MiB |
| 7-Zip LZMA2, solid, `-mx=9` | **43.0 MiB** | **39.0 MiB** | **82.0 MiB** |
| One solid archive of both | | | 80.3 MiB |

- Only 74 of 475 files (43.6 MiB) are identical across the architectures: the framework assemblies are compiled
  ahead of time per architecture. So one shared archive saves just 1.7 MiB, and the package keeps one archive per
  architecture, which a user extracts in 1.8 s.
- The package is 82.0 MiB (86.0 MB), 57 % of the documented 150 MB.
- Since 2026-11-15 the app ships precompiled (ReadyToRun, CLAUDE.md §2.53): the archives are 53.4 and 47.0 MiB, and the
  package 100.4 MiB (105.3 MB), 70 % of the documented 150 MB (measured with a 0.2.12 build).
- The archives are also release assets listed in `SHA256SUMS.txt`, so moderators verify them against official
  files, as CPMR0006 asks.
- **Cost:** a user downloads both architectures (82 MiB, against one 70 MiB zip). Chocolatey keeps the `.nupkg`
  in the package folder, about 82 MiB of disk next to the 179 MiB app; the install script deletes the extracted
  copies of the archives.

## 4. The package (built)

### 4.1 Files

| File | Role |
|---|---|
| [`packaging/chocolatey/betterclipboard.nuspec`](../packaging/chocolatey/betterclipboard.nuspec) | Metadata template: `{{PACKAGE_VERSION}}` and `{{RELEASE_TAG}}`, comments for this repository's readers (stripped when packed). Owners and authors: Eli Belash. |
| [`tools/chocolateyinstall.ps1`](../packaging/chocolatey/tools/chocolateyinstall.ps1) | Install and upgrade (section 4.2). |
| [`tools/chocolateybeforemodify.ps1`](../packaging/chocolatey/tools/chocolateybeforemodify.ps1) | Closes the app; writes `upgrade-state.txt` (`running` / `stopped`) and `upgrade-relaunch.txt` (the other users whose copy it closed). |
| [`tools/chocolateyuninstall.ps1`](../packaging/chocolatey/tools/chocolateyuninstall.ps1) | Uninstall (section 4.2). |
| [`tools/helpers.ps1`](../packaging/chocolatey/tools/helpers.ps1) | Shared names and functions: desktop user, other copies (with their owners, through WMI), shortcut and Run targets, starting the app unelevated, the relaunch file, starting the app for another user in their session, restarting Explorer. |
| [`legal/VERIFICATION.txt`](../packaging/chocolatey/legal/VERIFICATION.txt) | Template; the build adds each archive's URL and SHA-256. `legal/LICENSE.txt` is generated from `LICENSE`. |
| [`tools/release/package-chocolatey.ps1`](../tools/release/package-chocolatey.ps1) | The build (section 5). |
| [`tools/release/test-chocolatey.ps1`](../tools/release/test-chocolatey.ps1) | The end-to-end test for disposable machines (section 7). |
| [`.github/workflows/chocolatey.yml`](../.github/workflows/chocolatey.yml) | *Chocolatey package*, run by hand: a package-only fix for a version already released (section 5). |

### 4.2 What the scripts do

**Install** (fresh install and upgrade):
1. Throws below Windows build 19041.
2. Picks the archive by OS architecture (section 3.2) and extracts it to `tools\app` with `Get-ChocolateyUnzip`.
   Then deletes both archives from `tools` and `install.ps1` from `tools\app` (the per-user installer has no job
   here).
3. Writes `BetterClipboard.exe.gui`, and `.ignore` for every other exe but `bclip.exe`.
4. **Fresh install only** (an upgrade keeps the user's choices):
   - the Start menu shortcut, in every user's Start menu when elevated, otherwise the user's own (`/NoShortcut`
     skips it);
   - the "Start with Windows" value, in the app's own format `"<exe>" --background` (`/NoStartup` skips it);
   - instead, when someone other than the signed-in user installs (SYSTEM, another account's credentials on this
     desktop) or `/AllUsersStartup` is given: the value **for every user** (since 2026-10-18), in `HKLM\…\Run`, 64-bit
     view, `"<exe>" --background --all-users-startup`. It needs administrator rights (a warning without them). Each
     user can turn it off for themselves in the app's Settings, and a user's own value takes precedence (the app
     steps aside before its single-instance lock, CLAUDE.md §2.34). Before, such an install wrote nothing and warned.

   Neither is taken over when it already opens another existing copy, such as `install.ps1`'s.
5. **Starts the app again for every other user whose copy before-modify closed** (since 2026-12-07; `/NoLaunch` skips
   it), read from `upgrade-relaunch.txt`: copies in other sessions, and in this one under another account (an upgrade
   run as SYSTEM, by Intune or an RMM agent, or with an administrator's credentials typed in for a standard user).
   - **How:** `Start-BetterClipboardForUser` registers a one-shot scheduled task as that user (`LogonType`
     Interactive: their own token, no password, only while they are signed in; `RunLevel` Limited: their normal
     rights), whose action is `explorer.exe "<shortcut>"`; the shortcut carries `--background` and lies in
     `%ProgramData%\BetterClipboard-start-<id>`, a folder of its own that only administrators and SYSTEM may change
     (a shortcut another user could change would start their program as this user). Task and folder go once the app
     runs for that user, or after 20 s.
   - **One start per user,** in a session the task scheduler picks; none for a user who runs a BetterClipboard again
     already. The file is ignored when it is older than 30 minutes (a cancelled upgrade's leftover).
   - **Before 2026-12-07:** the package wrote no such file, so the first upgrade *from* an older package starts nobody
     else; every upgrade from a package with it does.
6. Starts the app (`/NoLaunch` skips it), through Explorer with a temporary shortcut, so it runs unelevated and
   with arguments:
   - a plain start after a fresh install, which opens Settings like `install.ps1`;
   - `--background` after an upgrade, and only if before-modify closed it.

   Not when the installing account does not own the desktop, and not when another copy already runs in the
   session (a start would only open that copy's window). The log then says whether the app starts at the next
   sign-in: only when this account's "Start with Windows" value or the value for every user starts this copy.
   Before 2026-10-03 it always promised the next sign-in, also after an install as SYSTEM, which then wrote no value.
   When step 5 started it for other users, the log says for how many, and where it starts for everyone else.
7. Warns when `install.ps1`'s copy is installed too.
8. Ends with the shortcuts that open the app, read from its `settings.json` ("While it runs, Win+V opens it"; an
   `install.ps1` copy may have set others, such as Alt+Win+V).

An upgrade is recognized by `upgrade-state.txt`, with `ChocolateyPreviousPackageVersion` as a second signal.

**Before-modify:** closes the app (section 3.3), records whether it was running here (`upgrade-state.txt`), and for
which other users (`upgrade-relaunch.txt`: the time on its first line, then one SID per line).

**Uninstall** (after before-modify):
1. Deletes `upgrade-state.txt` and `upgrade-relaunch.txt`, which would otherwise keep the package folder alive (an
   uninstall starts nobody again).
2. Removes the shortcut, from both Start menus, and the Run value, only where they point into the package. While
   `install.ps1`'s copy stays installed, the Run value is handed to that copy instead (since 2026-10-03): both copies
   share one history, one settings file and this one value, so the user's choice to start with Windows carries over.
   Before, the copy that stayed no longer started at sign-in. The value for every user goes the same way (since
   2026-10-18): removed when it points into the package, or handed to `install.ps1`'s copy for every user
   (`-AllUsers`, found by the PC's Installed-apps entry) while that one stays; a failure without administrator rights
   is a warning.
3. **Shortcuts released from Explorer** (`DisabledHotkeys`): gives back Win+V and every Win+letter or Win+digit
   shortcut in BetterClipboard's settings (`OpenHotkey`, and `ExtraOpenHotkeys` since 0.2.6) that the value lists,
   then restarts Explorer, like `install.ps1 -Uninstall`: without the app those shortcuts do nothing. Since
   2026-10-03; before, only Win+V.
   - The user's other letters stay, in place.
   - The settings are read from `settings.json` in the data folder of the account running the uninstall, the same
     account whose `DisabledHotkeys` is changed. A file Windows PowerShell 5.1 cannot parse (the app accepts
     comments) leaves only Win+V, and the log says so.
   - The package never records what it released (it releases nothing; Settings and `install.ps1` do), so it has no
     `installer.json` list to add, unlike `install.ps1`.
   - Two exceptions: `/KeepWinVReleased` (an uninstall parameter), and `install.ps1`'s copy remains, which still
     uses them.

   It restarts Explorer only for the desktop's user; otherwise the shortcuts come back at the next sign-in.
4. Keeps `%LOCALAPPDATA%\BetterClipboard`.

**`install.ps1`, the other way round:**
- It warns when a Chocolatey copy exists.
- It leaves a "Start with Windows" value that starts the Chocolatey copy.
- On `-Uninstall`:
  - it keeps a value that starts the Chocolatey copy. One that points into its own folder or at a missing file goes,
    or, while the Chocolatey copy stays installed, is handed to that copy (since 2026-10-03). This is the migration
    the package's install warning recommends ("to keep only this copy, uninstall that one"); before the hand-over it
    left the Chocolatey copy without a startup entry;
  - it keeps Win+V (and any other Win+ shortcut it would give back) released while the Chocolatey copy remains.
- Its own uninstall runs the `install.ps1` that came with the installed release zip (the Installed-apps entry), so
  the hand-over reaches a user with the first release after 2026-10-03; `irm … | iex` runs `main`'s copy at once.

**Not in the package:**
- Taking over Win+V at install, which `install.ps1` does by default since 2026-10-03 (`-NoTakeOverWinV`, `-Hotkey`).
  - Without it, Win+V still opens BetterClipboard: `UseKeyboardHookFallback` is on by default, so the app intercepts
    Win+V with its keyboard hook while it runs. What the takeover adds: Win+V over windows that run as
    administrator, and no hook.
  - With it, every `choco install` (often unattended, often many packages in one run) would restart Explorer and
    close the user's folder windows.
  - The app's *Settings › Shortcut* releases it on request, and the uninstall gives it back either way.
  - To make it the default, the install script would release V for the desktop user before it starts the app, and
    restart Explorer once (the owner's call; not built).
- `-AddToPath`: the shims cover it.
- the Installed-apps entry: `choco uninstall` is the uninstaller.
- `installer.json`: the app never reads it.

## 5. Publishing

**What happens per release** (`.github/workflows/release.yml`, stable tags only):
1. `package.ps1` writes the zips, the `.7z` archives and `SHA256SUMS.txt` for both architectures.
2. `package-chocolatey.ps1`:
   - checks each archive against `SHA256SUMS.txt`;
   - fills the template, writes `legal\`, and saves the scripts as ASCII in UTF-8 with BOM;
   - refuses a leftover placeholder or a SemVer 2 version;
   - runs `choco pack`, and refuses a package over 150 MB.
3. `test-chocolatey.ps1` installs, upgrades (with the app running) and uninstalls that exact `.nupkg` on the
   runner. A failure stops the release before anything is published. The step's summary names the run, the link
   the first review asks for.
4. `gh release create` publishes the zips, the archives, `SHA256SUMS.txt`, `install.ps1` and the `.nupkg`.
5. `choco push` sends the package to `https://push.chocolatey.org/`, after the release exists, because
   `VERIFICATION.txt` points at its assets. Without the `CHOCOLATEY_API_KEY` secret the step only warns, and the
   `.nupkg` stays attached to the release.

CI (`.github/workflows/ci.yml`) runs steps 2 and 3 on every push, with an x64-only package built from its
`0.0.0-ci` smoke test.

**Package-only fixes** (`.github/workflows/chocolatey.yml`, *Actions › Chocolatey package › Run workflow*): a new
package for a version that is already released, without a new app release.
- Inputs: the app version (`0.2.5`); the package version, empty for `<version>.<today as yyyyMMdd, UTC>`,
  Chocolatey's package-fix notation; and whether to push (on by default).
- Steps:
  1. checks the inputs: a stable `x.y.z`, and a package version in Chocolatey's normalized form. They reach the
     scripts through environment variables, read as `[string]` (an empty input may arrive as an absent variable);
  2. reads the release through the REST API, refusing a draft or a prerelease, and notes whether it is immutable;
  3. downloads its `.7z` archives and `SHA256SUMS.txt` (`gh release download --repo`: without `--repo`, gh reads the
     repository from the current folder's git remote), and refuses a release without one archive per architecture
     (releases before v0.2.5 have none);
  4. runs `package-chocolatey.ps1` with the scripts of the branch it runs on, then `test-chocolatey.ps1`;
  5. attaches the `.nupkg` to the release, unless the release is immutable (a warning then), and keeps it as a run
     artifact either way (the repository keeps artifacts 90 days);
  6. pushes it when the secret exists.

  Other packages on the release page are left alone.
- The run's summary names the run, as in step 3 above.
- Locally, the same build is `package-chocolatey.ps1 -Version 1.2.3 -PackageVersion 1.2.3.20261001
  -ArtifactsDirectory <folder with the release's archives and SHA256SUMS.txt>`. Its test needs a disposable machine.

**Once, before the first push:**
1. Create an account on community.chocolatey.org and confirm its e-mail: reviews arrive by mail.
2. On the account page, copy the API key into the repository secret `CHOCOLATEY_API_KEY` (Settings › Secrets and
   variables › Actions).
3. Push the first package. Two ways, both tested on GitHub's runner before they push:
   - *Actions › Chocolatey package › Run workflow* with version `0.2.5`: builds `0.2.5.<date>` from `main`'s scripts
     and the v0.2.5 archives;
   - or tag the next stable release; its release job pushes it.

   **Never** the `betterclipboard.0.2.5.nupkg` attached to the v0.2.5 release (section 5.1).
4. Delete that file from the v0.2.5 release page, which still lists it:
   `gh release delete-asset v0.2.5 betterclipboard.0.2.5.nupkg` (it had 0 downloads on 2026-10-03). Its line in the
   release notes can say "replaced by betterclipboard.0.2.5.<date>.nupkg".
5. When the review opens (usually *Waiting* after the verifier fails), answer on the package page. The link is the run
   that pushed the package (its summary names it):

   > Hello, I am BetterClipboard's author and maintain this package. The verifier fails by design: it runs
   > Windows Server 2019 (build 17763), and BetterClipboard requires Windows 10 version 2004 (build 19041) or later,
   > so the install script refuses older Windows as the package guidelines ask. Could the package be exempted from
   > verification? Before every push, our workflow installs, upgrades (with the app running) and uninstalls the
   > exact .nupkg on GitHub's windows-latest runner: <link to that run>. The embedded archives are assets of the
   > GitHub release, with URLs and SHA-256 checksums in legal/VERIFICATION.txt.
6. Answer every later comment within 35 days, and fix a problem by resubmitting the **same** version.

**A review comment to expect, and its fix.** The moderation checklist asks that a package "install completely silently
by default". Ours asks nothing, but its first start after a fresh install opens BetterClipboard's Settings window (the
welcome, as with `install.ps1`). No rule or guideline forbids that (the docs of 2026-09-28 were searched), and
`/NoLaunch` turns it off. If a moderator still asks for a quieter default, start the app into the tray instead: in
`chocolateyinstall.ps1`, `$arguments = if ($isUpgrade) { '--background' } else { '' }` becomes `'--background'` in
both cases (the user then finds it by Win+V or the tray icon). That keeps decision 3 (start after install) intact.

**After approval:**
- Add the install line to the README:

  ```powershell
  choco install betterclipboard
  ```

  The note to go with it: "Chocolatey installs machine-wide into its own folder; upgrade with
  `choco upgrade betterclipboard`".
- After a few versions approved without changes, a moderator may mark the package trusted.

**Before the first approval:** a release's attached `.nupkg` installs with
`choco install betterclipboard --source <folder containing it>` - except v0.2.5's original package (section 5.1).

### 5.1 The package attached to v0.2.5

- **The bug.** `betterclipboard.0.2.5.nupkg`, built by the v0.2.5 release job, runs
  `New-Item -Path HKCU:\Software\Microsoft\Windows\CurrentVersion\Run -Force` before it adds its own value. On a key
  that exists, that deletes the key with every value in it and creates it empty, so a fresh install erases every
  other app's "start with Windows" entry. `install.ps1` had the same line from v0.1.0 to 0.2.5. Commit `34b1270`
  (2026-10-03) fixed both, after v0.2.5 was tagged.
- **Who it reached.** No one: it was never pushed (there is no API key yet), and the release page counted 0 downloads
  of it on 2026-10-03. The v0.2.5 release notes list it, though.
- **Reproduced** on the VM of 2026-10-03: `test-chocolatey.ps1` against it fails "every other 'Start with Windows'
  entry kept" (`gone: BC-TEST neighbor`) and exits 1 (section 7). Before 2026-10-03 the test checked no other
  values in the key, so the bug passed the release job unseen.
- **Replacement.** A package-only fix built from `main` (`0.2.5.<date>`, the *Chocolatey package* workflow), or the
  next stable release. Both carry the guarded line: the key is created only when it is missing.
- **The same page's `install.ps1` has the bug too.** The asset was uploaded from the v0.2.5 tag, before `34b1270`: it
  runs `New-Item -Force` on the Run key (line 485) and, when it takes Win+V over, on `Explorer\Advanced` (line 256).
  The release notes list it as "The installer / updater / uninstaller"; it had 1 download on 2026-10-03. The README's
  `irm … | iex` runs `main`'s fixed copy, so only someone who downloads the asset is exposed. Moderators open this
  page through `VERIFICATION.txt`, so replace it, after pushing `main`: `gh release upload v0.2.5 install.ps1
  --clobber`, from the repository folder (`main`'s copy installs 0.2.5 like the `irm` command does).
- **And the installed copies' uninstaller.** Every release zip from v0.1.0 to v0.2.5 carries its `install.ps1`, and
  the Installed-apps entry runs that copy for `-Uninstall`. Its `Set-WinVReleased` serves the install and the
  uninstall: giving Win+V back while `DisabledHotkeys` holds other letters too runs `New-Item -Force` on
  `Explorer\Advanced`, which empties all of Explorer's settings (checked in every tag's `install.ps1`, 2026-10-03).
  With only `V` in the value it removes the value instead, which is safe. The Chocolatey package's uninstall never
  had this. Only an update to a release built after `34b1270` replaces the installed copy, so the next release fixes
  it for whoever updates first.

## 6. Decisions (2026-10-01)

1. **Embed, as Chocolatey suggests** (section 3.6), using LZMA2 archives, which keep both architectures within
   the documented limit.
2. **Start with Windows by default** for the installing user; `/NoStartup` opts out. Since 2026-10-18: for every
   user when someone else installs (SYSTEM, another account) or with `/AllUsersStartup`, each user able to turn it off
   for themselves.
3. **Start the app after install** (and restart it after an upgrade when it was running; since 2026-12-07 also for
   every other user whose copy the upgrade closed, the owner's "It has to work through all the techniques");
   `/NoLaunch` opts out.
4. **Give Win+V back on uninstall**, restarting Explorer, unless `/KeepWinVReleased` is given or `install.ps1`'s
   copy remains. Since 2026-10-03 also the other Win+letter shortcuts in BetterClipboard's settings, as
   `install.ps1 -Uninstall` does since shortcuts became a list.
5. **Stable versions only** on Chocolatey.
6. **Owners and authors:** Eli Belash.

**Follow-ups in the app,** independent of the package:
- Settings › *Add bclip to PATH* is redundant under Chocolatey; it could hide itself when the exe runs from a
  Chocolatey `lib` folder.
- ~~An update check (roadmap) must not compete with `choco upgrade` there.~~ Built 2026-10-09 with that rule
  ([CLAUDE.md](../CLAUDE.md) §2.29): a copy that runs from a `…\lib\betterclipboard\tools\app` folder is a Chocolatey
  copy. It never asks GitHub by itself, and it never replaces its own files. Its update dialog, after the user's own
  *Check now*, names `choco upgrade betterclipboard` and offers *Copy command*. The switch in *Settings › Updates* is
  disabled there, and its status line says "Chocolatey updates this copy, so BetterClipboard does not check by itself."
  Verified on a test desktop with a copy in a folder of that shape: no request until *Check now*.
  - For the package's description, this matters to moderators: the app does not update itself outside Chocolatey.

## 7. Verification

| What | How | Result |
|---|---|---|
| Chocolatey's mechanics: shims, `.ignore`/`.gui`, ARM64 as 32-bit, upgrades with a running app, files written after install, uninstall | [`probe_chocolatey.ps1`](../tools/probes/probe_chocolatey.ps1): a BC-TEST package in a private Chocolatey root, not elevated | 28 of 28 observations, Chocolatey CLI 2.3.0 (table below) |
| **The real package, 0.2.4 payload** | a private Chocolatey root, not elevated. Installed with the user's own BetterClipboard installed by `install.ps1` and running; upgraded to `0.2.4.1` with a scoped test instance running from the package; uninstalled with `/KeepWinVReleased` (the user has Win+V released) | 28 of 28 checks: version, archives and `install.ps1` gone, exactly two shims and three markers, `bclip 0.2.4` through the shim, the user's shortcut and Run value not taken over (both point at the `install.ps1` copy), the test instance closed by before-modify, no `lib-bkp`, the state file consumed, the package folder gone after the uninstall. The user's shortcut, Run value, `DisabledHotkeys` and app PIDs were unchanged |
| Building | `package-chocolatey.ps1` on the 0.2.4 archives; `package.ps1 -Architectures x64` for the 7-Zip step | 82.0 MiB package. Comments stripped, placeholders filled, scripts with BOM. Refused: a SemVer 2 version, a missing architecture, an archive not matching `SHA256SUMS.txt` |
| `install.ps1` living with a Chocolatey copy | its functions loaded from the script, Explorer and app control stubbed, a scratch Run key | 9 of 9, in both PowerShell 7.5.8 and Windows PowerShell 5.1 |
| Real install, upgrade with a running app, uninstall, Win+V restore, as administrator | `test-chocolatey.ps1` on GitHub's runner, in CI and in the release job | 22 of 22 on the first run (2026-10-02, CI run 37007600619, `543d2fd`, x64). It covered: install exit 0, shims for `bclip` and BetterClipboard only, `bclip --version` through its shim, the all-users Start menu shortcut, the Run value; the upgrade with the app running (before-modify closed it, state file consumed, no `lib-bkp`); the uninstall (folder, shims, shortcut and Run value removed, Win+V given back, history kept). It had no neighbor values, so it could not see the Run-key bug (section 5.1) |
| **The package-only fix `0.2.5.20261003`, as the desktop user** (2026-10-03) | `test-chocolatey.ps1 -ConfirmMachineChanges` with the 6 new checks, in Windows PowerShell 5.1, elevated, on a disposable claude-desktops VM: Windows 11 Pro 25H2 (26200), Chocolatey 2.7.4 (as on GitHub's runners). The package built from `main`'s scripts and the v0.2.5 release's archives (checked against `SHA256SUMS.txt` and GitHub's asset digests) | 28 of 28. New: every other "Start with Windows" entry kept after the install and after the uninstall; `DisabledHotkeys` untouched by the install; every other Explorer setting (34 values, 1 subkey) kept; Win+V and Win+Q (a second shortcut in the settings) given back, Win+J (the user's own) kept. The app started after the install and again after the upgrade; both closes graceful; the uninstall logged "Giving Win+V and Win+Q back to Windows: restarting Explorer" and Explorer restarted. The test put back everything it seeded |
| **The original `betterclipboard.0.2.5.nupkg`** (2026-10-03) | the same test, same VM | 26 of 28: "every other 'Start with Windows' entry kept" failed after the install and after the uninstall (`gone: BC-TEST neighbor`), exit code 1. The Run-key bug, reproduced; the test now stops such a package |
| Installs as SYSTEM and by another administrator (2026-10-03) | same VM, final build: `choco install` / `uninstall` from a scheduled task as SYSTEM, and as a second local administrator started with `Start-Process -Credential` in the desktop user's session (a random password, the account removed afterwards) | 13 of 13 (SYSTEM) and 12 of 12 (other administrator): exit codes 0; no Run value in any account's HKCU; nothing started; the all-users shortcut created, then removed; `DisabledHotkeys` untouched; Explorer not restarted; the log says "Start it from the Start menu." (the first build said "It starts at the next sign-in", which was untrue: fixed) |
| The last message names the configured shortcuts (2026-10-03) | same VM, final build: settings with `Alt+Win+V` and `Ctrl+Alt+F9`, install and uninstall as the desktop user | 4 of 4: "While it runs, Alt+Win+V or Ctrl+Alt+F9 opens it"; nothing given back (no Win+letter shortcut released) |
| The give-back helpers (2026-10-03) | their functions loaded from `helpers.ps1`; scratch `settings.json` files and a scratch HKCU key with neighbors | 33 of 33 in Windows PowerShell 5.1 and in PowerShell 7.5.8: shortcut spellings, 0.2.5- and 0.2.6-style settings, a comment (unknown in 5.1, read in 7), garbage, the data-folder override, case, duplicates, digits, removal in place, the neighbors kept. The user's own `DisabledHotkeys` on this PC unchanged |
| The *Chocolatey package* workflow's version step (2026-10-03) | its PowerShell taken from the YAML and run with 12 inputs | 12 of 12: `0.2.5` gives `0.2.5.20261003`; `v0.2.5` and spaces accepted; prereleases, a foreign package version, `.0` and leading zeros refused, and so is an injection attempt. The workflow itself first runs after a push |
| **Second audit: the validator's rules** (2026-10-03) | the archived validator's 78 rules read; every script, file and nuspec rule applied to the built package by a scratch script | No Requirement. Notes: binaries included, owners equal authors. Guidelines: scripts over 100 lines (install 153, uninstall 105, `helpers.ps1` 477) and a fourth script if `helpers.ps1` counts |
| **Second audit: the workflow's steps, for real** (2026-10-03) | "Versions" and "Release archives" taken from the YAML and run with PowerShell 7 against the real GitHub API, from a scratch folder | Versions 10 of 10, absent input variables included (the first version threw on `$null.Trim()` then). Release archives: v0.2.5 downloaded both `.7z` and `SHA256SUMS.txt` (checksums OK); v0.2.3 refused ("0 .7z archive(s) … before v0.2.5"); a missing tag refused. Found on the way: without `--repo`, `gh release download` failed outside a git folder |
| **Second audit: `test-chocolatey.ps1` under PowerShell 7** (2026-10-03) | a second disposable VM (Windows 11 25H2, Chocolatey 2.7.4, PowerShell 7.6.6 from Microsoft's MSI: the community `powershell-core` package hung there), the package with the hand-over | 28 of 28, as in Windows PowerShell 5.1: CI's shell runs the new checks |
| **Second audit: both install channels together** (2026-10-03) | same VM, Windows PowerShell 5.1, the repository's `install.ps1` (downloading v0.2.5 from GitHub) and the package, in both orders, with real Explorer restarts | 26 of 26. Order A: `install.ps1`, package, `install.ps1 -Uninstall`: "Start with Windows" became `"C:\ProgramData\chocolatey\lib\betterclipboard\tools\app\BetterClipboard.exe" --background`, Win+V stayed released; the package's uninstall then gave everything back. Order B: package, `install.ps1`, package uninstall: the entry became `install.ps1`'s copy and Win+V stayed; `install.ps1 -Uninstall` then gave everything back. The VM was deleted |
| **Second audit: `install.ps1`'s uninstall in the harness** (2026-10-03) | session 7579fd35's installer harness, copied with a `-SeedRun` option (scratch registry and folders, process calls stubbed) | 10 runs in PowerShell 5.1 and 7: the hand-over (own entry, stale entry), an entry of the Chocolatey copy kept, no entry left alone, no Chocolatey copy = removed; the peer's s16-s18; a full install of the local 0.2.4 zip. The user's real Run value, Installed-apps entry, `DisabledHotkeys`, shortcut, PATH and PIDs unchanged in every run |
| **"Start with Windows" for every user** (2026-10-18) | A package of the working tree (`0.2.9-allusers`, x64) on a disposable claude-desktops VM: Windows 11 Pro 25H2 (26200), Chocolatey 2.7.4, Windows PowerShell 5.1, elevated. `test-chocolatey.ps1 -ConfirmMachineChanges` once plain and once with `-AllUsersStartup` (both now also seed and check a BC-TEST neighbor in `HKLM\…\Run`); then `choco install` and `choco uninstall` as SYSTEM through a scheduled task, with a reboot between them | 32 of 32 as the desktop user (its own entry, none for every user) and 32 of 32 with `/AllUsersStartup` (the entry for every user with `--all-users-startup`, none of the installing account's own; the upgrade keeps it; the uninstall removes it; every other entry of the user and of the PC kept). As SYSTEM: the entry for every user written by itself, nothing in SYSTEM's own registry, nothing started, and the log says "BetterClipboard starts when any user of this PC signs in…" and "It starts at the next sign-in, or from the Start menu."; after the reboot the package's copy ran in the user's session with `--background --all-users-startup`; the uninstall as SYSTEM stopped it and removed the entry and the package folder. The VM was deleted |

| **Started again for every user an upgrade closes** (2026-12-07) | Packages `0.2.15` and `0.2.16` of the working tree on a disposable claude-desktops Windows 11 desktop (26200, Chocolatey 2.7.5, the administrator "Docker" signed in, UAC off). Install as Docker; upgrade as SYSTEM through a scheduled task while Docker's copy ran; a downgrade (`--allow-downgrade`) as Docker; an upgrade as a second local administrator started with `Start-Process -Credential` in Docker's session while Docker's copy ran; uninstall as SYSTEM | Install: started for Docker. Upgrade as SYSTEM: before-modify stopped Docker's copy ("it runs under another account"), and the install logged "Starting BetterClipboard again for …\Docker, whose copy was closed for this change." and started the new version in Docker's session 1, as Docker, with `--background`; `upgrade-state.txt` and `upgrade-relaunch.txt` gone, no `BetterClipboard start *` task or `%ProgramData%\BetterClipboard-start-*` folder left. Downgrade as Docker: started again (the desktop user's own path). Upgrade as the other administrator: Docker's copy closed and started again for Docker. Uninstall as SYSTEM: closed, nothing started again, the package folder gone |

The probe's scenarios (Chocolatey CLI 2.3.0, not elevated):

| | Scenario | Observed |
|---|---|---|
| A | install with `--params "'/NoStartup /Shortcut:none'"` | Shims `bclip.exe` + a GUI shim for `BetterClipboard.exe`, none for the two `.ignore`d exes; `Get-PackageParameters` returned `NoStartup=True`, `Shortcut=none` |
| B | upgrade while the dummy app runs; 9.9.1's before-modify does not stop it | Exit 0, 9.9.2 installed, the old process still running, "Access to the path 'BetterClipboard.exe' is denied" on deleting `lib-bkp`, `lib-bkp` left; before-modify saw `ChocolateyPackageVersion=9.9.1`; `only-9.9.1.txt` gone; the marker before-modify wrote reached 9.9.2's install script |
| D | upgrade while it runs; 9.9.2's before-modify stops it | Exit 0, process stopped, no warning, `lib-bkp` gone (B's leftover too), only `only-9.9.3.txt` |
| E | uninstall | Before-modify ran first; shims gone; exit 0 and "successfully uninstalled", yet `lib\bctest-clip\tools\bctest-marker.txt` (written by before-modify) is left, so the folder stays |
| F | `PROCESSOR_ARCHITECTURE=ARM64`, only `-File64` | `Get-OSArchitectureWidth` = 32; "This package does not support 32 bit architecture.", install failed |
| G | the same, the package passes its own choice as `-File` | Exit 0, the arm64 payload extracted |
| H | `--x86` on x64, `-File` | `ChocolateyForceX86='true'`, exit 0, the x64 payload extracted |

## Sources

- docs.chocolatey.org:
  - [Create packages](https://docs.chocolatey.org/en-us/create/create-packages/)
  - [Moderation](https://docs.chocolatey.org/en-us/community-repository/moderation/)
  - [Validator rules](https://docs.chocolatey.org/en-us/community-repository/moderation/package-validator/rules/),
    including [CPMR0028](https://docs.chocolatey.org/en-us/community-repository/moderation/package-validator/rules/cpmr0028/)
    (embedding recommended, 150 MB)
  - [Verifier](https://docs.chocolatey.org/en-us/community-repository/moderation/package-verifier/)
  - [FAQ: trusted packages, scanner, portable vs install](https://docs.chocolatey.org/en-us/faqs/)
  - [Community packages disclaimer](https://docs.chocolatey.org/en-us/community-repository/community-packages-disclaimer/)
  - [Shims](https://docs.chocolatey.org/en-us/features/shim/)
  - [Distribution rights](https://docs.chocolatey.org/en-us/information/legal/)
  - [Install-ChocolateyZipPackage](https://docs.chocolatey.org/en-us/create/functions/install-chocolateyzippackage/)
  - [Helper reference: environment variables](https://docs.chocolatey.org/en-us/create/functions/), including
    `ChocolateyPreviousPackageVersion`
  - [Version normalization](https://docs.chocolatey.org/en-us/choco/features/version-number-normalization/)
  - [Chocolatey v2 upgrade guide: SemVer 2](https://docs.chocolatey.org/en-us/guides/upgrading-to-chocolatey-v2-v6/)
  - [Automatic packaging](https://docs.chocolatey.org/en-us/create/automatic-packages/)
- chocolatey/choco at tag 2.7.4:
  - `src/chocolatey.resources/helpers/functions/{Get-OSArchitectureWidth,Get-ChocolateyWebFile,Get-ChocolateyUnzip,Install-ChocolateyZipPackage,Install-ChocolateyShortcut,Get-PackageParameters}.ps1`
  - `src/chocolatey.resources/helpers/chocolateyScriptRunner.ps1` (read from the installed 2.3.0)
  - `src/chocolatey/infrastructure.app/services/ShimGenerationService.cs`
  - `src/chocolatey/infrastructure.app/ApplicationParameters.cs`
- Other repositories and threads:
  - [chocolatey/chocolatey-test-environment](https://github.com/chocolatey/chocolatey-test-environment), the
    verifier's Vagrant setup
  - [chocolatey/package-validator](https://github.com/chocolatey/package-validator), archived 2021; the rules read
    in `src/chocolatey.package.validator/infrastructure.app/rules/` (e.g.
    `ScriptsDoNotContainChocoCommandsRequirement.cs`, which matches command tokens)
  - [chocolatey/home#82](https://github.com/chocolatey/home/issues/82) and
    [org discussion #163](https://github.com/orgs/chocolatey/discussions/163), the 200 MB server limit
  - [actions/runner-images](https://github.com/actions/runner-images): Chocolatey 2.7.4 and 7-Zip 26.03 on the
    Windows images
- The feed API `https://community.chocolatey.org/api/v2/`:
  - `FindPackagesById()` for ID availability;
  - `Packages()` with `PackageTestResultStatus` for the verifier exemptions.
- Packages read for precedent: `ditto`, `copyq`, `powertoys`, `microsoft-windows-terminal`, latest versions on
  2026-10-01.
