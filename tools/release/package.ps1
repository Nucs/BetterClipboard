<#
.SYNOPSIS
    Builds the release zips exactly as the GitHub release workflow does (same script), so a release can be
    reproduced and smoke-tested locally before tagging.

.DESCRIPTION
    For every architecture: `dotnet publish` of the WinUI app as a self-contained, unpackaged build
    (no .NET or Windows App SDK runtime needed on the target PC) and of bclip.exe (the command line)
    into the same folder, plus install.ps1 (the Installed-apps uninstall entry runs it from the install
    folder), LICENSE and THIRD-PARTY-NOTICES.md at the zip root. Then writes SHA256SUMS.txt in
    `sha256sum` format, which install.ps1 verifies before installing.

    Each architecture also gets BetterClipboard-<version>-win-<arch>.7z: the same files, compressed with 7-Zip
    (LZMA2, solid) to about 60 % of the zip (0.2.4: 43.0 MiB against 70.5 MiB for x64). The Chocolatey package
    embeds both (package-chocolatey.ps1), which only fits the Community Repository's size limit this way, and the
    release publishes them with their checksums so moderators can verify the embedded files (docs/chocolatey.md).
    Needs 7-Zip: 7z on PATH (GitHub's runners), in Program Files, or the copy inside Chocolatey.

    The work comes in two halves, so that the release workflow can have the project's own files code-signed between
    them (docs/code-signing.md section 4): -Stage Publish fills artifacts\publish\release-win-<arch> and stops;
    -Stage Archive makes the zips, the .7z archives and SHA256SUMS.txt from those folders, whatever happened to their
    files meanwhile. The default, -Stage All, runs both halves in one go, exactly as this script always did. Checksums
    are always taken after the archives are made, so they describe the signed bytes when the files were signed.

    Between the halves, -Stage SigningRequest copies only the project's own six files into
    artifacts\signing-request\release-win-<arch>, the folder the release workflow uploads for SignPath, after checking
    the product name and version SignPath will hold them to. -Stage Archive -SignedDirectory then puts SignPath's
    signed copies back over the publish folders before anything is archived. The list of the six files lives only
    here ($ownFiles) and in the artifact configuration in docs/code-signing.md.

    Symbols (CLAUDE.md §3.5). Both programs are published with portable PDBs, so the release carries the project's own
    four (BetterClipboard.pdb, .Core.pdb, .Windows.pdb and bclip.pdb, about 1 MB): .NET reads them when an exception's
    stack trace is written, so the app's log names the source file and line of every frame of this project's code. The
    repository's paths are written as /_/ in them (ContinuousIntegrationBuild), so neither the PDBs nor a stack trace
    carry the build machine's folders. crossgen2's native PDBs are not made here (they are big, and only the Store's
    crash analysis reads them: package-msix.ps1). A PDB of another build than the DLL next to it is ignored without a
    word, so every one is checked against its DLL (tools/release/symbols.ps1) when published and again right before
    archiving, after any signing.

.PARAMETER Version
    Semantic version without the leading 'v' (e.g. 0.1.0); stamped into the assemblies and the file names.

.PARAMETER Architectures
    Any of x64, arm64. Default: both. The Archive stage needs a publish folder for every architecture named here.

.PARAMETER OutputDirectory
    Where the zips, the .7z archives and SHA256SUMS.txt go (created; existing release files in it are replaced).
    Not used by -Stage Publish.

.PARAMETER SkipArchives
    Leave out the .7z archives (and the need for 7-Zip): only the zips and SHA256SUMS.txt. For development builds
    (tools/release/publish-dev.ps1), which only ever install from the zip; the Chocolatey package of a release needs the
    archives, so the release workflow never passes it.

.PARAMETER Stage
    All (default): publish, then archive. Publish: only `dotnet publish` and the extra files into
    artifacts\publish\release-win-<arch> (no 7-Zip needed). SigningRequest: only the check and copy of the project's
    own files into artifacts\signing-request (needs -ProductVersion). Archive: only the zips, archives and checksums,
    from publish folders that an earlier -Stage Publish made (and that a signing step may have changed since). An older
    commit's copy of this script has no -Stage: publish-dev.ps1 never passes it.

.PARAMETER ProductVersion
    SigningRequest stage only, and required there: the product version every one of the project's own files must
    report, the same value the release workflow passes to SignPath as the artifact configuration's "version" parameter.
    The SDK appends the build's commit to the version ("0.2.14+<40-hex commit>"; ".<commit>" when the version already
    carries build metadata), so it is "<-Version>+<commit>" for a build of that commit.

