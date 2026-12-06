#requires -Version 7.2
<#
.SYNOPSIS
    Runs tools/release/submit-store.ps1 against a stand-in for Microsoft's sign-in service, the Store submission API
    and its upload storage, on this PC, and checks every request it makes.

.DESCRIPTION
    The real API cannot be tried freely: a submission it creates is a real submission of the real app, and an app's
    first submission cannot be made through it at all. So the script is proven here against a small HTTP server on
    127.0.0.1 that answers like the documented API (learn.microsoft.com/windows/uwp/monetize/manage-app-submissions)
    and records what it was sent:

      - the sign-in request, the app, the published submission, a new submission that is a copy of it;
      - the update: the published packages marked for removal, the new ones listed, "What's new" set in one
        language and emptied in the others, the notes for certification taken from the listing kit (or kept with
        -KeepCertificationNotes), everything else sent back as it came (dates stay text);
      - the listing kit read before anything is sent: a kit without notes, notes over Partner Center's 2,000
        characters with line breaks counted as two, or no kit at all stop the script without a request;
      - the packages with their symbols: each architecture's .msixupload listed and uploaded when it is there; the
        plain .msix with a warning when it is not, and without one under -NoSymbols; uploads that are not the
        package and its symbols (a file missing or extra, no symbols, symbols that are no ZIP or hold other files,
        a package of another publisher inside, a file that is no ZIP) refused before any request;
      - the upload in blocks, put together again and compared byte for byte with the packages;
      - the commit and the wait for its outcome, accepted or refused;
      - what must not happen: a request without credentials, a first submission, a package that is not the Store's,
        a version that is not higher, a pending submission deleted against -KeepPending, a secret or an upload
        address in the output.

    The packages are small stand-ins with a real manifest, so the test needs no build and takes seconds. Nothing
    leaves this PC and nothing on it is changed outside a temp folder; CI runs it on every push.

.PARAMETER Script
    The script under test (default: submit-store.ps1 next to this file).

.EXAMPLE
    pwsh tools/release/test-submit-store.ps1
