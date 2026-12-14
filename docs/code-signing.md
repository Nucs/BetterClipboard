# Code signing through the SignPath Foundation

User request (2026-10-02): "I want you to go ahead and submit to get SignPath Foundation's signing for this project.
Let me know if we need to do some changes in order to pass their minimum requirements".

User request (2026-12-01): "I want to continue to get a signpath signing. do we even need it in your opinion? we do
publish to microsoft store, can we get signed from microsoft/microsoft store?" Asked, the owner chose to apply now,
and to have the form filled in and sent for them.

**Declined, and paused** (2026-12-05). The owner reported on 2026-12-05 that the SignPath Foundation declined the
application. This page does not record when the answer came or why. Signing is paused: every release is built
unsigned, the release notes' footer that linked the README's *Code signing policy* section is gone, and the owner
decided that the section goes too. The wiring stays, so that signing can resume (§5).

This page has six parts:
- what the SignPath Foundation requires, condition by condition, and where BetterClipboard stood;
- why to sign at all, now that the Microsoft Store signs the Store edition (§1.1);
- the application form, with every answer that was sent, and the reputation evidence;
- the README section in its states, and its removal (§3);
- how the release signs, wired on 2026-12-01 and paused since 2026-12-05 (§4);
- the decline, what was paused, how to resume, and the other ways to sign (§5).

## TL;DR