.PARAMETER SignedDirectory
    Archive stage only: a folder laid out like artifacts\signing-request (release-win-<arch>\<file>), holding the
    signed copies of the project's own files, where the release workflow's SignPath step extracted its answer. Each
    replaces its unsigned original in the publish folder before anything is archived. A relative path is taken from the
    repository root, as -OutputDirectory is. Pair it with -RequireSignature.

.PARAMETER RequireSignature
    Archive stage only: before anything is archived, refuse to go on unless each of the project's own six files (the
    list in docs/code-signing.md section 4) in every publish folder carries an Authenticode signature that matches its
    bytes. The release workflow passes it after the signing step, so a signing request that returned unsigned files
    can never be published as if it had signed them (a release does not sign while signing is paused, release.yml's
    SIGNPATH_PAUSED, and then never passes it). A signature whose root this machine does not trust (SignPath's test
    certificate) passes with a warning; an unsigned or altered file stops the script. Not for -Stage All: the files it
    publishes were never signed, so the check could only fail.

.EXAMPLE
    pwsh tools/release/package.ps1 -Version 0.1.0

.EXAMPLE
    # The release workflow's sequence when it signs (.github/workflows/release.yml):
    pwsh tools/release/package.ps1 -Version 0.1.0 -Stage Publish
    pwsh tools/release/package.ps1 -Version 0.1.0 -Stage SigningRequest -ProductVersion "0.1.0+$(git rev-parse HEAD)"
    # ... SignPath signs artifacts\signing-request and its answer is extracted into artifacts\signed ...
    pwsh tools/release/package.ps1 -Version 0.1.0 -Stage Archive -SignedDirectory artifacts/signed -RequireSignature
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+([-+][0-9A-Za-z.-]+)?$')]
    [string] $Version,

    [ValidateSet('x64', 'arm64')]
    [string[]] $Architectures = @('x64', 'arm64'),

    [string] $OutputDirectory = 'artifacts/release',

    [switch] $SkipArchives,

    [ValidateSet('All', 'Publish', 'SigningRequest', 'Archive')]
    [string] $Stage = 'All',

    [string] $ProductVersion,

    [string] $SignedDirectory,

    [switch] $RequireSignature
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'

# Each option belongs to the one stage that uses it. A combination that cannot do what it says is refused before
# anything is built, so a typo in the release workflow fails in seconds instead of after a ten-minute publish.
if ($RequireSignature -and $Stage -ne 'Archive') {
    # Publish and SigningRequest archive nothing, and All archives files it has just built, which nobody had a chance to
    # sign: the check could only ever fail.
    throw "-RequireSignature checks signed files right before -Stage Archive archives them; -Stage $Stage has none to check."
}
if ($Stage -eq 'SigningRequest' -and -not $ProductVersion) {
    throw '-Stage SigningRequest needs -ProductVersion: the version SignPath will hold every signed file to.'
}
if ($ProductVersion -and $Stage -ne 'SigningRequest') {
    throw '-ProductVersion is only used by -Stage SigningRequest.'
}
if ($SignedDirectory -and $Stage -ne 'Archive') {
    throw '-SignedDirectory is only used by -Stage Archive, which archives the publish folders a signing step answered for.'
}

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$project = Join-Path $root 'src\BetterClipboard.App\BetterClipboard.App.csproj'
$cliProject = Join-Path $root 'src\BetterClipboard.Cli\BetterClipboard.Cli.csproj'
$output = [IO.Path]::GetFullPath((Join-Path $root $OutputDirectory))

# The contract between the stages: one folder per architecture, whose files sit exactly where they sit in the zip.
# -Stage Archive -SignedDirectory puts the signed copies of the project's own files back into these folders.
$publishRoot = Join-Path $root 'artifacts\publish'

