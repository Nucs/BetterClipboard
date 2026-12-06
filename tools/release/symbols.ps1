<#
.SYNOPSIS
    Reads which debug symbols a .NET assembly asks for, and which assembly a symbol file was made for, so a release can
    prove that every symbol file it ships or uploads belongs to the binary next to it.

.DESCRIPTION
    Dot-sourced by package.ps1 (the release zips) and package-msix.ps1 (the Microsoft Store packages and their symbol
    upload); it defines functions and runs nothing.

    Why it exists. A crash or hang report, a debugger and the app's own log can only name a method's file and line, or a
    native frame's method, with symbols that were made for exactly the binary that ran. A symbol file built a moment
    later, by another build of the same commit, or for the other architecture, looks right and is silently ignored by
    every tool. Windows matches the two by an identity both carry: the binary's debug directory holds a CodeView entry
    (a GUID, an age and the symbol file's name), and the symbol file holds the same GUID and age. This script reads both
    sides and compares them, so a mismatch fails the build instead of a crash report months later.

    Two kinds of symbol file come out of a ReadyToRun publish (the app and bclip are published precompiled, CLAUDE.md
    §2.53):

      Portable PDB (<name>.pdb): the compiler's, with every method's source file and lines. .NET reads it at run time,
      so an exception's stack trace in the app's log carries "in <file>:line N". Matched by the CodeView entry whose
      minor version is 0x504D ("PM"): its GUID is the first 16 bytes of the PDB's id, its age is 1, and the debug
      directory entry's time stamp is the id's last 4 bytes.

      Native PDB (<name>.ni.pdb, an MSF 7.00 file): crossgen2's, with -p:PublishReadyToRunEmitSymbols=true, describing
      the precompiled native code. What Windows' own tools (the Store's crash analysis among them) read for a frame in
      that code. Matched by the image's other CodeView entry: GUID and age equal the PDB info stream's.

    Reads bytes only: no System.Reflection.Metadata (absent from Windows PowerShell 5.1, which package-msix.ps1 supports),
    no DbgHelp. The formats are public: the PE/COFF specification (debug directory, CodeView "RSDS"), the Portable PDB
    specification (dotnet/runtime, PortablePdb-Metadata.md) and LLVM's description of the MSF and PDB info streams.

.NOTES
    Windows PowerShell 5.1 and PowerShell 7. Every function throws on input it cannot read, naming the file.
#>

function Get-SymbolBytes {
    <#
    .SYNOPSIS
        Whole content of a file, or of an entry inside a zip-based package (.msix, .appxsym), as bytes.
    .DESCRIPTION
        A package's entries are compressed; their bytes are what the comparison needs, so an entry is read into memory
        (the largest binary of the app is about 30 MB). Entry names in a package are percent-encoded and use "/": the
        name given here is matched after decoding, without regard to case or slash direction.
    .PARAMETER Path
        A file, or the package that holds the entry.
    .PARAMETER EntryName
        The entry's name inside the package (for example BetterClipboard.dll). Leave out to read the file itself.
    .OUTPUTS
        System.Byte[].
    .NOTES
        Throws when the file or the entry is missing.
    #>
    param(
        [Parameter(Mandatory = $true)] [string] $Path,
        [string] $EntryName
    )

    # The leading comma returns the array as one object: without it PowerShell would hand the caller its bytes one by one.
    if (-not $EntryName) {
        return , [IO.File]::ReadAllBytes($Path)
    }

    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $wanted = $EntryName.Replace('\', '/')
        $entry = $zip.Entries | Where-Object { [Uri]::UnescapeDataString($_.FullName) -ieq $wanted } | Select-Object -First 1
        if (-not $entry) { throw "$Path holds no $EntryName." }

        $stream = $entry.Open()
        $memory = New-Object IO.MemoryStream
        try {
            $stream.CopyTo($memory)
            return , $memory.ToArray()
        }
        finally {
            $memory.Dispose()
            $stream.Dispose()
        }
    }
    finally {
        $zip.Dispose()
    }
}