| | |
|---|---|
| What it is | Free Authenticode signing for open-source projects. [SignPath.io](https://about.signpath.io) signs with a key that never leaves its hardware security module, and the [SignPath Foundation](https://signpath.org) holds the certificate. |
| What Windows shows | Publisher **SignPath Foundation**. Neither Eli Belash nor BetterClipboard appears, because "the code signing certificate is issued to SignPath Foundation". The v4 form added: "A short URL including this Handle is part of your certificate (sig.fo/Handle)". |
| What it costs | Money: nothing. In practice, every release is approved by hand in SignPath, and only binaries built by GitHub Actions from this repository can be signed. |
| Why sign at all | The Microsoft Store already signs the Store edition, for free. It signs nothing else: the GitHub zips, and the installer's, Chocolatey's and the update button's copies (all made from those zips), stay unsigned. A browser download of them meets SmartScreen's "Windows protected your PC", and Smart App Control can refuse them outright (§1.1). |
| The repository | Prepared and pushed 2026-10-02 (`543d2fd`): the README's [Privacy](../README.md#privacy) section and a *Code signing policy* section, a footer linking that policy on every release page (the five published pages corrected the same day), and the policy link in the Chocolatey description. The product metadata was already consistent. Since 2026-12-01 the release workflow is wired to sign (§4). Since 2026-12-05 signing is paused: the policy section, the footer and the Chocolatey link are gone, and the rest of the wiring stays (§5). |
| The application | **Submitted on 2026-12-01**, on the owner's word, through the live form (§2), as **Nucs BetterClipboard**. The form answered "Form submitted … Thank you, we'll be in touch soon." **Declined:** the owner reported the Foundation's answer on 2026-12-05 (§5). |
| The deciding question | **Reputation**, as the terms put it: "we cannot sign binaries based on source code that nobody knows. For executable programs that may be downloaded and executed based on our signature, we require a certain verifiable reputation." On 2026-10-02 the repository was 7 days old, with 0 stars and 1–4 downloads per release file. On 2026-12-01: the Store edition (certified on 2026-11-15), 576 downloads over 14 releases, 13 stars and a fork, and issues and a translation from people outside the project (§2.1). The application was declined (§5); this page records no reason. |
| The name | "Better Clipboard" is also a commercial Mac app (betterclipboard.com), a Minecraft mod and an Electron library. The form wants a name a search finds first, and asks to qualify generic ones. The application went in under the qualified name. |

## 1. The conditions

Source: [signpath.org/terms.html](https://signpath.org/terms.html), read in full on 2026-10-02 and again on 2026-12-01.
It is still marked as a draft, and has no date or version.

| Condition | BetterClipboard | Status |
|---|---|---|
| **No malware**, no potentially unwanted programs | A clipboard manager whose whole source is public | ✅ |
| **OSS license** (OSI-approved, no commercial dual-licensing) "for all components" | [MIT](../LICENSE) | ✅ |
| **No proprietary code**, apart from System Libraries in the sense of [GPLv3 §1](https://www.gnu.org/licenses/gpl-3.0.html) | See the note below the table | ⚠️ argued, not confirmed |
| **Maintained** | Commits every day since 2026-09-25 | ✅ |
| **Released** in the form to be signed | v0.1.0–v0.2.13 (2026-12-01): self-contained zips built by [`release.yml`](../.github/workflows/release.yml) | ✅ |
| **Documented**: the functionality is described on the download page | The README is both home page and download page. The release pages show their release notes (corrected 2026-10-02; the second note below the table) | ✅ |
| **Sign your own project, your own binaries only** | Six files (§4), all built from this repository. Nothing of another maker's is ever signed | ✅ |
| **No hacking tools** | The keyboard hook only watches for the panel's shortcut and swallows that one key ([CLAUDE.md](../CLAUDE.md) §2.4). It records nothing | ✅ |
| **Respect privacy**: a transfer of user data needs a privacy policy, shown at install, with an opt-out | One request leaves the PC by itself since 2026-10-09: the daily update check (GitHub's public release list; the request carries no user data, only the app's version). All three demands are met for it: README › [Privacy](../README.md#privacy) describes it and links GitHub's privacy statement, the installer shows a note about it with that link when it finishes, and `-NoUpdateCheck` installs with it off (*Settings › Updates* switches it later). Error reports (since 0.2.16) leave only with the user's answer, given in a window that shows what a report holds: the same section describes them and links Cloudflare's privacy statement, the installer's note names them, and `-NoErrorReports` installs with them off (*Settings › Privacy* changes the answer). The same section lists every local source, its default and its switch | ✅ |
| **Announce system changes** | `install.ps1` documents its Start menu shortcut, startup entry and Installed-apps entry (`-NoStartup`, `-NoShortcut`). Releasing Win+V (`DisabledHotkeys` plus an Explorer restart) is opt-in, and Settings warns about it | ✅ |
| **Provide uninstallation** | Installed apps, `install.ps1 -Uninstall`, `choco uninstall` | ✅ |
| **MFA** "for both SignPath and source code repository access" | GitHub: on (confirmed by the user, 2026-10-02). SignPath: turn it on when invited | ✅ GitHub; SignPath at onboarding |
| **Team roles**: authors, reviewers, approvers | README › Code signing policy (one maintainer held all three) | ✅ until 2026-12-05; removed with the section (§5) |
| **"Code signing policy"** on the home page and on the download/release pages: the SignPath sentence, the roles, a privacy policy | The README section, a footer on every new release page from `release.yml`, and a link in the Chocolatey description, until 2026-12-05 | ✅ until 2026-12-05 (the sentence in its "not yet" form, §3); all three removed when signing was paused, to bring back on resuming (§5) |
| **Metadata**: product name and version set on every signed binary, enforced by metadata restrictions | All six files: `ProductName` BetterClipboard, `ProductVersion` `X.Y.Z+<commit>`, `FileVersion` X.Y.Z.0 | ✅ |
| **Don't fight the system**: built from source verifiably, manual approval for each release | GitHub-hosted `windows-latest` runner. Approval is part of the plan (§4) | ✅ |
| **A certain verifiable reputation** (the terms' "Common misunderstandings") | §2.1: the evidence sent on 2026-12-01 | ⚠️ the Foundation decided: the application was declined (§5), and this page records no reason |

**Proprietary components: the argument.** Our own code is MIT. Most of what the release bundles is open source:
- the .NET runtime and CommunityToolkit.Mvvm (MIT);
- SQLite3 Multiple Ciphers and ZstdSharp (MIT);
- SQLitePCLRaw (Apache-2.0);
- the WebView2 SDK (BSD-3-Clause).

Two Microsoft components ship as binaries under Microsoft's license terms:
- the Windows App SDK runtime (WinUI 3);
- the Windows SDK projection (`Microsoft.Windows.SDK.NET.dll`).

[THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md) has the details. Their source is on GitHub under MIT
(microsoft/WindowsAppSDK, microsoft/microsoft-ui-xaml).

Both qualify as System Libraries in GPLv3's sense. They exist only to use Windows' own window system and APIs from
the app: "serves only to enable use of the work with that Major Component". The release carries them unmodified,
signed by Microsoft. Measured in the 0.2.4 release folder, 247 of its 257 files carry a signature:
- 183 by .NET;
- 59 by Microsoft Corporation;
- 3 by .NET DAC;
- 1 by Microsoft Windows;
- 1 by the .NET Foundation.

The 10 unsigned files are our six, plus SQLite3MC and three SQLitePCLRaw files. From 0.2.5 on, ZstdSharp is unsigned
too. The terms allow exactly that: "You may include unsigned binaries of upstream OSS projects". SignPath has not
confirmed this reading. If a reviewer asks, this paragraph is the answer.

The same terms add: "we reserve the right to require that signed packages only include signed program and library
files in the future." If that rule comes, the release could no longer carry unsigned SQLite3MC, SQLitePCLRaw and
ZstdSharp files. Their makers would have to sign them, since a project may sign only its own binaries ("upstream OSS
projects' binaries must not be signed using your subscription").

**The old release pages.** v0.1.0–v0.2.3 were published with the tagged commit's message as their notes, not with
the notes in the tag annotation. `actions/checkout@v5` fetches a pushed tag by its commit, so the clone's tag is
lightweight. `gh release create --notes-from-tag` then falls back to the commit's message. checkout fixed this in v6
([actions/checkout#2356](https://github.com/actions/checkout/pull/2356)).

`release.yml` now fetches the tag object itself and refuses a tag that is not annotated. The five existing pages were
corrected on 2026-10-02 (§4, "Re-publishing the old notes"): each now shows its annotation plus the footer, the text
the workflow built until 2026-12-05. Since then it writes no footer (§5), and the published pages keep theirs.

### 1.1 Why sign, when the Microsoft Store signs already

Asked on 2026-12-01, and answered from Microsoft's own pages, read that day:

- **The Store signs only its own edition.** "If you publish your app as an MSIX package through the Microsoft Store,
  code signing is free and handled for you automatically — Microsoft re-signs the package after certification"
  ([Code signing options](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options), updated
  2026-11-10). That covers the Store edition (published on 2026-11-15) and nothing else. Our six files stay unsigned
  in:
  - the GitHub zips;
  - the installer's copy, which downloads the zip;
  - the Chocolatey package, which embeds the `.7z`;
  - every update the app's button installs, which is the zip again.
- **What an unsigned file costs** ([SmartScreen
  reputation](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation), updated 2026-08-17):
  - a downloaded unsigned file gets "Windows protected your PC", and the user must choose *Run anyway*;
  - "When a file is not signed, SmartScreen reputation must build for each new version of your files, starting with
    zero reputation." Signed, the reputation follows the certificate from release to release. A new certificate still
    starts unknown, and EV certificates have had no shortcut since 2024;
  - the installer is spared: it unblocks what it downloads (`Unblock-File`), so SmartScreen never asks there.
- **Smart App Control** ([FAQ](https://support.microsoft.com/windows/security/threat-malware-protection/smart-app-control-frequently-asked-questions)):
  - it asks Microsoft's cloud service first. When that service cannot vouch for an app, as for a little-known one like
    ours, "If the app is unsigned, or the signature is invalid, Smart App Control will consider it untrusted and block
    it";
  - there is no *Run anyway*: "There is currently no way to bypass Smart App Control protection for individual apps";
  - it checks an app when it runs, so the installer's copy is concerned too;
  - Windows 11 turns it on by itself on some new installations. Since the April 2026 update (KB5083769, according to
    the press) it can be turned back on without reinstalling Windows.
  - **Not tested here:** whether Smart App Control blocks BetterClipboard where it is on, and whether a signed
    `BetterClipboard.exe` would still be stopped by the unsigned SQLite3MC, SQLitePCLRaw and ZstdSharp files it loads.
    A claude-desktops Windows desktop with Smart App Control on can answer both ([CLAUDE.md](../CLAUDE.md) §6).
- **Microsoft's own signing service** is open to individual developers in the United States and Canada only: Azure
  Artifact Signing (formerly Trusted Signing), about $9.99 a month. "Individual developers must be located in the
  United States or Canada" ([quickstart](https://learn.microsoft.com/azure/artifact-signing/quickstart), updated
  2026-11-20). Organizations may use it in twelve places: the US, Canada, the EU, the UK, Australia, New Zealand, Japan,
  South Korea, Singapore, Switzerland, Norway and Israel.
- **Bought certificates:** OV for $150–300 a year, EV for $400 or more. SmartScreen trusts neither at once (Code
  signing options). They name the maintainer as the publisher.

So the Store edition needs nothing more, and the GitHub channels need a signature. SignPath's is free.

## 2. The application form

The live form at [signpath.org/apply](https://signpath.org/apply) is a HubSpot form (portal 145110231, form
`bf62807d-bb72-4e45-9bde-1f3a53ba2472`, EU region). It renders in a frame from another site, behind an invisible
reCAPTCHA. On 2026-12-01 it no longer matched SignPath's published
[`OSSRequestForm-v4.xlsx`](https://signpath.org/assets/OSSRequestForm-v4.xlsx), whose guidance this page used before:
- **gone:** Handle, Type, License, and the typed "I hereby accept the terms of use";
- **new:** Category, Maintainer Type, first and last name, Company Name, Primary Discovery Channel with its exact
  source, and three checkboxes;
- **Build System** offers GitHub Actions or GitLab CI/CD (AppVeyor is gone).

**Sent on 2026-12-01**, by Claude in the owner's Chrome, on the owner's word ("You do it all"). The page answered
"Form submitted" and "Thank you, we'll be in touch soon." `*` marks a required field.

| Field | Sent | Guidance from the form |
|---|---|---|
| Project Name `*` | `Nucs BetterClipboard` (the user's choice, 2026-10-02; see below) | v4: "a Google search for that name should present your project … at the top"; generic names "must be qualified" |
| Repository URL `*` | `https://github.com/Nucs/BetterClipboard` | v4: "must be the same URL as you're using in your CI system. It will be verified for every build" |
| Homepage URL `*` | `https://github.com/Nucs/BetterClipboard` | the repository is allowed if it introduces the project to users (the README does) |
| Download URL | `https://github.com/Nucs/BetterClipboard#install` | must mention that the project uses the SignPath Foundation: the README's *Code signing policy* section did, on the same page (removed on 2026-12-05, §5) |
| Privacy Policy URL | `https://github.com/Nucs/BetterClipboard#privacy` | required when the program transfers user data. The update check sends none, but it is a request the user did not make, so the URL is given and the section describes it |
| Wikipedia URL | — | |
| Tagline `*` | `Persistent, searchable, encrypted clipboard history for Windows that takes over Win+V.` | shown as "Name – Tagline" |
| Category `*` | `Productivity` | |
| Description `*` | the paragraph below | v4: one paragraph that "must not change when new (major) versions are released" |
| Reputation `*` | the text in §2.1 | "Describe how we can verify that your project is used and trusted" |
| Maintainer Type | `Individual maintainer(s)` | |
| Build System `*` | `GitHub Actions` | |
| First Name `*`, Last Name `*` | `Eli`, `Belash` | the user to be registered in SignPath |
| Email `*` | the maintainer's address, the one the owner named for it | not written here: this file is public |
| Company Name | — | |
| Primary Discovery Channel `*` | `AI / LLM tools`; exact source: "Claude Code by Anthropic (an AI coding assistant), citing the Microsoft Learn page Code signing options for Windows app developers" | |
| Code of Conduct `*` | ticked: "I have read and agree to the SignPath Foundation Code of Conduct and I understand that certificates are issued in SignPath Foundation’s name and may be revoked if terms are violated." | |
| Other communications from SignPath | not ticked | |
| Storing personal data `*` | ticked: "I agree to allow SignPath to store and process my personal data." | |

**Description**, as sent. It replaced the 2026-10-02 draft's "nothing is sent anywhere", untrue since the update check
(2026-10-09):

> BetterClipboard is an open-source clipboard history manager for Windows that takes over the Win+V shortcut from
> Windows' built-in clipboard history. It keeps what you copy in a history that survives restarts, searches it
> instantly, and pastes the item you pick back into the app you came from. The history is encrypted on disk and bound
> to your PC and Windows account. The only request the program makes by itself is a daily check for new releases on
> GitHub, which can be switched off. It is released under the MIT license.

**The name.** Searched on 2026-10-02, "BetterClipboard" gives:
- first, betterclipboard.com, "Better Clipboard", a Mac app also sold on the App Store;
- second, this repository;
- further down, a CurseForge/Modrinth Minecraft mod, `simo-an/better-clipboard` (Electron) and
  `TrendingTechnology/BetterClipboard`.

Options:
1. Qualify only the application's name and keep the product name. The binaries say `BetterClipboard`.
2. Rename the product. That touches the binaries, the data folder, the installer, the Chocolatey ID and the docs.

**Decided (the user, 2026-10-02): option 1, as `Nucs BetterClipboard`.** The GitHub handle is the prefix, as the
form suggests. The live form of 2026-12-01 asks for no handle any more. Still open: whether
SignPath accepts a qualified project name over binaries whose product name is `BetterClipboard`. The terms' "Set all product name attributes to your
project's name" can be read either way. If a reviewer asks, offer `product-name="BetterClipboard"` in the artifact
configuration with the qualified name only on SignPath's side, or change `<Product>` in `Directory.Build.props`
(every shipped binary inherits it).

### 2.1 Reputation

The form names the evidence it accepts:
- media reports and blog articles;
- Wikipedia articles in other languages, Softpedia and the like;
- usage data such as downloads, forks or dependencies;
- GitHub Insights;
- proof of trademark ownership for a trademarked name.

**What was sent on 2026-12-01**, word for word. The numbers are GitHub's that day: the release counters from its API,
the visitors from the repository's Insights.

```text
BetterClipboard has been public since September 2026 and is used by people outside the project:

- Microsoft Store: published on 2026-11-15 after passing Microsoft’s certification: https://apps.microsoft.com/detail/9PHL574X9BF9 . The GitHub releases carry the same code for users who don’t use the Store.
- Downloads: the release files were downloaded 576 times across 14 releases (GitHub’s public counters, installs and in-app updates included): https://github.com/Nucs/BetterClipboard/releases
- GitHub: 13 stars and a fork; 47 unique visitors in the last 14 days (GitHub Insights).
- Outside users and contributors: bug reports and feature requests from users we don’t know, most of them fixed in releases (https://github.com/Nucs/BetterClipboard/issues/3, /issues/8, /issues/10, /issues/11, /issues/14), and a Simplified Chinese translation contributed by an outside developer and merged: https://github.com/Nucs/BetterClipboard/pull/1
- Documentation site: https://nucs.github.io/BetterClipboard/
- Maintainer: Eli Belash (GitHub @Nucs since 2011), the top contributor of SciSharp/NumSharp (about 1,500 stars, https://github.com/SciSharp/NumSharp) and author of JsonSettings (https://github.com/Nucs/JsonSettings).
```

How it came about: the Store edition, certified by Microsoft and published on 2026-11-15, became the strongest piece of
evidence, and outside users found the project on their own (issues #3, #8, #10, #11 and #14, and the Simplified Chinese
translation of pull request #1). The posts and directory listings planned on 2026-10-02 (below) were never made.

What existed on 2026-10-02:

| | |
|---|---|
| Repository | Public since 2026-09-25: 0 stars, 0 forks, 0 watchers, no issues |
| Downloads | 1–4 per release file over five releases (GitHub's asset counters), most of them the maintainer's own installs |
| Traffic (14 days) | 15 views from 1 visitor; 187 clones from 99 cloners, typical of automated mirrors; referrer github.com only |
| Coverage | none |
| The maintainer | GitHub user since 2011, 91 followers. Top contributor of [SciSharp/NumSharp](https://github.com/SciSharp/NumSharp) (2,400 commits; 1,481 stars). Author of [JsonSettings](https://github.com/Nucs/JsonSettings) (84 stars) and [cryptocurrency-ticks-data](https://github.com/Nucs/cryptocurrency-ticks-data) (94 stars) |

The maintainer's record is real, but the terms ask about the program's own reputation. Two applicants in the same
position, found on 2026-10-02:
- [jordanfelle/nicti#289](https://github.com/jordanfelle/nicti/issues/289) deferred its own application: "5-day-old
  repo with 0 stars";
- [wslkit/skrog#358](https://github.com/wslkit/skrog/issues/358) was declined "for now": "It is for projects with
  an established user base".

The terms also ask applicants not to argue: "we can only provide this service if we can keep the manual work for
each applicant to a minimum".

**The plan of 2026-10-02: building it without Chocolatey first** (the user's call: "Can we do without choco first?"). Chocolatey
was only ever one source of public download numbers: SignPath does not ask for any package manager. GitHub keeps the
numbers itself:
- stars, forks and issues;
- release download counters, public through the API;
- GitHub Insights traffic (views, unique visitors, referrers), which the form names. Only the owner sees it, so quote
  it or attach a screenshot.

None of this was done before the application went in. If the Foundation asks for more, these are still the ways, in
order:
1. **Posts where Windows users look:** r/Windows11, r/windowsapps, r/software, r/opensource; a Show HN on Hacker News.
   They bring the users whose stars, downloads and referrers then show on GitHub. They have to come from the
   maintainer's own accounts.
2. **Software directories:** Softpedia (the form names it), AlternativeTo (as an alternative to Ditto, CopyQ and
   Windows' Win+V), MajorGeeks. Each listing is a link for the Reputation field.
3. **Optional: a winget manifest** ([CLAUDE.md](../CLAUDE.md) §6). It is a reviewed listing, but install counts are
   not public, so it adds little evidence.
4. **Later: Chocolatey** ([chocolatey.md](chocolatey.md) §5). It has its own human review, and the verifier exemption
   to ask for.

Each listing or post is a link for a follow-up message to the Foundation, with the numbers it brought.

## 3. The README section: its states, and its removal

The terms ask for the sentence "Free code signing provided by SignPath.io, certificate by SignPath Foundation". It is
only true once the certificate is granted, so the section was to change twice. It was removed instead (state 4):

1. **Now** (this commit): "**Not signed yet.** … Signing is planned through the SignPath Foundation … Once it is
   granted, this paragraph will read: *Free code signing provided by SignPath.io, certificate by SignPath
   Foundation.*"
2. **On applying:** replace "Signing is planned through the SignPath Foundation, which signs open-source projects for
   free" with "Free code signing provided by SignPath.io, certificate by SignPath Foundation — **applied for on
   yyyy-MM-dd, not granted yet**". The form's Download URL "must provide signing information", so the reviewers
   read this text. Applied on 2026-12-01; the five READMEs change only on the owner's word, so until then they keep
   state 1, which names SignPath too.
3. **Once granted:** lead with "Free code signing provided by [SignPath.io](https://about.signpath.io), certificate
   by [SignPath Foundation](https://signpath.org)". Name the first signed release, and drop "Not signed yet".
4. **Removed** (2026-12-05, the owner's decision after the decline): the section is gone from the README, and with it
   the release notes' footer and the Chocolatey description's link that pointed to it (§5). Until then the README held
   state 1, and so did its four translations. To bring it back, take it from `git show v0.2.13:README.md`
   ("## Code signing policy"), and a translation that lost it from
   `git show v0.2.13:docs/translations/README.<language>.md` (under `<a id="code-signing-policy"></a>`). Then word it
   for the state that is true at that moment.

The roles, the list of signed files and the privacy paragraph were the same in states 1 to 3. Since 2026-10-09 that
paragraph is no longer SignPath's bare sentence: it links the README's *Privacy* section, names the update check and
its two switches, and gives the sentence for everything apart from the check.

## 4. After acceptance: signing in the release

**Paused since 2026-12-05.** Everything below is wired and stays, but `release.yml`'s `SIGNPATH_PAUSED: 'true'` makes
the *Code signing settings* step answer "do not sign" whatever settings exist, so every release is built unsigned.
§5 says how to resume.

**In SignPath** (the Foundation creates the organization and invites the maintainer):
1. Turn on MFA.
2. Link the predefined trusted build system *GitHub.com* to the project, and install the SignPath GitHub App. It is
   "Required for audit log evaluation".
3. Create the project `betterclipboard` with two signing policies:
   - `test-signing`, using SignPath's test certificate, without approval, for trying the pipeline;
   - `release-signing`, using the Foundation's certificate, approved by the Approver.
4. Create a CI user with the submitter role, and its API token.

**In GitHub:** the secret `SIGNPATH_API_TOKEN` and the variables `SIGNPATH_ORGANIZATION_ID`,
`SIGNPATH_PROJECT_SLUG` (`betterclipboard`) and `SIGNPATH_SIGNING_POLICY_SLUG` (`release-signing`). The release
workflow signs only while all four exist and `SIGNPATH_PAUSED` is not `'true'` (below).

**The artifact configuration** (draft; validate it in SignPath's editor, which has the XSD). The workflow uploads only
our six files per architecture, under `release-win-x64` and `release-win-arm64`, and SignPath holds each to the product
name and the build's version:

```xml
<artifact-configuration xmlns="http://signpath.io/artifact-configuration/v1">
  <parameters>
    <!-- "X.Y.Z+<40-hex commit>": the SDK (SourceLink) appends the commit to the informational version, which is what
         a PE file reports as ProductVersion. Measured: 0.2.4's release build says 0.2.4+98addc6…, all six files alike;
         a test build of 2026-12-01 said 0.0.0-sigtest+7c9f054…, the commit it was built from. -->
    <parameter name="version" required="true" />
  </parameters>
  <!-- The GitHub artifact is a zip whose root holds release-win-x64 and release-win-arm64 (package.ps1's
       -Stage SigningRequest makes exactly that, in artifacts/signing-request). -->
  <zip-file>
    <directory path="release-win-x64">
      <pe-file-set product-name="BetterClipboard" product-version="${version}">
        <include path="BetterClipboard.exe" />
        <include path="BetterClipboard.dll" />
        <include path="BetterClipboard.Core.dll" />
        <include path="BetterClipboard.Windows.dll" />
        <include path="bclip.exe" />
        <include path="bclip.dll" />
        <for-each><authenticode-sign /></for-each>
      </pe-file-set>
    </directory>
    <directory path="release-win-arm64">
      <!-- the same <pe-file-set> -->
    </directory>
  </zip-file>
</artifact-configuration>
```

Restrictions left off on purpose:
- `original-filename`: the apphost `.exe` reports its `.dll`'s name (`BetterClipboard.exe` says `BetterClipboard.dll`);
- `company-name` and `copyright`: they add nothing here.

**The release workflow** ([`release.yml`](../.github/workflows/release.yml), wired on 2026-12-01) publishes, signs,
then archives. Every signing step runs only while all four settings exist and signing is not paused:
1. *Code signing settings*, right after the release notes and before the long steps:
   - `SIGNPATH_PAUSED` (a workflow-level `env` value, added on 2026-12-05) is read first. `'true'` (any letter case,
     blanks around it ignored): a notice that names the pause and counts the settings that exist, and the release is
     built unsigned, even with all four. `'false'` or no value: the cases below decide. Any other value stops the run,
     so that a typo can neither sign nor skip signing unnoticed;
   - no setting: a notice, and the release is built unsigned, as before;
   - some but not all: the run stops, naming the missing ones;
   - all four: it signs, with the product version `<X.Y.Z>+<the tag's commit>` (`.<commit>` after a version that
     already carries build metadata, as the SDK writes it).
2. *Publish the binaries*: [`package.ps1`](../tools/release/package.ps1) `-Stage Publish` fills `artifacts/publish/release-win-x64`
   and `release-win-arm64`.
3. *Files to sign*: `-Stage SigningRequest -ProductVersion <that version>` checks that each of the six files reports the
   product name `BetterClipboard` and that version, then copies only those six into
   `artifacts/signing-request/release-win-<arch>`. A drift fails here, before a request is made and approved.
4. *Upload the files to sign*: `actions/upload-artifact@v4`, named `files-to-sign`, kept 7 days. `overwrite: true` lets
   a rerun of the job upload again.
5. *Sign the project's own files (SignPath)*: `signpath/github-action-submit-signing-request@v3` (v3.2 on 2026-12-01;
   GitHub's Releases list stops at v2, its tags go on). It gets the token, organization, project and policy, the
   artifact's id, `version` as a JSON string, and `wait-for-completion-timeout-in-seconds: 3600`: the request waits up
   to an hour for the Approver. Its answer, the same six files signed, is extracted into
   `artifacts/signed/release-win-<arch>`.
6. *Package*: `-Stage Archive -SignedDirectory artifacts/signed -RequireSignature`:
   - puts the signed copies over their originals;
   - refuses to archive unless each of the twelve files carries a signature that matches its bytes (a root that is
     not trusted on the runner passes with a warning, for the test-signing policy);
   - only then writes the zips, the `.7z` archives and `SHA256SUMS.txt`, so the checksums describe the signed files.
7. The update test, the Chocolatey package, the Store packages and the release follow, as before.

The workflow's permissions add `actions: read`: the SignPath action reads the job's details and downloads the
uploaded files with the run's own token, and its documentation asks for that permission. The job's time limit rose
from 75 to 150 minutes for the approval's hour. Every step before the request runs on GitHub-hosted runners, which
SignPath checks for OSS projects. SignPath allows "policy evaluation for up to 3 re-runs of a build".

CI ([`ci.yml`](../.github/workflows/ci.yml)) runs the same three stages on every push, product-version check included,
so a change that would break signing shows long before a release. It keeps doing so while signing is paused, so that
resuming needs no repair.

**The first signed release:** set `SIGNPATH_SIGNING_POLICY_SLUG` to `test-signing` and push a pre-release tag such as
`vX.Y.Z-rc.1` (pre-releases skip Chocolatey and the Store). Its release page then carries test-signed files: delete
that pre-release and its tag afterwards. Then set the variable to `release-signing` for the real tag.

`install.ps1` could be signed too (`<powershell-file>`). Users run it as `irm … | iex` from the repository's raw file,
where a signature does nothing, so it is not worth an approval.

**Re-publishing the old notes** (done 2026-10-02 for v0.1.0–v0.2.3, with the user's go-ahead). For each tag:
1. Back up the current body.
2. Build the notes the way the workflow's "Release notes from the tag" step does.
3. Run `gh release edit vX.Y.Z --notes-file notes.md`.
4. Read the body back through the API (`gh api repos/Nucs/BetterClipboard/releases/tags/vX.Y.Z --jq .body`).
   `gh release view --json` has no `isLatest` field: asking for one prints nothing, which reads like a failed edit.

Run gh without `GH_TOKEN`/`GITHUB_TOKEN` in this shell: those tokens are invalid here.

## 5. Declined: signing paused, and how to resume

**The answer.** The owner reported on 2026-12-05 that the SignPath Foundation declined the application of 2026-12-01.
This page does not record when the answer came, how it was worded, or why.

**What was paused** (2026-12-05, on the release branch of 0.2.14):
- **The release workflow.** `release.yml` has a workflow-level `env` value, `SIGNPATH_PAUSED: 'true'`, which the *Code
  signing settings* step reads before anything else (§4). While it is `'true'` the step writes a notice and answers
  "do not sign", even when all four SignPath settings exist. Every signing step is then skipped, and the release is
  built unsigned, as every release so far was. A value other than `'true'`, `'false'` or none stops the run.
- **The release notes' footer.** `tools/release/release_notes.py` no longer ends a release body with the
  "**Code signing policy:** see the README …" paragraph under a rule, and a translation file no longer needs a footer
  that links the policy. A release body is now the language line, the notes and the hidden translation blocks.
- **The Chocolatey description's link** to the policy. Its last line links the README's *Privacy* section only.
- **The README's *Code signing policy* section**, removed on the owner's word (§3, state 4).

**Kept on purpose**, so that resuming needs no repair:
- the signing steps in `release.yml`, its `actions: read` permission and its 150-minute time limit;
- `package.ps1`'s stages, `-RequireSignature`, and its list of the six files;
- CI's run of the three stages, with the product-version check (§4);
- the artifact configuration (§4).

**Left as they are:**
- The published pages of v0.1.0 to v0.2.13 still end with the footer. Its link,
  `https://github.com/Nucs/BetterClipboard#code-signing-policy`, finds no section any more, so it opens the top of the
  README. Changing published pages is the owner's call. §4's "Re-publishing the old notes" is the way, without the
  footer.
- `docs/release-notes/0.2.12/zh-Hans.md` and `docs/release-notes/0.2.13/zh-Hans.md` keep their footers. Their link
  into the Chinese README's section breaks the same way: the section went on 2026-12-05, when the README was
  shortened and its translations with it. Those versions are never composed again, and `test-release-notes.py` reads
  both as they are: an old file still reads, its footer kept as part of its notes.

**To resume:**
1. A signing service accepts the project. For SignPath, §4's steps in SignPath, and the four settings in GitHub.
   Another service needs signing steps of its own in `release.yml`: §4's wiring is SignPath's.
2. Bring back the README's *Code signing policy* section, and the translations' where they lost it, worded for the
   state that is true then (§3, state 4 says where they are in git).
3. Bring back the release notes' footer: `FOOTER` and the translations' footer check in
   `tools/release/release_notes.py`, with their tests in `tools/release/test-release-notes.py`. Neither file changed
   between `v0.2.13` and the pause, so `git show v0.2.13:tools/release/release_notes.py` and
   `git show v0.2.13:tools/release/test-release-notes.py` hold them. Each translation file then ends with its own
   footer again, as `docs/release-notes/0.2.13/zh-Hans.md` does.
4. Bring back the Chocolatey description's link: the last line of
   `git show v0.2.13:packaging/chocolatey/betterclipboard.nuspec`.
5. Set `SIGNPATH_PAUSED` to `'false'` in `release.yml`, or delete the line (no value means not paused), and keep its
   comment true.
6. Sign the first release as §4 says: `test-signing` on a pre-release tag first.
7. Update this page and [CLAUDE.md](../CLAUDE.md) §3.3.

**Other ways to sign.** Each of them needs signing steps of its own in `release.yml`, in place of SignPath's.

| Option | Publisher shown | Cost | Notes |
|---|---|---|---|
| Apply to SignPath again | SignPath Foundation | free | this page records no reason for the decline, so nothing here says what would change the answer |
| [Certum Open Source Code Signing](https://shop.certum.eu/open-source-code-signing.html) | the maintainer's name | from €69 (the shop, 2026-10-02) | identity check, cloud HSM (SimplySign); validity at most 459 days from 2026-02-27 |
| [Azure Artifact Signing](https://learn.microsoft.com/azure/artifact-signing/) (formerly Trusted Signing) | the maintainer's name | ~$9.99 a month | individual developers in the US and Canada only; organizations in the US, Canada, the EU, the UK, Australia, New Zealand, Japan, South Korea, Singapore, Switzerland, Norway and Israel (quickstart, updated 2026-11-20; this row said "individuals in the US, Canada, the EU and the UK" until then, which was wrong for individuals) |
| An OV certificate from a certificate authority | the maintainer's name | $150–300 a year | worldwide; SmartScreen reputation builds over time, as for every new certificate (an EV one, $400 or more, no longer skips that since 2024) |
| Stay unsigned | — | — | what every release has done: SHA-256 checked by the installer, `SHA256SUMS.txt` for manual downloads |

## 6. Verified on 2026-10-02

- **The terms:** read in full. The form's fields and guidance came from SignPath's own `OSSRequestForm-v4.xlsx`.
  The live form is HubSpot, rendered by script, so it was not filled in.
- **The binaries:**
  - version resources and signatures of the 0.2.4 release folder (257 PE files) and of the 0.2.5 Debug build;
  - our six files agree on `ProductName` and `ProductVersion` in both;
  - every other file except SQLite3MC, SQLitePCLRaw and ZstdSharp is signed by its maker.
- **The network:** a search of `src/` found no HTTP client, socket or WebView use. A link opens in the browser only
  when the user asks: the link card's *Open link* (`Launcher.LaunchUriAsync`), Settings' third-party links
  (`NavigateUri`).
  - **Changed 2026-10-09:** the update system ([CLAUDE.md](../CLAUDE.md) §2.29) added one HTTP client,
    `Core/Updates/UpdateClient`. It requests GitHub's release list once a day (anonymous; `User-Agent:
    BetterClipboard/<version>`; no cookies), and the package and its checksum list after the user approves an update.
    Downloads are accepted only from this repository's release downloads. There is still no socket, WebView or
    telemetry code. Re-run the search before applying: every other request would need its paragraph in the README.
- **The release-notes step:**
  - its script, taken from `release.yml`, ran in a scratch clone whose tag was forced lightweight, as checkout@v5
    leaves it. The tag came back annotated, and the notes were v0.2.3's annotation plus the footer, with "—", "…" and
    "›" intact under a 437 console;
  - a tag missing on the remote failed the step.
- **Reference sources:**
  - gh 2.85's `--notes-from-tag` (`gitTagInfo`: `%(contents)` minus `%(contents:signature)`);
  - `actions/checkout`: `testRef` without `^{commit}` in v5, with it in v6 and v7 (commit `de0fac2`, #2356).

## 7. Verified on 2026-12-01

- **The form:** filled in and sent in the owner's Chrome, in a tab of its own (closed afterwards). Long texts typed
  with real keystrokes: values set by script were wiped by the form's next re-render. Every field read back before the
  click: no replacement characters, the typographic apostrophes intact. The page then answered "Form submitted".
- **package.ps1's stages** (a scratch test in session b7c6979b's scratchpad, `test_signing_stages.ps1`, x64):
  - the option combinations that cannot work are refused in about a second, before anything is built;
  - the build's six files report `0.0.0-sigtest+<HEAD's commit>`, the value the workflow will name; a wrong value is
    refused and nothing is collected;
  - the signing request holds exactly the six files, byte for byte the published ones;
  - a stand-in for SignPath's answer: a copy signed with a self-signed certificate made in memory for the test (never
    in a certificate store). An answer lacking a file is refused and replaces nothing;
  - `-Stage Archive -SignedDirectory -RequireSignature` puts the signed copies in, warns six times about the
    untrusted root, and writes the zip and the `.7z`; the zip holds every published file, the six of them signed, and
    `SHA256SUMS.txt` matches it;
  - an unsigned file stops the archive ("Windows finds no signature in it"), and so does a file changed after signing
    ("its bytes changed after it was signed"). A signed file with a byte appended after its signature reads NotSigned
    to Windows, not HashMismatch;
  - the default `-Stage All` builds as before: 386 entries at the top of the folder, 476 files in all, one zip;
  - Windows PowerShell 5.1 parses the script and gives the same refusals.
- **The workflows:** actionlint 1.7.12 found nothing in `release.yml` or `ci.yml`. The settings step's script, run in
  pwsh with none, two or all four values set, answered unsigned with a notice, stopped naming the two missing ones,
  and gave `0.2.14+<sha>` (`0.2.14+build.5.<sha>` for a version with build metadata). The SignPath action's inputs and
  defaults were read from its `action.yml` at tag v3 (commit `a2c5b60`, 2026-11-20).
- **Not run:** the signing steps themselves on GitHub. They waited for the four settings, which only an accepted
  application brings. The application was declined, and since 2026-12-05 the pause keeps them from running even with
  the settings (§5).

## 8. Verified on 2026-12-05 (the pause)

- **The switch:** the *Code signing settings* step's script, taken from `release.yml` and run in pwsh the way GitHub
  runs a step (`$ErrorActionPreference = 'stop'` first, a temporary `GITHUB_OUTPUT`), with no setting value printed:
  - `SIGNPATH_PAUSED` `'true'` with none, two or all four settings, written `'True'`, and with blanks around it: the
    pause's notice and `sign=false` (with two settings, no halfway stop);
  - absent or `'false'`: unsigned with the old notice when nothing is set, the halfway stop with two settings, and
    `sign=true` with `0.2.14+<the commit>` with all four;
  - `'yes'` and `'ture'`: the run stops;
  - 12 of 12 as expected. With the pause check taken out of a copy, the 5 paused cases failed.
- **The workflows:** actionlint 1.7.12 found nothing in `release.yml` or `ci.yml`.
- **The release notes:**
  - `tools/release/test-release-notes.py`: 92 checks. The files of 0.2.12 and 0.2.13 still read, each footer kept as
    part of its notes;
  - four mutations of the composer, each failing those tests: the English footer back, a translation's notes cut at its
    last rule again, the footer link required again, and the blocks without the blank line before them;
  - `release_notes.py check --version 0.2.14` on the reworded notes: the Chinese translated from them (3,655
    characters), the body 10,316 of GitHub's 125,000 characters, no footer and no link to the policy in it;
  - `tools/probes/probe_release_notes.py --github` on that body: the Chinese block hidden in the update dialogs of
    v0.2.6 to v0.2.13 and HEAD (three distinct parsers, 29 blocks drawn, as without it) and on GitHub.
- **The Store:** the "What's new" that `submit-store.ps1`'s `ConvertTo-StoreNotes` makes of the 0.2.14 notes is the same
  before and after: 1,329 characters in English and 546 in Chinese. `tools/release/test-submit-store.ps1`: 70 checks.
- **The scripts:** `package.ps1` parses in pwsh and in Windows PowerShell 5.1, ASCII only.
- **Not run:** a release on GitHub with the pause. The next tag's run shows its notice.

## Sources

- SignPath Foundation: [terms](https://signpath.org/terms.html), [apply](https://signpath.org/apply),
  [projects](https://signpath.org/projects), [OSS request form](https://signpath.org/assets/OSSRequestForm-v4.xlsx)
- Microsoft: [Code signing options for Windows app developers](https://learn.microsoft.com/windows/apps/package-and-deploy/code-signing-options),
  [SmartScreen reputation for Windows app developers](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation),
  [Quickstart: Set up Artifact Signing](https://learn.microsoft.com/azure/artifact-signing/quickstart),
  [Smart App Control FAQ](https://support.microsoft.com/windows/security/threat-malware-protection/smart-app-control-frequently-asked-questions)
- The SignPath action: [signpath/github-action-submit-signing-request](https://github.com/signpath/github-action-submit-signing-request)
  (`action.yml` at v3)
- SignPath documentation: [GitHub trusted build system](https://docs.signpath.io/trusted-build-systems/github),
  [artifact configuration reference](https://docs.signpath.io/artifact-configuration/reference),
  [syntax and parameters](https://docs.signpath.io/artifact-configuration/syntax),
  [examples](https://docs.signpath.io/artifact-configuration/examples)
- Other applicants: [kicad-ultra#141](https://github.com/danielmeza/kicad-ultra/pull/141) (form fields, two policy
  variants), [nicti#289](https://github.com/jordanfelle/nicti/issues/289),
  [skrog#358](https://github.com/wslkit/skrog/issues/358)
- [actions/checkout#2356](https://github.com/actions/checkout/pull/2356) (annotated tags kept since v6)