# What the release workflow uploads for SignPath: the project's own files only, release-win-<arch>\<file>. The artifact
# configuration in docs/code-signing.md describes exactly this layout (its <directory> names): change both together.
$signingRequestRoot = Join-Path $root 'artifacts\signing-request'

# The project's own files, the only ones a code signing certificate of this project may sign (SignPath Foundation signs
# only a project's own binaries). The artifact configuration in docs/code-signing.md section 4 lists the same six
# names: change both together. Kept while signing is paused, so CI's check of their product version (ci.yml) holds the
# contract for the day signing resumes.
$ownFiles = @('BetterClipboard.exe', 'BetterClipboard.dll', 'BetterClipboard.Core.dll', 'BetterClipboard.Windows.dll',
    'bclip.exe', 'bclip.dll')

# The product name every one of those files reports (Directory.Build.props' <Product>), which SignPath's metadata
# restriction holds the signed files to, next to their version.
$productName = 'BetterClipboard'

# The portable PDBs of the project's own assemblies, the only symbol files a release zip carries (see the description).
$ownSymbols = @('BetterClipboard.pdb', 'BetterClipboard.Core.pdb', 'BetterClipboard.Windows.pdb', 'bclip.pdb')

# How both publishes make their symbols: portable PDBs with the repository's paths written as /_/, and no native ones.
$symbolOptions = @('-p:DebugType=portable', '-p:ContinuousIntegrationBuild=true', '-p:PublishReadyToRunEmitSymbols=false')

# Reads which symbols a binary asks for and which binary a symbol file belongs to (Get-SymbolMismatch and its kin).
. (Join-Path $PSScriptRoot 'symbols.ps1')

function Get-SevenZip {
    <#
    .SYNOPSIS
        Path of a 7-Zip command-line executable for the .7z archives.
    .DESCRIPTION
        Looks on PATH (GitHub's Windows runners have 7z), then in the usual install folders, then for the copy
        Chocolatey ships in its tools folder (a 32-bit 7-Zip, which is why no dictionary size is forced below:
        it cannot allocate the largest ones).
    .OUTPUTS
        System.String.
    .NOTES
        Throws when none is found: a release without the archives could not have a Chocolatey package.
    #>
    $onPath = Get-Command 7z -ErrorAction SilentlyContinue
    if ($onPath) {
        return $onPath.Source
    }

    $candidates = @(
        (Join-Path $env:ProgramFiles '7-Zip\7z.exe'),
        $(if (${env:ProgramFiles(x86)}) { Join-Path ${env:ProgramFiles(x86)} '7-Zip\7z.exe' }),
        $(if ($env:ChocolateyInstall) { Join-Path $env:ChocolateyInstall 'tools\7z.exe' }),
        'C:\ProgramData\chocolatey\tools\7z.exe'
    )
    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path -LiteralPath $candidate)) {
            return $candidate
        }
    }

    throw 'Could not find 7-Zip (7z.exe) for the .7z archives; install 7-Zip or Chocolatey, or put 7z on PATH.'
}