#>
[CmdletBinding()]
param(
    [string] $Script
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'

$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
if (-not $Script) { $Script = Join-Path $here 'submit-store.ps1' }
$Script = (Resolve-Path -LiteralPath $Script).Path

$script:failures = 0
$script:checks = 0

function Assert-That {
    <#
    .SYNOPSIS
        Prints PASS or FAIL for one expectation and counts it.
    .PARAMETER Name
        What is expected, as a sentence.
    .PARAMETER Condition
        Whether it holds.
    .PARAMETER Detail
        What was seen instead, shown only for a failure.
    .OUTPUTS
        None.
    #>
    param([string] $Name, [bool] $Condition, [string] $Detail = '')
    $script:checks++
    if ($Condition) { Write-Host "  PASS  $Name" }
    else {
        $script:failures++
        Write-Host "  FAIL  $Name$(if ($Detail) { ": $Detail" })" -ForegroundColor Red
    }
}

# --- The stand-in server -----------------------------------------------------------------------------------------------

$Secret = 'TEST-CLIENT-SECRET-do-not-print'
$Token = 'TEST-ACCESS-TOKEN-do-not-print'
$UploadKey = 'TESTSIG-do-not-print'
$ProductId = '9TESTTESTTES'
$PublishedId = '1152921504621000001'
$PendingId = '1152921504621000002'
$NewId = '1152921504621000003'

$probe = [System.Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
$probe.Start()
$port = $probe.LocalEndpoint.Port
$probe.Stop()
$base = "http://127.0.0.1:$port"

$state = [hashtable]::Synchronized(@{
        Requests         = [System.Collections.ArrayList]::Synchronized([System.Collections.ArrayList]::new())
        Token            = $Token
        TokenFails       = $false
        Published        = $true
        Pending          = $false
        PublishedVersion = '1.2.10.0'
        # The published submission's notes for certification. The real Store answered empty for BetterClipboard's
        # (2026-11-20): Partner Center keeps the notes testers read on a product page the API does not show.
        PublishedNotes   = 'keep these notes'
        Statuses         = [System.Collections.ArrayList]::Synchronized([System.Collections.ArrayList]::new())
        Blocks           = [hashtable]::Synchronized(@{})
        Archive          = $null
        FailBlocks       = 0
        Base             = $base
        ProductId        = $ProductId
        PublishedId      = $PublishedId
        PendingId        = $PendingId
        NewId            = $NewId
        UploadKey        = $UploadKey
    })

$listener = [System.Net.HttpListener]::new()
$listener.Prefixes.Add("$base/")
$listener.Start()

$serve = {
    param($listener, $state)

    function Get-Submission([string] $id, [bool] $new) {
        <#
        .SYNOPSIS
            The submission the stand-in hands out, as the JSON text the Store would send.
        .DESCRIPTION
            A copy of the published submission. Dates, pricing and the certification notes are in it to prove that
            the script under test sends back what it did not mean to change.
        .PARAMETER id
            The submission's id, as it appears in the JSON and in the upload address.
        .PARAMETER new
            True for a submission that was just created: only that one carries the address to upload packages to.
        .OUTPUTS
            System.String. The submission as JSON.
        #>
        $upload = if ($new) { """fileUploadUrl"": ""$($state.Base)/blob/ingestion/$id`?sv=2014-02-14&sr=b&sig=$($state.UploadKey)&se=2026-12-01T00:00:00Z&sp=rwl""," } else { '' }
        return @"
{
  "id": "$id",
  "applicationCategory": "UtilitiesAndTools",
  "pricing": { "trialPeriod": "NoFreeTrial", "marketSpecificPricings": {}, "sales": [], "priceId": "Free", "isAdvancedPricingModel": true },
  "visibility": "Public",
  "targetPublishMode": "Immediate",
  "targetPublishDate": "1601-01-01T00:00:00Z",
  "listings": {
    "en-us": { "baseListing": { "copyrightAndTrademarkInfo": "", "keywords": ["clipboard"], "licenseTerms": "", "privacyPolicy": "https://example.invalid/privacy", "supportContact": "", "websiteUrl": "", "description": "English description", "features": ["one"], "releaseNotes": "notes of the version before", "images": [], "title": "BetterClipboard", "shortDescription": "short" }, "platformOverrides": {} },
    "ru": { "baseListing": { "copyrightAndTrademarkInfo": "", "keywords": [], "licenseTerms": "", "privacyPolicy": "https://example.invalid/privacy", "supportContact": "", "websiteUrl": "", "description": "Описание", "features": [], "releaseNotes": "старые заметки", "images": [], "title": "BetterClipboard", "shortDescription": "" }, "platformOverrides": {} },
    "zh-hans": { "baseListing": { "copyrightAndTrademarkInfo": "", "keywords": [], "licenseTerms": "", "privacyPolicy": "https://example.invalid/privacy", "supportContact": "", "websiteUrl": "", "description": "说明", "features": [], "releaseNotes": "旧的说明", "images": [], "title": "BetterClipboard", "shortDescription": "" }, "platformOverrides": {} }
  },
  "hardwarePreferences": [],
  "automaticBackupEnabled": false,
  "canInstallOnRemovableMedia": true,
  "isGameDvrEnabled": false,
  "hasExternalInAppProducts": false,
  "meetAccessibilityGuidelines": false,
  "notesForCertification": "$($state.PublishedNotes)",
  "status": "$(if ($new) { 'PendingCommit' } else { 'Published' })",
  "statusDetails": { "errors": [], "warnings": [], "certificationReports": [] },
  $upload
  "applicationPackages": [
    { "fileName": "BetterClipboard-old-store-x64.msix", "fileStatus": "Uploaded", "id": "11", "version": "$($state.PublishedVersion)", "architecture": "x64", "languages": ["en-US"], "capabilities": ["runFullTrust"], "minimumDirectXVersion": "None", "minimumSystemRam": "None", "targetDeviceFamilies": ["Windows.Desktop min version 10.0.19041.0"] },
    { "fileName": "BetterClipboard-old-store-arm64.msix", "fileStatus": "Uploaded", "id": "12", "version": "$($state.PublishedVersion)", "architecture": "arm64", "languages": ["en-US"], "capabilities": ["runFullTrust"], "minimumDirectXVersion": "None", "minimumSystemRam": "None", "targetDeviceFamilies": ["Windows.Desktop min version 10.0.19041.0"] }
  ],
  "packageDeliveryOptions": { "packageRollout": { "isPackageRollout": false, "packageRolloutPercentage": 0.0, "packageRolloutStatus": "PackageRolloutNotStarted", "fallbackSubmissionId": "0" }, "isMandatoryUpdate": false, "mandatoryUpdateEffectiveDate": "1601-01-01T00:00:00.0000000Z" },
  "enterpriseLicensing": "Online",
  "allowMicrosoftDecideAppAvailabilityToFutureDeviceFamilies": true,
  "allowTargetFutureDeviceFamilies": { "Desktop": false, "Mobile": false, "Holographic": false, "Xbox": false, "Team": false },
  "friendlyName": "Submission",
  "trailers": []
}
"@
    }

    while ($listener.IsListening) {
        try { $context = $listener.GetContext() } catch { break }
        $request = $context.Request
        $response = $context.Response
        $status = 200
        $answer = ''
        try {
            $memory = [IO.MemoryStream]::new()
            $request.InputStream.CopyTo($memory)
            $bytes = $memory.ToArray()
            $path = $request.Url.AbsolutePath
            $method = $request.HttpMethod
            $query = $request.Url.Query
            $isBlob = $path.StartsWith('/blob/')
            [void] $state.Requests.Add([pscustomobject]@{
                    Method        = $method
                    Path          = $path
                    Query         = $query
                    Authorization = [string] $request.Headers['Authorization']
                    Body          = if ($isBlob) { '' } else { [Text.Encoding]::UTF8.GetString($bytes) }
                    Length        = $bytes.Length
                })
            $app = "/v1.0/my/applications/$($state.ProductId)"

            if ($method -eq 'POST' -and $path -match '^/[^/]+/oauth2/token$') {
                if ($state.TokenFails) {
                    $status = 401
                    $answer = '{"error":"invalid_client","error_description":"AADSTS7000215: Invalid client secret provided.\r\nTrace ID: 00000000-0000-0000-0000-000000000000"}'
                }
                else { $answer = "{""token_type"":""Bearer"",""expires_in"":""3599"",""resource"":""https://manage.devcenter.microsoft.com"",""access_token"":""$($state.Token)""}" }
            }
            elseif ($isBlob) {
                # The upload storage: blocks, then the list that puts them in order. No bearer token: the address has its key.
                if ($query -notmatch [regex]::Escape("sig=$($state.UploadKey)")) { $status = 403 }
                elseif ($query -match 'comp=blocklist') {
                    $ids = [regex]::Matches([Text.Encoding]::UTF8.GetString($bytes), '<Latest>(.*?)</Latest>') | ForEach-Object { $_.Groups[1].Value }
                    $whole = [IO.MemoryStream]::new()
                    foreach ($id in $ids) { $block = $state.Blocks[$id]; $whole.Write($block, 0, $block.Length) }
                    $state.Archive = $whole.ToArray()
                    $status = 201
                }
                elseif ($query -match 'comp=block&blockid=([^&]+)') {
                    if ($state.FailBlocks -gt 0) { $state.FailBlocks--; $status = 500 }
                    else { $state.Blocks[[Uri]::UnescapeDataString($Matches[1])] = $bytes; $status = 201 }
                }
                else { $status = 400 }
            }
            elseif ($request.Headers['Authorization'] -ne "Bearer $($state.Token)") {
                $status = 401
                $answer = '{"code":"Unauthorized","message":"The token is missing or wrong."}'
            }
            elseif ($method -eq 'GET' -and $path -eq $app) {
                $published = if ($state.Published) { """lastPublishedApplicationSubmission"": { ""id"": ""$($state.PublishedId)"", ""resourceLocation"": ""applications/$($state.ProductId)/submissions/$($state.PublishedId)"" }," } else { '' }
                $pending = if ($state.Pending) { """pendingApplicationSubmission"": { ""id"": ""$($state.PendingId)"", ""resourceLocation"": ""applications/$($state.ProductId)/submissions/$($state.PendingId)"" }," } else { '' }
                $answer = "{ ""id"": ""$($state.ProductId)"", ""primaryName"": ""BetterClipboard"", $published $pending ""hasAdvancedListingPermission"": false }"
            }
            elseif ($method -eq 'GET' -and $path -eq "$app/submissions/$($state.PublishedId)") { $answer = Get-Submission $state.PublishedId $false }
            elseif ($method -eq 'DELETE' -and $path -eq "$app/submissions/$($state.PendingId)") { $state.Pending = $false; $status = 204 }
            elseif ($method -eq 'POST' -and $path -eq "$app/submissions") {
                if (-not $state.Published) { $status = 409; $answer = '{"code":"InvalidOperation","message":"The app has no published submission."}' }
                elseif ($state.Pending) { $status = 409; $answer = '{"code":"InvalidOperation","message":"A submission is already pending."}' }
                else { $status = 201; $answer = Get-Submission $state.NewId $true }
            }
            elseif ($method -eq 'PUT' -and $path -eq "$app/submissions/$($state.NewId)") { $answer = [Text.Encoding]::UTF8.GetString($bytes) }
            elseif ($method -eq 'POST' -and $path -eq "$app/submissions/$($state.NewId)/commit") { $status = 202; $answer = '{"status":"CommitStarted"}' }
            elseif ($method -eq 'GET' -and $path -eq "$app/submissions/$($state.NewId)/status") {
                # The answers queued by the test, the last one repeated.
                $answer = $state.Statuses[0]
                if ($state.Statuses.Count -gt 1) { $state.Statuses.RemoveAt(0) }
            }
            else { $status = 404; $answer = '{"code":"ResourceNotFound","message":"No such resource in the stand-in."}' }
        }
        catch {
            $status = 500
            $answer = "{""code"":""StandInError"",""message"":""$($_.Exception.Message -replace '"', "'")""}"
        }
        try {
            $response.StatusCode = $status
            $payload = [Text.Encoding]::UTF8.GetBytes($answer)
            $response.ContentType = 'application/json'
            $response.ContentLength64 = $payload.Length
            $response.OutputStream.Write($payload, 0, $payload.Length)
            $response.Close()
        }
        catch { }
    }
}

$runner = [powershell]::Create()
[void] $runner.AddScript($serve).AddArgument($listener).AddArgument($state)
$handle = $runner.BeginInvoke()

# --- Stand-in packages, identity and notes --------------------------------------------------------------------------------

$work = Join-Path ([IO.Path]::GetTempPath()) "bc-store-test-$([Guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $work | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem

function New-TestPackage {
    <#
    .SYNOPSIS
        Writes a stand-in .msix: a zip with a real package manifest and some payload.
    .PARAMETER Path
        The file to write.
    .PARAMETER Architecture
        The manifest's ProcessorArchitecture.
    .PARAMETER Version
        The manifest's Version.
    .PARAMETER Publisher
        The manifest's Publisher.
    .PARAMETER PayloadBytes
        How much random payload to add (random, so the zip cannot shrink it and the upload needs several blocks).
    .PARAMETER Signed
        Also add a signature entry, as a signed package has.
    .OUTPUTS
        None.
    #>
    param([string] $Path, [string] $Architecture, [string] $Version = '1.2.11.0', [string] $Publisher = 'CN=TEST-PUBLISHER', [int] $PayloadBytes = 1000, [switch] $Signed)
    $zip = [IO.Compression.ZipFile]::Open($Path, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $manifest = "<?xml version=""1.0"" encoding=""utf-8""?><Package xmlns=""http://schemas.microsoft.com/appx/manifest/foundation/windows10""><Identity Name=""Test.BetterClipboard"" Publisher=""$Publisher"" Version=""$Version"" ProcessorArchitecture=""$Architecture"" /></Package>"
        $writer = [IO.StreamWriter]::new($zip.CreateEntry('AppxManifest.xml').Open())
        $writer.Write($manifest); $writer.Dispose()
        $payload = [byte[]]::new($PayloadBytes)
        [Random]::new(7).NextBytes($payload)
        $stream = $zip.CreateEntry('payload.bin', [IO.Compression.CompressionLevel]::NoCompression).Open()
        $stream.Write($payload, 0, $payload.Length); $stream.Dispose()
        if ($Signed) { $zip.CreateEntry('AppxSignature.p7x').Open().Dispose() }
    }
    finally { $zip.Dispose() }
}

function New-TestUpload {
    <#
    .SYNOPSIS
        Writes a stand-in .msixupload next to a stand-in package: the package and a ZIP of stand-in symbol files, as
        package-msix.ps1 makes it, or broken on purpose.
    .PARAMETER Package
        The .msix to put inside. The upload is written next to it, under its name with .msixupload, and its entries
        are named after it (<name>.msix, <name>.appxsym).
    .PARAMETER SymbolFiles
        The names of the stand-in files in the .appxsym, a few bytes each. Empty for symbols without a symbol file.
    .PARAMETER SymbolsNotZip
        Write the .appxsym as plain text instead of a ZIP.
    .PARAMETER WithoutSymbols
        Leave the .appxsym out of the upload.
    .PARAMETER Extra
        Also put a stray file at the upload's root.
    .OUTPUTS
        System.String. The .msixupload's path.
    #>
    param(
        [string] $Package,
        [string[]] $SymbolFiles = @('BetterClipboard.pdb', 'BetterClipboard.ni.pdb', 'bclip.pdb'),
        [switch] $SymbolsNotZip,
        [switch] $WithoutSymbols,
        [switch] $Extra
    )
    $base = [IO.Path]::GetFileNameWithoutExtension($Package)
    $path = Join-Path (Split-Path -Parent $Package) "$base.msixupload"
    $symbols = [IO.MemoryStream]::new()
    if ($SymbolsNotZip) {
        $bytes = [Text.Encoding]::ASCII.GetBytes('BC-TEST: these are no symbols')
        $symbols.Write($bytes, 0, $bytes.Length)
    }
    else {
        # leaveOpen: the stream is copied into the upload after the archive wrote its end.
        $archive = [IO.Compression.ZipArchive]::new($symbols, [IO.Compression.ZipArchiveMode]::Create, $true)
        foreach ($name in $SymbolFiles) {
            $stream = $archive.CreateEntry($name).Open()
            $bytes = [Text.Encoding]::ASCII.GetBytes("BC-TEST symbols of $name")
            $stream.Write($bytes, 0, $bytes.Length); $stream.Dispose()
        }
        $archive.Dispose()
    }
    $zip = [IO.Compression.ZipFile]::Open($path, [IO.Compression.ZipArchiveMode]::Create)
    try {
        [void] [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $Package, "$base.msix", [IO.Compression.CompressionLevel]::NoCompression)
        if (-not $WithoutSymbols) {
            $stream = $zip.CreateEntry("$base.appxsym", [IO.Compression.CompressionLevel]::NoCompression).Open()
            $symbols.Position = 0
            $symbols.CopyTo($stream); $stream.Dispose()
        }
        if ($Extra) { $zip.CreateEntry('readme.txt').Open().Dispose() }
    }
    finally { $zip.Dispose() }
    return $path
}

$good = Join-Path $work 'good'
New-Item -ItemType Directory -Path $good | Out-Null
# 5.5 MB in one package: the archive is larger than one 4 MiB block, so the upload needs at least two.
New-TestPackage -Path (Join-Path $good 'BetterClipboard-9.9.9-store-x64.msix') -Architecture x64 -PayloadBytes 5500000
New-TestPackage -Path (Join-Path $good 'BetterClipboard-9.9.9-store-arm64.msix') -Architecture arm64 -PayloadBytes 300000

# What package-msix.ps1 writes since symbols (CLAUDE.md section 3.5): each package, and next to it its upload with the
# symbols. The folder above stands for a build from before them.
$withSymbols = Join-Path $work 'with-symbols'
New-Item -ItemType Directory -Path $withSymbols | Out-Null
foreach ($architecture in 'x64', 'arm64') {
    $package = Join-Path $withSymbols "BetterClipboard-9.9.9-store-$architecture.msix"
    Copy-Item -LiteralPath (Join-Path $good (Split-Path $package -Leaf)) -Destination $package
    [void] (New-TestUpload -Package $package)
}

function New-UploadCase {
    <#
    .SYNOPSIS
        Writes a folder of packages whose x64 upload is broken one way, and whose arm64 package and upload are fine.
    .PARAMETER Name
        The folder's name under the test's temp folder.
    .PARAMETER Broken
        New-TestUpload's parameters that break the x64 upload (splatted); empty for a whole one.
    .PARAMETER Publisher
        The x64 package's publisher (the package the upload holds).
    .PARAMETER NotZip
        Replace the x64 upload with a text file.
    .PARAMETER Renamed
        Make the x64 upload from a package of another name, then give the upload the release's name: its entries then
        do not carry the upload's name.
    .OUTPUTS
        System.String. The folder.
    #>
    param([string] $Name, [hashtable] $Broken = @{}, [string] $Publisher = 'CN=TEST-PUBLISHER', [switch] $NotZip, [switch] $Renamed)
    $folder = Join-Path $work $Name
    New-Item -ItemType Directory -Path $folder | Out-Null
    $x64 = Join-Path $folder 'BetterClipboard-9.9.9-store-x64.msix'
    New-TestPackage -Path $x64 -Architecture x64 -Publisher $Publisher
    if ($Renamed) {
        $other = Join-Path $folder 'BetterClipboard-9.9.8-store-x64.msix'
        Copy-Item -LiteralPath $x64 -Destination $other
        $upload = New-TestUpload -Package $other @Broken
        Move-Item -LiteralPath $upload -Destination ([IO.Path]::ChangeExtension($x64, '.msixupload'))
        Remove-Item -LiteralPath $other
    }
    elseif ($NotZip) { Set-Content -LiteralPath ([IO.Path]::ChangeExtension($x64, '.msixupload')) -Value 'BC-TEST: no ZIP' -Encoding utf8 }
    else { [void] (New-TestUpload -Package $x64 @Broken) }
    $arm64 = Join-Path $folder 'BetterClipboard-9.9.9-store-arm64.msix'
    New-TestPackage -Path $arm64 -Architecture arm64
    [void] (New-TestUpload -Package $arm64)
    return $folder
}

$wrongPublisher = Join-Path $work 'wrong-publisher'
New-Item -ItemType Directory -Path $wrongPublisher | Out-Null
New-TestPackage -Path (Join-Path $wrongPublisher 'BetterClipboard-9.9.9-store-x64.msix') -Architecture x64 -Publisher 'CN=BetterClipboard Test Package (not for distribution)'
New-TestPackage -Path (Join-Path $wrongPublisher 'BetterClipboard-9.9.9-store-arm64.msix') -Architecture arm64

$signed = Join-Path $work 'signed'
New-Item -ItemType Directory -Path $signed | Out-Null
New-TestPackage -Path (Join-Path $signed 'BetterClipboard-9.9.9-store-x64.msix') -Architecture x64 -Signed
New-TestPackage -Path (Join-Path $signed 'BetterClipboard-9.9.9-store-arm64.msix') -Architecture arm64

$identityFile = Join-Path $work 'identity.json'
'{ "reserved": true, "name": "Test.BetterClipboard", "publisher": "CN=TEST-PUBLISHER", "publisherDisplayName": "Test", "displayName": "BetterClipboard", "storeId": "9TESTTESTTES" }' |
    Set-Content -LiteralPath $identityFile -Encoding utf8

$notesFile = Join-Path $work 'notes.md'
@'
BetterClipboard 9.9.9

```powershell
irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 | iex
```

**A new tab.** It lists what you copied in `Notepad`, with [a link](https://example.invalid/x). More words follow
here that are not part of the first sentence.
- A detail.
- Another detail.

**Fixed**
- One thing no longer breaks.
- Another thing no longer breaks.

| File | What |
|---|---|
| `BetterClipboard-9.9.9-win-x64.zip` | App |

- Not code-signed yet: a zip downloaded with a browser may trigger SmartScreen.
'@ | Set-Content -LiteralPath $notesFile -Encoding utf8
$expectedNotes = "• A new tab. It lists what you copied in Notepad, with a link.`n• Fixed: 2 fixes."

# The same release's notes in Simplified Chinese, as tools/release/release_notes.py compose --store-dir writes them
# (the notes alone: no language line, stamp or footer), in the folder -TranslatedNotesDirectory names.
$translatedDirectory = Join-Path $work 'translated'
New-Item -ItemType Directory -Path $translatedDirectory -Force | Out-Null
$chineseNotesFile = Join-Path $translatedDirectory 'zh-Hans.md'
@'
BetterClipboard 9.9.9

```powershell
irm https://raw.githubusercontent.com/Nucs/BetterClipboard/main/install.ps1 | iex
```

**新标签页。** 它列出你在 `Notepad` 中复制的内容，并附有[一个链接](https://example.invalid/x)。版本号 0.2.12 不会截断句子
后面还有不属于第一句的话。
- 一个细节。

**修复**
- 一处问题不再出现。
- 另一处问题不再出现。

| 文件 | 内容 |
|---|---|
| `BetterClipboard-9.9.9-win-x64.zip` | 应用 |

- 尚未进行代码签名：用浏览器下载的 zip 可能触发 SmartScreen。
'@ | Set-Content -LiteralPath $chineseNotesFile -Encoding utf8
$expectedChineseNotes = "• 新标签页。它列出你在 Notepad 中复制的内容，并附有一个链接。`n• 修复：共 2 项。"

function New-TestKit {
    <#
    .SYNOPSIS
        Writes a stand-in listing kit holding a "Notes for certification" block, laid out like docs/store-listing.md.
    .DESCRIPTION
        Written with CRLF line breaks, as a Windows checkout may have the real kit, so the checks also prove that the
        script sends the notes with LF.
    .PARAMETER Path
        The file to write.
    .PARAMETER Notes
        The block's text, with LF line breaks; without it the kit has no such block at all.
    .OUTPUTS
        None.
    #>
    param([string] $Path, [string] $Notes)
    $fence = '```'
    $lines = @('# Microsoft Store listing kit (BC-TEST)', '', '### Additional testing information', '')
    if ($Notes) { $lines += @('**Notes for certification**', '', "${fence}text") + @($Notes -split "`n") + @($fence, '') }
    $lines += @('## 3. Listing texts', '')
    Set-Content -LiteralPath $Path -Value ($lines -join "`r`n") -Encoding utf8 -NoNewline
}

# The notes the test kit holds, and kits that must stop the script before anything is sent.
$kitNotes = "BC-TEST notes for certification, first line.`n`n1. A numbered step.`n2. Another step."
$kitFile = Join-Path $work 'store-listing.md'
New-TestKit -Path $kitFile -Notes $kitNotes
$kitSame = Join-Path $work 'store-listing-same.md'
New-TestKit -Path $kitSame -Notes 'keep these notes'
$kitWithout = Join-Path $work 'store-listing-without-notes.md'
New-TestKit -Path $kitWithout -Notes ''
# 1,997 characters as written, 2,003 with its six line breaks counted as two: only the strict reading refuses it.
$kitLong = Join-Path $work 'store-listing-long.md'
New-TestKit -Path $kitLong -Notes (('x' * 1985) + ("`nz" * 6))
$kitMissing = Join-Path $work 'no-such-store-listing.md'
# The repository's own kit, which a run without -ListingKit reads.
$realKit = Join-Path (Split-Path -Parent (Split-Path -Parent $here)) 'docs/store-listing.md'

function Reset-StandIn {
    <#
    .SYNOPSIS
        Puts the stand-in back to "an app with a published submission, nothing pending, commits accepted".
    .OUTPUTS
        None.
    #>
    $state.Requests.Clear()
    $state.TokenFails = $false
    $state.Published = $true
    $state.Pending = $false
    $state.PublishedVersion = '1.2.10.0'
    $state.PublishedNotes = 'keep these notes'
    $state.Blocks.Clear()
    $state.Archive = $null
    $state.FailBlocks = 0
    $state.Statuses.Clear()
    [void] $state.Statuses.Add('{"status":"CommitStarted","statusDetails":{"errors":[],"warnings":[],"certificationReports":[]}}')
    [void] $state.Statuses.Add('{"status":"PreProcessing","statusDetails":{"errors":[],"warnings":[],"certificationReports":[]}}')
}

function ConvertTo-NamedArguments {
    <#
    .SYNOPSIS
        Turns a script's arguments as a command line lists them ("-Mode", "Check", "-KeepPending") into a hashtable
        that binds them by name.
    .DESCRIPTION
        Needed to run the script in this PowerShell: splatting an array onto a script hands "-Mode" over as a
        positional value ("A positional parameter cannot be found that accepts argument '-Version'"), where a new
        pwsh reads it from its command line as a name. A name followed by another name, or by nothing, is a switch.
        Values never start with a dash in these tests.
    .PARAMETER Arguments
        The arguments, names with their leading dash.
    .OUTPUTS
        System.Collections.Hashtable. Parameter name (without the dash) to value; $true for a switch.
    #>
    param([string[]] $Arguments)
    $named = @{}
    for ($i = 0; $i -lt $Arguments.Count; $i++) {
        if ($Arguments[$i] -notmatch '^-([A-Za-z]\w*)$') { throw "Not a parameter name: $($Arguments[$i])" }
        $name = $Matches[1]
        if ($i + 1 -lt $Arguments.Count -and $Arguments[$i + 1] -notmatch '^-[A-Za-z]') {
            $named[$name] = $Arguments[$i + 1]
            $i++
        }
        else { $named[$name] = $true }
    }
    return $named
}

function Invoke-Submit {
    <#
    .SYNOPSIS
        Runs the script under test, in its own PowerShell or in this one, with or without the three credentials.
    .PARAMETER Arguments
        The script's arguments; the stand-in's addresses and the test identity are added.
    .PARAMETER NoCredentials
        Leave the three environment variables unset.
    .PARAMETER InProcess
        Run it in this PowerShell, by path, the way the workflows run it (store.yml, release.yml), instead of in a new
        pwsh. Its exit code then reaches this caller only through an exit statement: a return at script level ends the
        script and leaves $LASTEXITCODE as it was. In a new pwsh the same return reads as exit code 0, which is how the
        Check mode's return passed every test here and still failed the first real check on GitHub (2026-11-15:
        "The check failed (exit code )"). $LASTEXITCODE is set to 99 before the call, so an ending without an exit
        shows up as 99.
    .OUTPUTS
        An object: ExitCode and Output (everything the script printed, as one string).
    #>
    param([string[]] $Arguments, [switch] $NoCredentials, [switch] $InProcess)
    $saved = @{}
    foreach ($name in 'PARTNER_CENTER_TENANT_ID', 'PARTNER_CENTER_CLIENT_ID', 'PARTNER_CENTER_CLIENT_SECRET') { $saved[$name] = [Environment]::GetEnvironmentVariable($name) }
    try {
        $env:PARTNER_CENTER_TENANT_ID = if ($NoCredentials) { $null } else { '11111111-2222-3333-4444-555555555555' }
        $env:PARTNER_CENTER_CLIENT_ID = if ($NoCredentials) { $null } else { 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee' }
        $env:PARTNER_CENTER_CLIENT_SECRET = if ($NoCredentials) { $null } else { $Secret }
        $scriptArguments = @($Arguments)
        if ($Arguments -notcontains '-ApiBaseUri') { $scriptArguments += @('-ApiBaseUri', $base) }
        $scriptArguments += @('-LoginBaseUri', $base, '-IdentityFile', $identityFile)
        if ($InProcess) {
            $named = ConvertTo-NamedArguments $scriptArguments
            $global:LASTEXITCODE = 99
            # *>&1: in this PowerShell, Write-Host and Write-Warning are streams of their own, not the console.
            $output = (& $Script @named *>&1 | Out-String)
        }
        else {
            $output = (& pwsh -NoProfile -File $Script @scriptArguments 2>&1 | Out-String)
        }
        return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = $output }
    }
    finally {
        foreach ($name in $saved.Keys) { [Environment]::SetEnvironmentVariable($name, $saved[$name]) }
    }
}

function Get-Calls {
    <#
    .SYNOPSIS
        The requests the stand-in received, as "METHOD path" strings (uploads as "PUT blob block" / "PUT blob list").
    .OUTPUTS
        System.String[].
    #>
    return @($state.Requests.ToArray() | ForEach-Object {
            if ($_.Path.StartsWith('/blob/')) { if ($_.Query -match 'comp=blocklist') { 'PUT blob list' } else { 'PUT blob block' } }
            else { "$($_.Method) $($_.Path -replace '^/v1\.0/my/applications/[^/]+', 'app' -replace '^/[^/]+/oauth2/token$', 'token')" }
        })
}

function Test-Leak {
    <#
    .SYNOPSIS
        Whether a run's output holds a credential, a token or the upload address's key.
    .PARAMETER Output
        What the script printed.
    .OUTPUTS
        System.Boolean. True when something leaked.
    #>
    param([string] $Output)
    return $Output.Contains($Secret) -or $Output.Contains($Token) -or $Output.Contains($UploadKey)
}

function Get-SentSubmission {
    <#
    .SYNOPSIS
        The submission the last run sent with its update (the PUT of the new submission), read from its JSON.
    .OUTPUTS
        System.Collections.Hashtable, or $null when no update was sent.
    #>
    $updates = @($state.Requests.ToArray() | Where-Object { $_.Method -eq 'PUT' -and $_.Path -like "*/submissions/$NewId" })
    if ($updates.Count -eq 0) { return $null }
    return ($updates[0].Body | ConvertFrom-Json -AsHashtable)
}

function Get-ListedUploads {
    <#
    .SYNOPSIS
        The file names the last run's update listed for upload, in order, joined by commas.
    .OUTPUTS
        System.String. Empty when no update was sent.
    #>
    $sent = Get-SentSubmission
    if ($null -eq $sent) { return '' }
    return (@($sent.applicationPackages | Where-Object { $_.fileStatus -eq 'PendingUpload' } | ForEach-Object { $_.fileName }) -join ',')
}

function Test-Uploaded {
    <#
    .SYNOPSIS
        What the last run uploaded: the archive's file names, and whether each is the file of that name in a folder,
        byte for byte.
    .PARAMETER Folder
        Where the files the upload should hold are.
    .OUTPUTS
        An object: Names (the archive's entries in order, joined by commas; empty when nothing was uploaded) and Same
        (true when every entry equals the folder's file of its name).
    #>
    param([string] $Folder)
    if ($null -eq $state.Archive) { return [pscustomobject]@{ Names = ''; Same = $false } }
    $zip = [IO.Compression.ZipArchive]::new([IO.MemoryStream]::new([byte[]] $state.Archive), [IO.Compression.ZipArchiveMode]::Read)
    try {
        $same = $true
        foreach ($entry in $zip.Entries) {
            $copy = [IO.MemoryStream]::new()
            $stream = $entry.Open(); $stream.CopyTo($copy); $stream.Dispose()
            $original = Join-Path $Folder $entry.FullName
            if (-not (Test-Path -LiteralPath $original)) { $same = $false; continue }
            if ([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($copy.ToArray())) -ne [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([IO.File]::ReadAllBytes($original)))) { $same = $false }
        }
        return [pscustomobject]@{ Names = (@($zip.Entries | ForEach-Object FullName) -join ','); Same = $same }
    }
    finally { $zip.Dispose() }
}

try {
    # The test kit, so the checks do not follow the real kit's text; one run below reads the real one. The packages
    # are a release's since symbols: each with its upload.
    $submit = @('-Version', '9.9.9', '-PackageDirectory', $withSymbols, '-ReleaseNotesFile', $notesFile, '-ListingKit', $kitFile)

    Write-Host 'No credentials'
    Reset-StandIn
    $run = Invoke-Submit -Arguments $submit -NoCredentials
    Assert-That 'ends with exit code 3' ($run.ExitCode -eq 3) "exit $($run.ExitCode): $($run.Output)"
    Assert-That 'makes no request' ($state.Requests.Count -eq 0) (Get-Calls | Out-String)

    Write-Host 'Check'
    Reset-StandIn
    $run = Invoke-Submit -Arguments @('-Mode', 'Check')
    Assert-That 'ends with exit code 0' ($run.ExitCode -eq 0) "exit $($run.ExitCode): $($run.Output)"
    Assert-That 'only signs in and reads' ((Get-Calls) -join '; ' -eq "POST token; GET app; GET app/submissions/$PublishedId") ((Get-Calls) -join '; ')
    Assert-That 'names the published version' ($run.Output -match '1\.2\.10\.0') $run.Output
    Assert-That 'prints no credential' (-not (Test-Leak $run.Output))
    $form = $state.Requests[0].Body
    Assert-That 'the sign-in asks for client credentials for the submission API' ($form -match 'grant_type=client_credentials' -and $form -match 'resource=https%3A%2F%2Fmanage\.devcenter\.microsoft\.com' -and $form -match [regex]::Escape("client_secret=$Secret")) $form.Replace($Secret, '<secret>')

    Write-Host 'An app without a published submission'
    Reset-StandIn
    $state.Published = $false
    $run = Invoke-Submit -Arguments $submit
    Assert-That 'ends with exit code 4' ($run.ExitCode -eq 4) "exit $($run.ExitCode): $($run.Output)"
    Assert-That 'creates nothing' (-not ((Get-Calls) -match '^POST app/submissions')) ((Get-Calls) -join '; ')

    Write-Host 'Submit'
    Reset-StandIn
    $run = Invoke-Submit -Arguments $submit
    $calls = Get-Calls
    Assert-That 'ends with exit code 0' ($run.ExitCode -eq 0) "exit $($run.ExitCode): $($run.Output)"
    Assert-That 'creates, updates, uploads, commits and asks for the outcome, in that order' (
        ($calls -join '; ') -match "^POST token; GET app; GET app/submissions/$PublishedId; POST app/submissions; PUT app/submissions/$NewId; (PUT blob block; ){2,}PUT blob list; POST app/submissions/$NewId/commit; GET app/submissions/$NewId/status; GET app/submissions/$NewId/status$") ($calls -join '; ')
    $updates = @($state.Requests.ToArray() | Where-Object { $_.Method -eq 'PUT' -and $_.Path -like "*/submissions/$NewId" })
    Assert-That 'sends exactly one update' ($updates.Count -eq 1) "$($updates.Count) update(s)"
    # Without an update there is nothing to look into; an empty one lets the checks below fail one by one instead.
    $update = if ($updates.Count -gt 0) { $updates[0].Body } else { '{"applicationPackages":[],"listings":{"en-us":{"baseListing":{"releaseNotes":null,"description":null}},"ru":{"baseListing":{"releaseNotes":null,"description":null}}},"pricing":{"priceId":null},"notesForCertification":null}' }
    $sent = $update | ConvertFrom-Json -AsHashtable
    $byStatus = $sent.applicationPackages | Group-Object { $_.fileStatus } -AsHashTable -AsString
    Assert-That 'the published packages are marked for removal' (@($byStatus['PendingDelete']).Count -eq 2 -and (@($byStatus['PendingDelete'].fileName) -join ',') -match 'old-store-x64.*old-store-arm64') ($sent.applicationPackages | ConvertTo-Json -Compress)
    Assert-That 'the new packages are listed for upload, each as its upload with symbols' ((@($byStatus['PendingUpload'].fileName) -join ',') -eq 'BetterClipboard-9.9.9-store-x64.msixupload,BetterClipboard-9.9.9-store-arm64.msixupload' -and @($byStatus['PendingUpload'] | Where-Object { $_.minimumDirectXVersion -ne 'None' -or $_.minimumSystemRam -ne 'None' }).Count -eq 0) ($sent.applicationPackages | ConvertTo-Json -Compress)
    Assert-That 'the progress line says each goes with its symbols, and nothing warns' ($run.Output -match '2 package\(s\) of version 1\.2\.11\.0, each with its symbols \(3 files for x64, 3 files for arm64\)' -and $run.Output -match 'Uploading the packages and their symbols' -and $run.Output -notmatch 'goes without its symbols') $run.Output
    Assert-That '"What''s new" is this release''s notes in English' ($sent.listings.'en-us'.baseListing.releaseNotes -ceq $expectedNotes) $sent.listings.'en-us'.baseListing.releaseNotes
    Assert-That '"What''s new" is emptied in the other languages' ($sent.listings.ru.baseListing.releaseNotes -eq '' -and $sent.listings.'zh-hans'.baseListing.releaseNotes -eq '') "ru: $($sent.listings.ru.baseListing.releaseNotes); zh-hans: $($sent.listings.'zh-hans'.baseListing.releaseNotes)"
    Assert-That 'the notes for certification are the listing kit''s, with LF line breaks' ($sent.notesForCertification -ceq $kitNotes) "$($sent.notesForCertification)"
    Assert-That 'and the progress line says so' ($run.Output -match "notes for certification from the listing kit \($($kitNotes.Length) characters\)") $run.Output
    Assert-That 'the rest goes back as it came' (
        $update.Contains('"targetPublishDate":"1601-01-01T00:00:00Z"') -and $update.Contains('"mandatoryUpdateEffectiveDate":"1601-01-01T00:00:00.0000000Z"') -and
        $sent.pricing.priceId -eq 'Free' -and $sent.listings.ru.baseListing.description -ceq 'Описание' -and
        $sent.listings.'en-us'.baseListing.description -eq 'English description') $update.Substring(0, [Math]::Min(400, $update.Length))

    $archive = Join-Path $work 'uploaded.zip'
    Assert-That 'the upload was closed with its block list' ($null -ne $state.Archive)
    if ($null -eq $state.Archive) {
        # An empty archive, so the checks of its content fail by themselves.
        [IO.Compression.ZipFile]::Open($archive, [IO.Compression.ZipArchiveMode]::Create).Dispose()
    }
    else { [IO.File]::WriteAllBytes($archive, [byte[]] $state.Archive) }
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        $names = @($zip.Entries | ForEach-Object FullName)
        Assert-That 'the upload is one archive with both uploads at its root' (($names -join ',') -eq 'BetterClipboard-9.9.9-store-x64.msixupload,BetterClipboard-9.9.9-store-arm64.msixupload') ($names -join ',')
        $same = $true
        foreach ($entry in $zip.Entries) {
            $copy = [IO.MemoryStream]::new()
            $stream = $entry.Open(); $stream.CopyTo($copy); $stream.Dispose()
            $original = [IO.File]::ReadAllBytes((Join-Path $withSymbols $entry.FullName))
            if ([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($copy.ToArray())) -ne [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($original))) { $same = $false }
        }
        Assert-That 'the uploaded packages are the built ones, byte for byte' $same
    }
    finally { $zip.Dispose() }
    Assert-That 'prints no credential and no upload address' (-not (Test-Leak $run.Output)) ($run.Output -replace [regex]::Escape($Secret), '<secret>')

    Write-Host 'A pending submission'
    Reset-StandIn
    $state.Pending = $true
    $run = Invoke-Submit -Arguments $submit
    $calls = Get-Calls
    Assert-That 'is deleted before a new one is created' ($run.ExitCode -eq 0 -and ($calls -join '; ') -match "DELETE app/submissions/$PendingId; POST app/submissions;") "exit $($run.ExitCode): $($calls -join '; ')"

    Reset-StandIn
    $state.Pending = $true
    $run = Invoke-Submit -Arguments ($submit + '-KeepPending')
    $calls = Get-Calls
    Assert-That 'stays with -KeepPending, and nothing is created (exit code 1)' ($run.ExitCode -eq 1 -and -not ($calls -match '^(DELETE|POST app/submissions)')) "exit $($run.ExitCode): $($calls -join '; ')"

    Write-Host 'A commit the Store refuses'
    Reset-StandIn
    $state.Statuses.Clear()
    [void] $state.Statuses.Add('{"status":"CommitStarted","statusDetails":{"errors":[],"warnings":[],"certificationReports":[]}}')
    [void] $state.Statuses.Add('{"status":"CommitFailed","statusDetails":{"errors":[{"code":"InvalidState","details":"The package version is too low."}],"warnings":[{"code":"ListingOptOutWarning","details":"A listing was removed."}],"certificationReports":[]}}')
    $run = Invoke-Submit -Arguments $submit
    Assert-That 'ends with exit code 1 and shows the Store''s words' ($run.ExitCode -eq 1 -and $run.Output -match 'CommitFailed' -and $run.Output -match 'The package version is too low\.' -and $run.Output -match 'A listing was removed\.') "exit $($run.ExitCode): $($run.Output)"

    Write-Host 'A version that is not higher than the published one'
    Reset-StandIn
    $state.PublishedVersion = '1.2.11.0'
    $run = Invoke-Submit -Arguments $submit
    Assert-That 'is refused before anything is created (exit code 1)' ($run.ExitCode -eq 1 -and -not ((Get-Calls) -match '^POST app/submissions') -and $run.Output -match '1\.2\.11\.0') "exit $($run.ExitCode): $((Get-Calls) -join '; ')"

    Write-Host 'Packages that are not the Store''s'
    Reset-StandIn
    $run = Invoke-Submit -Arguments @('-Version', '9.9.9', '-PackageDirectory', $wrongPublisher)
    Assert-That 'another publisher (a test-signed package) is refused without a request (exit code 2)' ($run.ExitCode -eq 2 -and $state.Requests.Count -eq 0 -and $run.Output -match 'not the Store''s package') "exit $($run.ExitCode): $($run.Output)"
    $run = Invoke-Submit -Arguments @('-Version', '9.9.9', '-PackageDirectory', $signed)
    Assert-That 'a signed package is refused without a request (exit code 2)' ($run.ExitCode -eq 2 -and $state.Requests.Count -eq 0 -and $run.Output -match 'is signed') "exit $($run.ExitCode): $($run.Output)"
    $run = Invoke-Submit -Arguments @('-Version', '9.9.8', '-PackageDirectory', $good)
    Assert-That 'a missing package is refused without a request (exit code 2)' ($run.ExitCode -eq 2 -and $state.Requests.Count -eq 0) "exit $($run.ExitCode): $($run.Output)"
    $run = Invoke-Submit -Arguments @('-Version', '9.9.9-rc.1', '-PackageDirectory', $good)
    Assert-That 'a pre-release is refused without a request (exit code 2)' ($run.ExitCode -eq 2 -and $state.Requests.Count -eq 0) "exit $($run.ExitCode): $($run.Output)"

    # A build from before symbols has no uploads: its plain packages still go, so a release never stops for them,
    # and the log says what the Store's reports will lack.
    Write-Host 'Packages without their symbols'
    Reset-StandIn
    $run = Invoke-Submit -Arguments @('-Version', '9.9.9', '-PackageDirectory', $good, '-ReleaseNotesFile', $notesFile, '-ListingKit', $kitFile)
    $uploaded = Test-Uploaded $good
    Assert-That 'the plain packages are listed, uploaded byte for byte and committed (exit code 0)' ($run.ExitCode -eq 0 -and (Get-ListedUploads) -eq 'BetterClipboard-9.9.9-store-x64.msix,BetterClipboard-9.9.9-store-arm64.msix' -and $uploaded.Names -eq (Get-ListedUploads) -and $uploaded.Same -and ((Get-Calls) -match 'commit$')) "exit $($run.ExitCode), listed $(Get-ListedUploads), uploaded $($uploaded.Names): $($run.Output)"
    Assert-That 'with a warning for each architecture, and a progress line that says so' ([regex]::Matches($run.Output, 'goes without its symbols').Count -eq 2 -and $run.Output -match 'of version 1\.2\.11\.0, without symbols,' -and $run.Output -notmatch 'and their symbols') $run.Output

    Write-Host '-NoSymbols'
    Reset-StandIn
    $run = Invoke-Submit -Arguments ($submit + '-NoSymbols')
    $uploaded = Test-Uploaded $withSymbols
    Assert-That 'sends the plain packages next to the uploads, byte for byte (exit code 0)' ($run.ExitCode -eq 0 -and (Get-ListedUploads) -eq 'BetterClipboard-9.9.9-store-x64.msix,BetterClipboard-9.9.9-store-arm64.msix' -and $uploaded.Names -eq (Get-ListedUploads) -and $uploaded.Same) "exit $($run.ExitCode), listed $(Get-ListedUploads), uploaded $($uploaded.Names): $($run.Output)"
    Assert-That 'without a warning, and the progress line names the switch' ($run.Output -notmatch 'goes without its symbols' -and $run.Output -match 'without symbols \(-NoSymbols\)') $run.Output

    # Every upload is opened before a request is made: Partner Center would refuse a broken one only after the
    # upload, with a submission left pending.
    Write-Host 'Uploads that are not a package with its symbols'
    foreach ($case in @(
            @{ Name = 'without its symbols inside'; Folder = (New-UploadCase -Name 'upload-without-symbols' -Broken @{ WithoutSymbols = $true }); Says = 'must hold exactly BetterClipboard-9.9.9-store-x64.msix and BetterClipboard-9.9.9-store-x64.appxsym, at its root; it holds: BetterClipboard-9.9.9-store-x64.msix.' },
            @{ Name = 'with a stray file'; Folder = (New-UploadCase -Name 'upload-stray' -Broken @{ Extra = $true }); Says = 'it holds: BetterClipboard-9.9.9-store-x64.msix, BetterClipboard-9.9.9-store-x64.appxsym, readme.txt.' },
            @{ Name = 'made for another name'; Folder = (New-UploadCase -Name 'upload-renamed' -Renamed); Says = 'it holds: BetterClipboard-9.9.8-store-x64.msix, BetterClipboard-9.9.8-store-x64.appxsym.' },
            @{ Name = 'whose symbols hold no symbol file'; Folder = (New-UploadCase -Name 'upload-empty-symbols' -Broken @{ SymbolFiles = @() }); Says = 'holds no symbol files' },
            @{ Name = 'whose symbols hold other files'; Folder = (New-UploadCase -Name 'upload-other-symbols' -Broken @{ SymbolFiles = @('BetterClipboard.pdb', 'notes.txt', 'sub/bclip.pdb') }); Says = 'holds more than symbol files at its root: notes.txt, sub/bclip.pdb.' },
            @{ Name = 'whose symbols are no ZIP'; Folder = (New-UploadCase -Name 'upload-symbols-text' -Broken @{ SymbolsNotZip = $true }); Says = 'is not a ZIP archive of symbol files' },
            @{ Name = 'that is no ZIP'; Folder = (New-UploadCase -Name 'upload-text' -NotZip); Says = 'BetterClipboard-9.9.9-store-x64.msixupload is not a ZIP archive' },
            @{ Name = 'holding a package of another publisher'; Folder = (New-UploadCase -Name 'upload-wrong-publisher' -Publisher 'CN=BetterClipboard Test Package (not for distribution)'); Says = 'BetterClipboard-9.9.9-store-x64.msixupload is not the Store''s package' }
        )) {
        Reset-StandIn
        $run = Invoke-Submit -Arguments @('-Version', '9.9.9', '-PackageDirectory', $case.Folder, '-ReleaseNotesFile', $notesFile, '-ListingKit', $kitFile)
        Assert-That "an upload $($case.Name) is refused without a request (exit code 2)" ($run.ExitCode -eq 2 -and $state.Requests.Count -eq 0 -and $run.Output.Contains($case.Says)) "exit $($run.ExitCode): $($run.Output)"
    }
    Reset-StandIn
    $run = Invoke-Submit -Arguments @('-Version', '9.9.9', '-PackageDirectory', (Join-Path $work 'upload-without-symbols'), '-ReleaseNotesFile', $notesFile, '-ListingKit', $kitFile, '-NoSymbols')
    Assert-That 'and -NoSymbols still sends that folder''s plain packages (exit code 0)' ($run.ExitCode -eq 0 -and (Get-ListedUploads) -eq 'BetterClipboard-9.9.9-store-x64.msix,BetterClipboard-9.9.9-store-arm64.msix') "exit $($run.ExitCode): $($run.Output)"

    Write-Host 'Draft'
    Reset-StandIn
    $run = Invoke-Submit -Arguments ($submit + @('-Mode', 'Draft'))
    $calls = Get-Calls
    Assert-That 'uploads and does not commit' ($run.ExitCode -eq 0 -and ($calls -contains 'PUT blob list') -and -not ($calls -match 'commit$')) "exit $($run.ExitCode): $($calls -join '; ')"

    # The submission the Store makes is a copy of the published one, notes for certification included, and those may
    # describe an older version (for BetterClipboard the field is empty: the testers read a product page the API does
    # not show). The kit's notes replace them.
    Write-Host 'Notes for certification'
    Reset-StandIn
    $run = Invoke-Submit -Arguments @('-Mode', 'Check', '-ListingKit', $kitFile)
    Assert-That 'Check says when the published notes are not the kit''s, by their lengths' ($run.ExitCode -eq 0 -and $run.Output -match "the published ones \(16 characters\) are not the listing kit's \($($kitNotes.Length) characters\)" -and -not $run.Output.Contains('BC-TEST notes')) $run.Output
    Reset-StandIn
    $run = Invoke-Submit -Arguments @('-Mode', 'Check', '-ListingKit', $kitSame)
    Assert-That 'and when they are the same' ($run.ExitCode -eq 0 -and $run.Output -match 'Notes for certification: the published ones are the listing kit''s') $run.Output
    # The real Store's answer for BetterClipboard: the published submission's field is empty, because the notes the
    # testers read are on the product's Additional Testing Information page.
    Reset-StandIn
    $state.PublishedNotes = ''
    $run = Invoke-Submit -Arguments @('-Mode', 'Check', '-ListingKit', $kitFile)
    Assert-That 'and when the published submission holds none, it names the page testers read, to keep by hand' ($run.ExitCode -eq 0 -and $run.Output -match 'the published submission holds none' -and $run.Output -match 'Additional Testing Information page') $run.Output
    Reset-StandIn
    $state.PublishedNotes = ''
    $run = Invoke-Submit -Arguments $submit
    $sent = Get-SentSubmission
    Assert-That 'and a submission still sends the kit''s notes then' ($run.ExitCode -eq 0 -and $null -ne $sent -and $sent.notesForCertification -ceq $kitNotes) "exit $($run.ExitCode): $($run.Output)"

    Reset-StandIn
    $run = Invoke-Submit -Arguments ($submit + '-KeepCertificationNotes')
    $sent = Get-SentSubmission
    Assert-That '-KeepCertificationNotes sends the published notes back unchanged' ($run.ExitCode -eq 0 -and $null -ne $sent -and $sent.notesForCertification -ceq 'keep these notes' -and $run.Output -match 'notes for certification kept as published') "exit $($run.ExitCode): $($run.Output)"

    Reset-StandIn
    $run = Invoke-Submit -Arguments @('-Version', '9.9.9', '-PackageDirectory', $good, '-ReleaseNotesFile', $notesFile)
    $sent = Get-SentSubmission
    $real = (Get-Content -LiteralPath $realKit -Raw -Encoding utf8) -replace "`r`n?", "`n"
    $realSent = if ($null -ne $sent -and $sent.notesForCertification) { [string] $sent.notesForCertification } else { '' }
    Assert-That 'without -ListingKit, the repository''s own kit is read: its block is what is sent' ($run.ExitCode -eq 0 -and $realSent.Length -gt 200 -and $real.Contains("``````text`n$realSent`n``````")) "exit $($run.ExitCode), $($realSent.Length) characters sent"

    foreach ($case in @(
            @{ Name = 'a kit without notes for certification'; Kit = $kitWithout; Says = 'has no notes for certification' },
            @{ Name = 'notes over 2,000 characters with line breaks counted as two'; Kit = $kitLong; Says = 'have 2003 characters with every line break counted as two; Partner Center takes at most 2000' },
            @{ Name = 'a kit that does not exist'; Kit = $kitMissing; Says = 'The listing kit does not exist' }
        )) {
        Reset-StandIn
        $run = Invoke-Submit -Arguments @('-Version', '9.9.9', '-PackageDirectory', $good, '-ReleaseNotesFile', $notesFile, '-ListingKit', $case.Kit)
        Assert-That "$($case.Name) is refused without a request (exit code 2)" ($run.ExitCode -eq 2 -and $state.Requests.Count -eq 0 -and $run.Output.Contains($case.Says)) "exit $($run.ExitCode): $($run.Output)"
    }
    Reset-StandIn
    $run = Invoke-Submit -Arguments @('-Mode', 'Check', '-ListingKit', $kitWithout)
    Assert-That 'Check reads the kit too, and refuses a broken one before signing in (exit code 2)' ($run.ExitCode -eq 2 -and $state.Requests.Count -eq 0) "exit $($run.ExitCode): $($run.Output)"
    Reset-StandIn
    $run = Invoke-Submit -Arguments @('-Mode', 'Check', '-ListingKit', '')
    Assert-That 'an empty -ListingKit is refused, not taken as "keep the published notes" (exit code 2)' ($run.ExitCode -eq 2 -and $state.Requests.Count -eq 0 -and $run.Output -match '-ListingKit is empty') "exit $($run.ExitCode): $($run.Output)"

    # The workflows run the script in their own PowerShell and read $LASTEXITCODE; every ending must reach them.
    Write-Host 'In the caller''s PowerShell, as the workflows run it'
    Reset-StandIn
    $run = Invoke-Submit -Arguments @('-Mode', 'Check') -InProcess
    Assert-That 'Check ends with $LASTEXITCODE 0' ($run.ExitCode -eq 0 -and ((Get-Calls) -join '; ') -eq "POST token; GET app; GET app/submissions/$PublishedId") "LASTEXITCODE $($run.ExitCode): $((Get-Calls) -join '; ')"
    Reset-StandIn
    $run = Invoke-Submit -Arguments ($submit + @('-Mode', 'Draft')) -InProcess
    $calls = Get-Calls
    Assert-That 'Draft ends with $LASTEXITCODE 0, uploaded and not committed' ($run.ExitCode -eq 0 -and ($calls -contains 'PUT blob list') -and -not ($calls -match 'commit$')) "LASTEXITCODE $($run.ExitCode): $($calls -join '; ')"
    Reset-StandIn
    $run = Invoke-Submit -Arguments $submit -InProcess
    Assert-That 'Submit ends with $LASTEXITCODE 0, committed' ($run.ExitCode -eq 0 -and ((Get-Calls) -match 'commit$')) "LASTEXITCODE $($run.ExitCode): $((Get-Calls) -join '; ')"
    # Write-Host and warnings take other streams here than in a new pwsh; none may carry a secret or the upload key.
    Assert-That 'prints no credential and no upload address in the caller''s PowerShell either' ($run.Output -match '==> ' -and -not (Test-Leak $run.Output)) ($run.Output -replace [regex]::Escape($Secret), '<secret>')
    Reset-StandIn
    $run = Invoke-Submit -Arguments $submit -NoCredentials -InProcess
    Assert-That 'no credentials end with $LASTEXITCODE 3, without a request' ($run.ExitCode -eq 3 -and $state.Requests.Count -eq 0) "LASTEXITCODE $($run.ExitCode): $($run.Output)"
    Reset-StandIn
    $state.Published = $false
    $run = Invoke-Submit -Arguments $submit -InProcess
    Assert-That 'an app without a published submission ends with $LASTEXITCODE 4' ($run.ExitCode -eq 4) "LASTEXITCODE $($run.ExitCode): $($run.Output)"

    Write-Host 'An address that is not the Store''s'
    Reset-StandIn
    $run = Invoke-Submit -Arguments ($submit + @('-ApiBaseUri', 'http://example.com'))
    Assert-That 'plain http to another computer is refused without a request (exit code 2)' ($run.ExitCode -eq 2 -and $state.Requests.Count -eq 0) "exit $($run.ExitCode): $($run.Output)"

    Write-Host 'A sign-in that fails'
    Reset-StandIn
    $state.TokenFails = $true
    $run = Invoke-Submit -Arguments @('-Mode', 'Check')
    Assert-That 'ends with exit code 1, names the service''s error code, and prints no credential' ($run.ExitCode -eq 1 -and $run.Output -match 'invalid_client' -and -not (Test-Leak $run.Output) -and $run.Output -notmatch 'Trace ID') "exit $($run.ExitCode): $($run.Output -replace [regex]::Escape($Secret), '<secret>')"

    Write-Host 'An upload block that fails once'
    Reset-StandIn
    $state.FailBlocks = 1
    $run = Invoke-Submit -Arguments $submit
    $whole = $state.Archive
    Assert-That 'is sent again, and the archive arrives whole' ($run.ExitCode -eq 0 -and $null -ne $whole -and $whole.Length -eq (Get-Item -LiteralPath $archive).Length) "exit $($run.ExitCode): $($run.Output)"

    Write-Host 'Release notes in other languages'
    Reset-StandIn
    $run = Invoke-Submit -Arguments ($submit + @('-TranslatedNotesDirectory', $translatedDirectory))
    $sent = Get-SentSubmission
    Assert-That 'ends with exit code 0' ($run.ExitCode -eq 0 -and $null -ne $sent) "exit $($run.ExitCode): $($run.Output)"
    if ($null -ne $sent) {
        Assert-That 'the Chinese listing gets the Chinese notes, shortened by Chinese punctuation' ($sent.listings.'zh-hans'.baseListing.releaseNotes -ceq $expectedChineseNotes) $sent.listings.'zh-hans'.baseListing.releaseNotes
        Assert-That 'the English listing keeps the English notes' ($sent.listings.'en-us'.baseListing.releaseNotes -ceq $expectedNotes) $sent.listings.'en-us'.baseListing.releaseNotes
        Assert-That 'a language without notes is still emptied' ($sent.listings.ru.baseListing.releaseNotes -eq '') $sent.listings.ru.baseListing.releaseNotes
    }
    Assert-That 'the progress line names each language''s length' ($run.Output -match "$($expectedChineseNotes.Length) in zh-hans" -and $run.Output -match "$($expectedNotes.Length) in en-us") $run.Output
    $russianOnly = Join-Path $work 'translated-ru'
    New-Item -ItemType Directory -Path $russianOnly -Force | Out-Null
    Copy-Item -LiteralPath $chineseNotesFile -Destination (Join-Path $russianOnly 'fr.md')
    Reset-StandIn
    $run = Invoke-Submit -Arguments ($submit + @('-TranslatedNotesDirectory', $russianOnly))
    Assert-That 'notes in a language the listing lacks are not sent, with a warning' ($run.ExitCode -eq 0 -and $run.Output -match "has no language 'fr'") $run.Output
    $badName = Join-Path $work 'translated-bad'
    New-Item -ItemType Directory -Path $badName -Force | Out-Null
    Copy-Item -LiteralPath $chineseNotesFile -Destination (Join-Path $badName 'zh_Hans.md')
    Reset-StandIn
    $run = Invoke-Submit -Arguments ($submit + @('-TranslatedNotesDirectory', $badName))
    Assert-That 'a file not named by a catalog tag is refused without a request (exit code 2)' ($run.ExitCode -eq 2 -and $state.Requests.Count -eq 0) "exit $($run.ExitCode): $($run.Output)"
    Reset-StandIn
    $run = Invoke-Submit -Arguments ($submit + @('-TranslatedNotesDirectory', (Join-Path $work 'no-such-folder')))
    Assert-That 'a folder that does not exist is refused without a request (exit code 2)' ($run.ExitCode -eq 2 -and $state.Requests.Count -eq 0) "exit $($run.ExitCode): $($run.Output)"

    Write-Host 'Release notes for "What''s new"'
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($Script, [ref] $null, [ref] $null)
    $definition = $ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'ConvertTo-StoreNotes' }, $true)[0]
    . ([scriptblock]::Create($definition.Extent.Text))
    $markdown = Get-Content -LiteralPath $notesFile -Raw -Encoding utf8
    Assert-That 'the title, the install command, the table and the signing note are left out; leads keep their first sentence' ((ConvertTo-StoreNotes -Markdown $markdown) -ceq $expectedNotes) (ConvertTo-StoreNotes -Markdown $markdown)
    Assert-That 'too long: the lead-ins alone' ((ConvertTo-StoreNotes -Markdown $markdown -Limit 40) -ceq "• A new tab.`n• Fixed.") (ConvertTo-StoreNotes -Markdown $markdown -Limit 40)
    $cut = ConvertTo-StoreNotes -Markdown $markdown -Limit 16
    Assert-That 'still too long: whole lines that fit, then an ellipsis, never over the limit' ($cut -ceq "• A new tab.`n…" -and $cut.Length -le 16) $cut
    Assert-That 'notes with nothing to say give nothing' ((ConvertTo-StoreNotes -Markdown "BetterClipboard 1.2.3`n`n| a | b |`n|---|---|") -eq '') (ConvertTo-StoreNotes -Markdown "BetterClipboard 1.2.3`n`n| a | b |`n|---|---|")
    $many = "BetterClipboard 1.2.3`n`n" + ((1..80 | ForEach-Object { "**Change number $_.** This is the sentence of change $_ and it goes on for a while to take room." }) -join "`n`n")
    $long = ConvertTo-StoreNotes -Markdown $many
    Assert-That 'eighty changes still fit the Store''s 1,500 characters' ($long.Length -le 1500 -and $long.Length -gt 1000 -and $long.StartsWith('• Change number 1.')) "$($long.Length) characters"
    $windows = ConvertTo-StoreNotes -Markdown "BetterClipboard 1.2.3`r`n`r`n**One.** First.`r`n- detail`r`n`r`n**Two.** Second."
    Assert-That 'Windows line endings read the same' ($windows -ceq "• One. First.`n• Two. Second.") $windows
    $chineseMarkdown = Get-Content -LiteralPath $chineseNotesFile -Raw -Encoding utf8
    $chinese = ConvertTo-StoreNotes -Markdown $chineseMarkdown -Language 'zh-Hans'
    Assert-That 'Chinese: a sentence ends at 。, the lead and its sentence join without a blank, the fixes are counted' ($chinese -ceq $expectedChineseNotes) $chinese
    $chineseShort = ConvertTo-StoreNotes -Markdown $chineseMarkdown -Language 'zh-Hans' -Limit 20
    Assert-That 'Chinese, too long: the lead-ins alone, the fixes'' one ending with 。' ($chineseShort -ceq "• 新标签页。`n• 修复。") $chineseShort
    $chineseColon = ConvertTo-StoreNotes -Markdown "BetterClipboard 1.2.3`n`n**四个选择**有以下几种：`n- 一`n- 二" -Language 'zh-Hans'
    Assert-That 'Chinese: a lead without a stop gets 。, a sentence that introduces bullets ends with 。' ($chineseColon -ceq "• 四个选择。有以下几种。") $chineseColon
    $englishRules = ConvertTo-StoreNotes -Markdown $chineseMarkdown
    Assert-That 'Chinese notes read with the English rules keep the old, wrong shape (the language matters)' ($englishRules -cne $expectedChineseNotes) $englishRules
}
finally {
    $listener.Stop()
    try { [void] $runner.EndInvoke($handle) } catch { }
    $runner.Dispose()
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host ''
if ($script:failures -gt 0) {
    Write-Host "$($script:failures) of $($script:checks) checks failed." -ForegroundColor Red
    exit 1
}
Write-Host "submit-store.ps1 does what the Store's submission API asks: $($script:checks) checks passed."
exit 0