function Get-ImageCodeViews {
    <#
    .SYNOPSIS
        The CodeView entries of a PE image's debug directory: which symbol files the image asks for.
    .DESCRIPTION
        Walks the image's headers to its debug directory (data directory 6), maps its file offset through the section
        table, and decodes every CodeView entry (type 2, "RSDS"). A ReadyToRun image usually has two: the portable PDB
        of the IL it was compiled from, and the native PDB of its precompiled code. An image without a debug directory
        returns nothing.
    .PARAMETER Bytes
        The image's bytes (Get-SymbolBytes).
    .PARAMETER Name
        The image's name, for the error messages.
    .OUTPUTS
        PSCustomObject per entry: Guid ([guid]), Age ([uint32]), Path (the symbol file name as written, UTF-8),
        FileName (its last path segment), Stamp (the entry's TimeDateStamp, [uint32]), Major and Minor ([uint16]), and
        Portable ([bool], minor version 0x504D: a portable PDB).
    .NOTES
        Throws when the bytes are not a PE image or a structure points outside them.
    #>
    # $Bytes is not declared mandatory on purpose: Windows PowerShell 5.1 walks every element of a mandatory array to look
    # for nulls, which took half a second per 26 MB image (21 s for one package's symbols, against 0.4 s in PowerShell 7).
    param(
        [byte[]] $Bytes,
        [Parameter(Mandatory = $true)] [string] $Name
    )

    if ($null -eq $Bytes) { throw "$Name has no bytes to read." }
    if ($Bytes.Length -lt 64 -or $Bytes[0] -ne 0x4D -or $Bytes[1] -ne 0x5A) { throw "$Name is not a PE image (no MZ header)." }
    $pe = [BitConverter]::ToInt32($Bytes, 0x3C)
    if ($pe -lt 0 -or $pe + 24 -gt $Bytes.Length -or [BitConverter]::ToUInt32($Bytes, $pe) -ne 0x00004550) {
        throw "$Name is not a PE image (no PE signature)."
    }

    # The COFF header follows the 4-byte signature; the optional header follows the COFF header's 20 bytes.
    $sectionCount = [BitConverter]::ToUInt16($Bytes, $pe + 6)
    $optionalSize = [BitConverter]::ToUInt16($Bytes, $pe + 20)
    $optional = $pe + 24
    $magic = [BitConverter]::ToUInt16($Bytes, $optional)
    $directories = switch ($magic) {
        0x10B { $optional + 96 }   # PE32
        0x20B { $optional + 112 }  # PE32+
        default { throw "$Name has an optional header of an unknown kind (magic 0x$('{0:X}' -f $magic))." }
    }

    $directoryCount = [BitConverter]::ToUInt32($Bytes, $directories - 4)
    if ($directoryCount -le 6) { return @() }
    $debugRva = [BitConverter]::ToUInt32($Bytes, $directories + 6 * 8)
    $debugSize = [BitConverter]::ToUInt32($Bytes, $directories + 6 * 8 + 4)
    if ($debugRva -eq 0 -or $debugSize -eq 0) { return @() }

    # The directory is addressed by RVA; the section that holds it says where that is in the file.
    $sections = $optional + $optionalSize
    $debugOffset = -1
    for ($i = 0; $i -lt $sectionCount; $i++) {
        $section = $sections + 40 * $i
        $virtualSize = [BitConverter]::ToUInt32($Bytes, $section + 8)
        $virtualAddress = [BitConverter]::ToUInt32($Bytes, $section + 12)
        $rawSize = [BitConverter]::ToUInt32($Bytes, $section + 16)
        $rawPointer = [BitConverter]::ToUInt32($Bytes, $section + 20)
        $span = [Math]::Max($virtualSize, $rawSize)
        if ($debugRva -ge $virtualAddress -and $debugRva -lt $virtualAddress + $span) {
            $debugOffset = [int64] $debugRva - $virtualAddress + $rawPointer
            break
        }
    }
    if ($debugOffset -lt 0 -or $debugOffset + $debugSize -gt $Bytes.Length) {
        throw "$Name has a debug directory outside its sections."
    }

    $found = @()
    for ($entry = [int] $debugOffset; $entry + 28 -le $debugOffset + $debugSize; $entry += 28) {
        if ([BitConverter]::ToUInt32($Bytes, $entry + 12) -ne 2) { continue }   # only CodeView entries name a PDB

        $dataSize = [BitConverter]::ToUInt32($Bytes, $entry + 16)
        $dataOffset = [BitConverter]::ToUInt32($Bytes, $entry + 24)
        if ($dataSize -lt 24 -or [int64] $dataOffset + $dataSize -gt $Bytes.Length -or
            [BitConverter]::ToUInt32($Bytes, $dataOffset) -ne 0x53445352) {
            throw "$Name has a CodeView entry that is not a readable RSDS record."
        }

        $guidBytes = New-Object byte[] 16
        [Array]::Copy($Bytes, $dataOffset + 4, $guidBytes, 0, 16)
        # The name runs to its NUL; the record's size bounds it if the NUL is missing.
        $nameStart = $dataOffset + 24
        $nameEnd = [Array]::IndexOf($Bytes, [byte] 0, $nameStart, $dataSize - 24)
        if ($nameEnd -lt 0) { $nameEnd = $dataOffset + $dataSize }
        $path = [Text.Encoding]::UTF8.GetString($Bytes, $nameStart, $nameEnd - $nameStart)
        $minor = [BitConverter]::ToUInt16($Bytes, $entry + 10)
        $found += [pscustomobject] @{
            Guid     = [guid]::new($guidBytes)
            Age      = [BitConverter]::ToUInt32($Bytes, $dataOffset + 20)
            Path     = $path
            FileName = ($path -split '[\\/]')[-1]
            Stamp    = [BitConverter]::ToUInt32($Bytes, $entry + 4)
            Major    = [BitConverter]::ToUInt16($Bytes, $entry + 8)
            Minor    = $minor
            Portable = ($minor -eq 0x504D)
        }
    }

    return $found
}

function Get-PdbIdentity {
    <#
    .SYNOPSIS
        The identity a symbol file carries: its kind, GUID and age (and a portable PDB's time stamp).
    .DESCRIPTION
        A portable PDB starts with the metadata signature "BSJB"; its #Pdb stream begins with the 20-byte PDB id (GUID,
        then time stamp), and its age is always 1. An MSF 7.00 file (a Windows PDB, as crossgen2 writes) keeps the
        identity in stream 1, the PDB info stream (version, signature, age, GUID), whose blocks the stream directory
        lists; the directory itself sits in the blocks the superblock's block map names.
    .PARAMETER Bytes
        The symbol file's bytes.
    .PARAMETER Name
        Its name, for the error messages.
    .OUTPUTS
        PSCustomObject: Kind ('Portable' or 'Msf'), Guid ([guid]), Age ([uint32]), Stamp ([uint32], portable only, else 0).
    .NOTES
        Throws when the file is neither kind, or a structure points outside it.
    #>
    # Not mandatory, for Windows PowerShell 5.1's speed (see Get-ImageCodeViews).
    param(
        [byte[]] $Bytes,
        [Parameter(Mandatory = $true)] [string] $Name
    )

    if ($null -eq $Bytes) { throw "$Name has no bytes to read." }
    if ($Bytes.Length -ge 16 -and [BitConverter]::ToUInt32($Bytes, 0) -eq 0x424A5342) {
        # Metadata root: signature, versions, reserved, then the version string's length (padded to 4) and the string.
        $versionLength = [BitConverter]::ToInt32($Bytes, 12)
        $offset = 16 + $versionLength + 2   # past the version string and the flags
        $streamCount = [BitConverter]::ToUInt16($Bytes, $offset)
        $offset += 2
        for ($i = 0; $i -lt $streamCount; $i++) {
            if ($offset + 8 -gt $Bytes.Length) { break }
            $streamOffset = [BitConverter]::ToUInt32($Bytes, $offset)
            $nameStart = $offset + 8
            $nameEnd = [Array]::IndexOf($Bytes, [byte] 0, $nameStart)
            if ($nameEnd -lt 0) { break }
            $streamName = [Text.Encoding]::ASCII.GetString($Bytes, $nameStart, $nameEnd - $nameStart)
            # A stream header's name is NUL-terminated and padded to a multiple of 4 bytes.
            $offset = $nameStart + ((($nameEnd - $nameStart) + 4) -band -bnot 3)
            if ($streamName -ceq '#Pdb') {
                if ([int64] $streamOffset + 20 -gt $Bytes.Length) { break }
                $guidBytes = New-Object byte[] 16
                [Array]::Copy($Bytes, $streamOffset, $guidBytes, 0, 16)
                return [pscustomobject] @{
                    Kind  = 'Portable'
                    Guid  = [guid]::new($guidBytes)
                    Age   = [uint32] 1
                    Stamp = [BitConverter]::ToUInt32($Bytes, $streamOffset + 16)
                }
            }
        }

        throw "$Name is a portable PDB without a readable #Pdb stream."
    }

    $msfMagic = [Text.Encoding]::ASCII.GetBytes("Microsoft C/C++ MSF 7.00`r`n") + @([byte] 0x1A, [byte] 0x44, [byte] 0x53, [byte] 0, [byte] 0, [byte] 0)
    $isMsf = $Bytes.Length -ge 56
    for ($i = 0; $isMsf -and $i -lt $msfMagic.Length; $i++) {
        if ($Bytes[$i] -ne $msfMagic[$i]) { $isMsf = $false }
    }
    if (-not $isMsf) { throw "$Name is neither a portable PDB nor an MSF 7.00 PDB." }

    $blockSize = [BitConverter]::ToUInt32($Bytes, 32)
    $directoryBytes = [BitConverter]::ToUInt32($Bytes, 44)
    $blockMap = [BitConverter]::ToUInt32($Bytes, 52)
    if ($blockSize -lt 512 -or ($blockSize -band ($blockSize - 1)) -ne 0) { throw "$Name has an MSF block size of $blockSize." }

    # The block map lists the directory's blocks; the directory is those blocks, in order, cut to its size.
    $directoryBlocks = [int] [Math]::Ceiling($directoryBytes / [double] $blockSize)
    $directory = New-Object byte[] $directoryBytes
    for ($i = 0; $i -lt $directoryBlocks; $i++) {
        $mapEntry = [int64] $blockMap * $blockSize + 4 * $i
        if ($mapEntry + 4 -gt $Bytes.Length) { throw "$Name has an MSF block map outside the file." }
        $block = [int64] [BitConverter]::ToUInt32($Bytes, $mapEntry) * $blockSize
        $count = [int] [Math]::Min($blockSize, $directoryBytes - $i * $blockSize)
        if ($block + $count -gt $Bytes.Length) { throw "$Name has an MSF directory block outside the file." }
        [Array]::Copy($Bytes, $block, $directory, $i * $blockSize, $count)
    }

    # The directory: the stream count, every stream's size, then every stream's block list in turn.
    $streamCount = [BitConverter]::ToUInt32($directory, 0)
    if ($streamCount -lt 2) { throw "$Name has no PDB info stream." }
    $sizes = @()
    for ($i = 0; $i -lt $streamCount; $i++) { $sizes += [BitConverter]::ToUInt32($directory, 4 + 4 * $i) }
    $cursor = 4 + 4 * $streamCount
    # Stream 0's blocks come first; a deleted stream (size 0xFFFFFFFF) has none.
    $streamZero = if ($sizes[0] -eq [uint32]::MaxValue) { 0 } else { [int] [Math]::Ceiling($sizes[0] / [double] $blockSize) }
    $cursor += 4 * $streamZero
    if ($sizes[1] -eq [uint32]::MaxValue -or $sizes[1] -lt 28) { throw "$Name has an empty PDB info stream." }
    $infoBlock = [int64] [BitConverter]::ToUInt32($directory, $cursor) * $blockSize
    if ($infoBlock + 28 -gt $Bytes.Length) { throw "$Name has its PDB info stream outside the file." }

    # The info stream's header (the first 28 bytes, always inside its first block): version, signature, age, GUID.
    $guidBytes = New-Object byte[] 16
    [Array]::Copy($Bytes, $infoBlock + 12, $guidBytes, 0, 16)
    return [pscustomobject] @{
        Kind  = 'Msf'
        Guid  = [guid]::new($guidBytes)
        Age   = [BitConverter]::ToUInt32($Bytes, $infoBlock + 8)
        Stamp = [uint32] 0
    }
}

function Get-SymbolMismatch {
    <#
    .SYNOPSIS
        Why a symbol file does not belong to an image, or nothing when it does.
    .DESCRIPTION
        Finds the image's CodeView entry of the symbol file's kind (a portable PDB answers the portable entry, an MSF
        PDB the other one) and compares what both carry: the file name the image asks for, the GUID, the age, and for a
        portable PDB the time stamp as well. A debugger, a crash analysis or .NET's own stack traces use the symbol
        file only when all of them agree.
    .PARAMETER ImageBytes
        The image's bytes.
    .PARAMETER ImageName
        The image's name (for the messages).
    .PARAMETER SymbolBytes
        The symbol file's bytes.
    .PARAMETER SymbolName
        The symbol file's name: compared with the name the image asks for, without regard to case.
    .OUTPUTS
        System.String: one sentence fragment saying what differs; $null when the symbol file matches.
    .NOTES
        Throws when either file cannot be read (Get-ImageCodeViews, Get-PdbIdentity).
    #>
    # The byte arrays are not mandatory, for Windows PowerShell 5.1's speed (see Get-ImageCodeViews); the functions this
    # one calls refuse a missing array.
    param(
        [byte[]] $ImageBytes,
        [Parameter(Mandatory = $true)] [string] $ImageName,
        [byte[]] $SymbolBytes,
        [Parameter(Mandatory = $true)] [string] $SymbolName
    )

    $identity = Get-PdbIdentity -Bytes $SymbolBytes -Name $SymbolName
    $wantPortable = $identity.Kind -eq 'Portable'
    $entries = @(Get-ImageCodeViews -Bytes $ImageBytes -Name $ImageName | Where-Object { $_.Portable -eq $wantPortable })
    $kind = if ($wantPortable) { 'a portable PDB' } else { 'a native (ReadyToRun) PDB' }
    if ($entries.Count -eq 0) { return "$ImageName asks for no $kind, so $SymbolName cannot be its symbols" }

    $named = @($entries | Where-Object { $_.FileName -ieq $SymbolName })
    if ($named.Count -eq 0) {
        return "$ImageName asks for $(@($entries | ForEach-Object { $_.FileName }) -join ', '), not $SymbolName"
    }

    $entry = $named[0]
    if ($entry.Guid -ne $identity.Guid -or $entry.Age -ne $identity.Age) {
        return "$SymbolName was made for another build of $ImageName (the image asks for $($entry.Guid) age $($entry.Age); the file is $($identity.Guid) age $($identity.Age))"
    }
    if ($wantPortable -and $entry.Stamp -ne $identity.Stamp) {
        return "$SymbolName has the GUID $ImageName asks for but another time stamp ($('{0:X8}' -f $identity.Stamp), the image says $('{0:X8}' -f $entry.Stamp))"
    }

    return $null
}

function Get-SymbolImageName {
    <#
    .SYNOPSIS
        The image a symbol file belongs to, by name: X.pdb and X.ni.pdb belong to X.dll.
    .DESCRIPTION
        The app's managed code is in DLLs only: BetterClipboard.exe and bclip.exe are .NET's native launchers
        (apphosts), which carry no symbols of this project, so a symbol file always names a DLL.
    .PARAMETER SymbolName
        The symbol file's name.
    .OUTPUTS
        System.String.
    #>
    param([Parameter(Mandatory = $true)] [string] $SymbolName)

    $base = if ($SymbolName -match '(?i)\.ni\.pdb$') { $SymbolName.Substring(0, $SymbolName.Length - 7) }
    else { [IO.Path]::GetFileNameWithoutExtension($SymbolName) }
    return "$base.dll"
}