function Assert-OwnFilesSigned {
    <#
    .SYNOPSIS
        Stops the script unless each of the project's own files in a publish folder carries an Authenticode signature
        that matches its bytes.
    .DESCRIPTION
        Asked by -RequireSignature right before the archives are made, so that a signing step which handed the files
        back unchanged, or damaged them, fails the release instead of publishing unsigned files as a signed release.
        Status Valid passes. A signature that matches the file but whose chain ends in a root this machine does not
        trust (SignPath's test-signing certificate, a self-signed test certificate) passes with a warning that names
        the signer, so a trial run with SignPath's test-signing policy still gets as far as its archives. Anything else
        stops the script: no signature (NotSigned), bytes changed after signing (HashMismatch), a file that cannot
        carry one, or a missing file.
    .PARAMETER Folder
        A publish folder, artifacts\publish\release-win-<arch>.
    .PARAMETER Architecture
        x64 or arm64; only used in the messages.
    .OUTPUTS
        None. Writes one line per file: its status and signer.
    .NOTES
        Throws on the first file that fails, naming the file and its status. Get-AuthenticodeSignature checks the
        signature against the file's bytes and the certificate's chain against this machine's trusted roots.
    #>
    param(
        [Parameter(Mandatory = $true)] [string] $Folder,
        [Parameter(Mandatory = $true)] [string] $Architecture
    )

    foreach ($name in $ownFiles) {
        $path = Join-Path $Folder $name
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            throw "win-${Architecture}: $name is missing from $Folder, so its signature cannot be checked."
        }

        $signature = Get-AuthenticodeSignature -LiteralPath $path
        $signer = if ($signature.SignerCertificate) { $signature.SignerCertificate.Subject } else { '(no signer)' }
        $status = [string] $signature.Status
        if ($status -eq 'Valid') {
            Write-Host "    signed: win-$Architecture\$name ($signer)"
        }
        elseif ($signature.SignerCertificate -and ($status -eq 'UnknownError' -or $status -eq 'NotTrusted')) {
            # The signature matches the bytes; only the chain stops at a root Windows does not trust here. That is what
            # SignPath's test-signing policy produces, and it must not stop a trial run; a release-signing run on a
            # GitHub runner ends at a trusted root and reads Valid.
            Write-Warning "win-$Architecture\${name}: signed by $signer, whose root this machine does not trust ($($signature.StatusMessage))."
        }
        else {
            # Windows' own text for NotSigned speaks of running scripts, which only confuses here: say it plainly.
            # NotSigned also covers a signed file with bytes appended after its signature (measured): Windows then
            # finds none.
            $why = switch ($status) {
                'NotSigned' { 'Windows finds no signature in it' }
                'HashMismatch' { 'its bytes changed after it was signed' }
                default { "$status`: $($signature.StatusMessage)" }
            }
            throw "win-$Architecture\$name is not properly signed ($why); nothing was archived."
        }
    }
}

function New-SigningRequest {
    <#
    .SYNOPSIS
        Copies the project's own files of every publish folder into artifacts\signing-request\release-win-<arch>, after
        checking that each reports the product name and version SignPath will hold it to.
    .DESCRIPTION
        That folder is what the release workflow uploads for SignPath to sign: only the files a certificate of this
        project may sign, laid out as the artifact configuration in docs/code-signing.md expects. The product name and
        version are the metadata restrictions SignPath checks on every signed file; checking them here makes a drift
        (a changed Directory.Build.props, SourceLink switched off, a commit other than the one the workflow names) fail
        before a signing request is made and approved, instead of inside SignPath afterwards.
        Every file of every architecture is checked before anything is copied, and the folder is emptied first, so a
        failed check leaves no request behind and no file of an earlier request survives into this one.
    .PARAMETER Expected
        The product version each file must report, as -ProductVersion gives it.
    .OUTPUTS
        None. Writes one line per architecture.
    .NOTES
        Throws, naming the file and both values, when a publish folder or file is missing or a file's product name or
        version differs.
    #>
    param([Parameter(Mandatory = $true)] [string] $Expected)

    foreach ($arch in $Architectures) {
        $publish = Join-Path $publishRoot "release-win-$arch"
        foreach ($name in $ownFiles) {
            $path = Join-Path $publish $name
            if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
                throw "win-${arch}: $name is missing from $publish; run this script with -Stage Publish first."
            }
            $info = (Get-Item -LiteralPath $path).VersionInfo
            if ($info.ProductName -ne $productName) {
                throw "win-$arch\$name reports the product name '$($info.ProductName)', not '$productName': SignPath would refuse to sign it."
            }
            if ($info.ProductVersion -ne $Expected) {
                throw "win-$arch\$name reports the product version '$($info.ProductVersion)', not '$Expected': SignPath would refuse to sign it."
            }
        }
    }

    if (Test-Path -LiteralPath $signingRequestRoot) { Remove-Item -LiteralPath $signingRequestRoot -Recurse -Force }
    foreach ($arch in $Architectures) {
        $request = Join-Path $signingRequestRoot "release-win-$arch"
        New-Item -ItemType Directory -Path $request -Force | Out-Null
        foreach ($name in $ownFiles) {
            Copy-Item -LiteralPath (Join-Path $publishRoot "release-win-$arch\$name") -Destination $request
        }
        Write-Host "    win-${arch}: $($ownFiles.Count) files at $Expected -> $request"
    }
}

function Copy-SignedFiles {
    <#
    .SYNOPSIS
        Puts the signed copies of the project's own files, as the signing step returned them, over their unsigned
        originals in every publish folder.
    .DESCRIPTION
        The release workflow's SignPath step extracts its answer, the uploaded signing request with its files signed,
        into one folder: release-win-<arch>\<file>. Every expected file is looked for before any is copied, so an
        incomplete answer changes nothing. Whether the copies are really signed is -RequireSignature's check, which runs
        after this.
    .PARAMETER Folder
        That folder, as a full path.
    .OUTPUTS
        None. Writes one line per architecture.
    .NOTES
        Throws when a signed copy is missing, naming it; the publish folders are then unchanged.
    #>
    param([Parameter(Mandatory = $true)] [string] $Folder)

    foreach ($arch in $Architectures) {
        foreach ($name in $ownFiles) {
            $signed = Join-Path $Folder "release-win-$arch\$name"
            if (-not (Test-Path -LiteralPath $signed -PathType Leaf)) {
                throw "The signed files in $Folder lack release-win-$arch\$name; nothing was replaced or archived."
            }
        }
    }

    foreach ($arch in $Architectures) {
        foreach ($name in $ownFiles) {
            Copy-Item -LiteralPath (Join-Path $Folder "release-win-$arch\$name") -Destination (Join-Path $publishRoot "release-win-$arch\$name") -Force
        }
        Write-Host "    win-${arch}: the $($ownFiles.Count) own files replaced by their signed copies from $Folder"
    }
}

function Assert-OwnSymbols {
    <#
    .SYNOPSIS
        Stops the script unless a publish folder holds the project's own portable PDBs, each the symbols of the DLL next
        to it, and no other symbol file.
    .DESCRIPTION
        Asked after every publish and again right before the archives are made, after any signing: a PDB of another
        build than its DLL (a stale file, a copy step that kept an older one, the other program's publish into the
        same folder leaving a mismatched pair) is ignored by .NET without a word, and the app's stack traces would
        lose their lines unnoticed. A signature leaves the identity both carry as it was, so the check holds for
        signed files too. Any other .pdb in the folder (crossgen2's native ones, a library's) means the zip would ship
        a file nobody chose.
    .PARAMETER Folder
        A publish folder, artifacts\publish\release-win-<arch>.
    .PARAMETER Architecture
        x64 or arm64; only used in the messages.
    .OUTPUTS
        None. Writes one line for the folder.
    .NOTES
        Throws, naming every problem, when a PDB is missing, belongs to another build, or is one of no own assembly;
        and when a file cannot be read as a DLL or a PDB (Get-SymbolMismatch).
    #>
    param(
        [Parameter(Mandatory = $true)] [string] $Folder,
        [Parameter(Mandatory = $true)] [string] $Architecture
    )

    $problems = @()
    foreach ($symbol in $ownSymbols) {
        $symbolPath = Join-Path $Folder $symbol
        $imageName = Get-SymbolImageName $symbol
        $imagePath = Join-Path $Folder $imageName
        if (-not (Test-Path -LiteralPath $symbolPath -PathType Leaf)) { $problems += "$symbol is missing"; continue }
        if (-not (Test-Path -LiteralPath $imagePath -PathType Leaf)) { $problems += "$imageName is missing"; continue }
        $why = Get-SymbolMismatch -ImageBytes (Get-SymbolBytes $imagePath) -ImageName $imageName -SymbolBytes (Get-SymbolBytes $symbolPath) -SymbolName $symbol
        if ($why) { $problems += $why }
    }

    $others = @(Get-ChildItem -LiteralPath $Folder -Filter '*.pdb' -File | Where-Object { $_.Name -notin $ownSymbols } | ForEach-Object { $_.Name })
    if ($others.Count -gt 0) { $problems += "symbol files of no own assembly would ship: $($others -join ', ')" }

    if ($problems.Count -gt 0) {
        throw "win-${Architecture}'s symbols are not right: $($problems -join '; ')."
    }
    Write-Host "    win-${Architecture}: $($ownSymbols.Count) portable PDBs, each the symbols of the DLL next to it"
}

function Publish-Architecture {
    <#
    .SYNOPSIS
        Publishes the app and bclip for one architecture into its publish folder, with install.ps1, LICENSE and
        THIRD-PARTY-NOTICES.md beside them: the files of the release zip, not archived yet.
    .DESCRIPTION
        The folder is deleted first, so nothing of an earlier build (or an earlier signing) survives into this one.
        Both programs are self-contained; bclip goes into the same folder and shares the app's identical runtime files.
        Both are published with the architecture's Platform, so the libraries they share (Core) are compiled once, the
        same way, and whichever publish's copy of such a library ends up in the folder matches its PDB. Both carry their
        portable PDBs (see the script's description), checked against their DLLs at the end.
    .PARAMETER Architecture
        x64 or arm64.
    .OUTPUTS
        None of its own: `dotnet publish`'s lines (warnings included) pass through to the console, as they did when
        this was the script's body. So call it without capturing its output.
    .NOTES
        Throws when either `dotnet publish` fails, naming the architecture and the exit code, and when the symbols are
        not right (Assert-OwnSymbols).
    #>
    param([Parameter(Mandatory = $true)] [string] $Architecture)

    $publish = Join-Path $publishRoot "release-win-$Architecture"
    if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }

    Write-Host "==> Publishing win-$Architecture $Version" -ForegroundColor Cyan
    & dotnet publish $project -c Release -r "win-$Architecture" --self-contained true "-p:Platform=$($platforms[$Architecture])" `
        "-p:Version=$Version" @symbolOptions -o $publish --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for win-$Architecture (exit $LASTEXITCODE)." }

    # bclip (the command line) goes into the same folder: it is self-contained too and shares the app's
    # identical runtime files, so it adds only its own few hundred KB. The Settings "Add to PATH" button
    # and install.ps1 -AddToPath put exactly this folder on PATH. Its publish writes the libraries it shares with the
    # app (Core among them) again, with their PDBs: the check below proves each pair is still one build's.
    #
    # bclip gets the app's Platform too, so the two publishes build Core alike. A Platform given to a project reaches the
    # libraries it references; the runtime identifier does not (Core is RID-agnostic, so the SDK undefines it). Without
    # the Platform, bclip's publish built Core for AnyCPU in a folder of its own, one build for every architecture: for
    # the second architecture that build was already up to date, so publish's copy-if-newer (the SDK's
    # _CopyResolvedFilesToPublishPreserveNewest) took bclip's freshly precompiled Core.dll but skipped its older
    # Core.pdb, and the folder held the halves of two builds. The v0.2.15 release run stopped at the check below for
    # win-arm64 that way (CI publishes x64 alone, so nothing had published a second architecture since the check came).
    # With one Platform, every Core.dll and Core.pdb that either publish writes comes from one compilation.
    & dotnet publish $cliProject -c Release -r "win-$Architecture" --self-contained true "-p:Platform=$($platforms[$Architecture])" `
        "-p:Version=$Version" @symbolOptions -o $publish --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish of bclip failed for win-$Architecture (exit $LASTEXITCODE)." }

    foreach ($file in 'install.ps1', 'LICENSE', 'THIRD-PARTY-NOTICES.md') {
        Copy-Item (Join-Path $root $file) $publish
    }

    Assert-OwnSymbols -Folder $publish -Architecture $Architecture
}

# Looked up only when the archives are made: a development build has no Chocolatey package and needs no 7-Zip, and the
# Publish and SigningRequest stages make no archive at all.
$sevenZip = if ($SkipArchives -or $Stage -eq 'Publish' -or $Stage -eq 'SigningRequest') { $null } else { Get-SevenZip }

# WinUI needs a concrete Platform that matches the runtime identifier (see BetterClipboard.App.csproj). bclip is published
# with the same one, so both programs build the libraries they share alike (Publish-Architecture says why).
$platforms = @{ x64 = 'x64'; arm64 = 'ARM64' }

if ($Stage -eq 'All' -or $Stage -eq 'Publish') {
    foreach ($arch in $Architectures) {
        Publish-Architecture -Architecture $arch
    }
}

if ($Stage -eq 'Publish') {
    Write-Host "==> Published to $publishRoot; nothing archived. Archive with -Stage Archive." -ForegroundColor Cyan
}
elseif ($Stage -eq 'SigningRequest') {
    Write-Host "==> Collecting the project's own files to sign" -ForegroundColor Cyan
    New-SigningRequest -Expected $ProductVersion
}
else {
    # Every architecture is checked before anything is written, so a failed check leaves no half-made release behind.
    foreach ($arch in $Architectures) {
        $publish = Join-Path $publishRoot "release-win-$arch"
        # The Archive stage trusts the folders an earlier Publish stage left; a folder without the app means that stage
        # never ran (or a signing step lost the files), and archiving it would publish an empty release.
        if (-not (Test-Path -LiteralPath (Join-Path $publish 'BetterClipboard.exe') -PathType Leaf)) {
            throw "No published win-$arch build in $publish; run this script with -Stage Publish (or -Stage All) first."
        }
    }

    if ($SignedDirectory) {
        # Join-Path would glue a rooted path onto the repository root ("K:\repo\C:\x"), so a rooted one is taken as is.
        $signedFolder = if ([IO.Path]::IsPathRooted($SignedDirectory)) { $SignedDirectory } else { Join-Path $root $SignedDirectory }
        Write-Host "==> Taking the signed files" -ForegroundColor Cyan
        Copy-SignedFiles -Folder ([IO.Path]::GetFullPath($signedFolder))
    }

    if ($RequireSignature) {
        foreach ($arch in $Architectures) {
            Write-Host "==> Checking the signatures of win-$arch's own files" -ForegroundColor Cyan
            Assert-OwnFilesSigned -Folder (Join-Path $publishRoot "release-win-$arch") -Architecture $arch
        }
    }

    # Again right before archiving: the folders may have changed since the Publish stage (signed copies put in), and
    # what is archived is what users get.
    Write-Host "==> Checking the symbols" -ForegroundColor Cyan
    foreach ($arch in $Architectures) {
        Assert-OwnSymbols -Folder (Join-Path $publishRoot "release-win-$arch") -Architecture $arch
    }

    New-Item -ItemType Directory -Path $output -Force | Out-Null
    $zips = @()
    $archives = @()
    foreach ($arch in $Architectures) {
        $publish = Join-Path $publishRoot "release-win-$arch"
        $zip = Join-Path $output "BetterClipboard-$Version-win-$arch.zip"
        if (Test-Path $zip) { Remove-Item $zip -Force }
        # Files at the zip root: install.ps1 checks for BetterClipboard.exe there.
        Compress-Archive -Path (Join-Path $publish '*') -DestinationPath $zip -CompressionLevel Optimal
        $zips += Get-Item $zip
        Write-Host ("    {0} ({1:N1} MB)" -f $zip, ((Get-Item $zip).Length / 1MB))

        if ($SkipArchives) {
            continue
        }

        # The same files for the Chocolatey package: LZMA2 at the highest level, solid. Paths are relative to the
        # publish folder (the "*"), so the files sit at the archive root exactly as in the zip.
        $archive = Join-Path $output "BetterClipboard-$Version-win-$arch.7z"
        if (Test-Path $archive) { Remove-Item $archive -Force }
        & $sevenZip a -t7z -mx=9 -m0=lzma2 -ms=on -bd -bso0 -bsp0 $archive (Join-Path $publish '*')
        if ($LASTEXITCODE -ne 0) { throw "7-Zip failed for win-$arch (exit $LASTEXITCODE)." }
        $archives += Get-Item $archive
        Write-Host ("    {0} ({1:N1} MB)" -f $archive, ((Get-Item $archive).Length / 1MB))
    }

    # sha256sum format ("<hex>  <name>"), LF line endings, so `sha256sum -c` on Linux/macOS works as well.
    # install.ps1 looks up its zip by name, so the extra .7z lines do not disturb it. Taken after archiving, so a
    # signed release's checksums describe its signed files.
    $lines = @($zips) + @($archives) | ForEach-Object { '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name }
    [IO.File]::WriteAllText((Join-Path $output 'SHA256SUMS.txt'), (($lines -join "`n") + "`n"), [Text.Encoding]::ASCII)
    Write-Host "==> Wrote $(Join-Path $output 'SHA256SUMS.txt')" -ForegroundColor Cyan
}
