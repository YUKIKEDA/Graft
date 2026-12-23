# Verifies packed NuGet packages (.nupkg/.snupkg) under ArtifactsDir.
# Called by both .github/workflows/ci.yml and .github/workflows/pack.yml.
param(
    [string]$ArtifactsDir = "artifacts",
    [switch]$ExpectSymbols
)

$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.IO.Compression.FileSystem

function Test-ZipEntryContainsAscii {
    param(
        [Parameter(Mandatory = $true)]
        [System.IO.Compression.ZipArchiveEntry]$Entry,
        [Parameter(Mandatory = $true)]
        [string]$Needle
    )

    $stream = $Entry.Open()
    $ms = [System.IO.MemoryStream]::new()
    try {
        $stream.CopyTo($ms)
        $bytes = $ms.ToArray()
        # Code page 28591 (ISO-8859-1) works in both Windows PowerShell 5.1 and pwsh 7+.
        $text = [System.Text.Encoding]::GetEncoding(28591).GetString($bytes)
        return $text.Contains($Needle)
    }
    finally {
        $ms.Dispose()
        $stream.Dispose()
    }
}

function Read-NuspecXml {
    param(
        [Parameter(Mandatory = $true)]
        [System.IO.Compression.ZipArchive]$Zip,
        [Parameter(Mandatory = $true)]
        [string]$PackageLabel
    )

    $nuspecEntry = $Zip.Entries | Where-Object { $_.FullName -like "*.nuspec" } | Select-Object -First 1
    if ($null -eq $nuspecEntry) {
        throw "$PackageLabel package is missing .nuspec"
    }

    $reader = [System.IO.StreamReader]::new($nuspecEntry.Open())
    try {
        return [xml]$reader.ReadToEnd()
    }
    finally {
        $reader.Dispose()
    }
}

function Assert-EntryExists {
    param(
        [Parameter(Mandatory = $true)]
        [System.IO.Compression.ZipArchive]$Zip,
        [Parameter(Mandatory = $true)]
        [string]$FullName,
        [Parameter(Mandatory = $true)]
        [string]$PackageLabel
    )

    $entry = $Zip.Entries | Where-Object { $_.FullName -eq $FullName } | Select-Object -First 1
    if ($null -eq $entry) {
        throw "$PackageLabel package is missing $FullName"
    }

    return $entry
}

function Assert-Dependency {
    param(
        [Parameter(Mandatory = $true)]
        [xml]$Nuspec,
        [Parameter(Mandatory = $true)]
        [string]$PackageLabel,
        [Parameter(Mandatory = $true)]
        [string]$DependencyId
    )

    $deps = @($Nuspec.SelectNodes("//*[local-name()='dependency' and @id='$DependencyId']"))
    if ($deps.Count -eq 0) {
        throw "$PackageLabel.nuspec must declare $DependencyId as a NuGet dependency"
    }
}

function Assert-NoDependency {
    param(
        [Parameter(Mandatory = $true)]
        [xml]$Nuspec,
        [Parameter(Mandatory = $true)]
        [string]$PackageLabel,
        [Parameter(Mandatory = $true)]
        [string]$DependencyId
    )

    $deps = @($Nuspec.SelectNodes("//*[local-name()='dependency' and @id='$DependencyId']"))
    if ($deps.Count -gt 0) {
        throw "$PackageLabel.nuspec must not declare $DependencyId as a NuGet dependency"
    }
}

function Read-ZipEntryBytes {
    param(
        [Parameter(Mandatory = $true)]
        [System.IO.Compression.ZipArchiveEntry]$Entry
    )

    $stream = $Entry.Open()
    $ms = [System.IO.MemoryStream]::new()
    try {
        $stream.CopyTo($ms)
        return $ms.ToArray()
    }
    finally {
        $ms.Dispose()
        $stream.Dispose()
    }
}

function Assert-PackagePresentation {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ArtifactsPath,
        [Parameter(Mandatory = $true)]
        [string]$PackageId
    )

    $nupkg = Get-ChildItem $ArtifactsPath -Filter "*.nupkg" |
        Where-Object { $_.Name -match "^$([regex]::Escape($PackageId))\.\d" } |
        Select-Object -First 1
    if ($null -eq $nupkg) {
        throw "$PackageId nupkg was not produced in $ArtifactsPath"
    }

    $pkgZip = [System.IO.Compression.ZipFile]::OpenRead($nupkg.FullName)
    try {
        $pkgNuspec = Read-NuspecXml -Zip $pkgZip -PackageLabel $PackageId
        $iconNode = $pkgNuspec.SelectSingleNode("//*[local-name()='metadata']/*[local-name()='icon']")
        if ($null -eq $iconNode -or $iconNode.InnerText -ne "icon.png") {
            $actual = if ($null -eq $iconNode) { "<missing>" } else { $iconNode.InnerText }
            throw "$PackageId.nuspec must declare <icon>icon.png</icon> (actual: $actual)"
        }

        $readmeNode = $pkgNuspec.SelectSingleNode("//*[local-name()='metadata']/*[local-name()='readme']")
        if ($null -eq $readmeNode -or $readmeNode.InnerText -ne "README.md") {
            $actual = if ($null -eq $readmeNode) { "<missing>" } else { $readmeNode.InnerText }
            throw "$PackageId.nuspec must declare <readme>README.md</readme> (actual: $actual)"
        }

        $iconEntry = Assert-EntryExists -Zip $pkgZip -FullName "icon.png" -PackageLabel $PackageId
        $iconBytes = Read-ZipEntryBytes -Entry $iconEntry
        $pngSig = [byte[]](0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)
        if ($iconBytes.Length -lt 24) {
            throw "$PackageId icon.png is too small to be a valid PNG ($($iconBytes.Length) bytes)"
        }

        for ($i = 0; $i -lt 8; $i++) {
            if ($iconBytes[$i] -ne $pngSig[$i]) {
                throw "$PackageId icon.png does not have a valid PNG signature"
            }
        }

        $ihdr = [System.Text.Encoding]::ASCII.GetString($iconBytes, 12, 4)
        if ($ihdr -ne "IHDR") {
            throw "$PackageId icon.png is missing the leading IHDR chunk (found: $ihdr)"
        }

        $width = (([uint32]$iconBytes[16]) -shl 24) -bor (([uint32]$iconBytes[17]) -shl 16) -bor (([uint32]$iconBytes[18]) -shl 8) -bor ([uint32]$iconBytes[19])
        $height = (([uint32]$iconBytes[20]) -shl 24) -bor (([uint32]$iconBytes[21]) -shl 16) -bor (([uint32]$iconBytes[22]) -shl 8) -bor ([uint32]$iconBytes[23])
        if ($width -ne 128 -or $height -ne 128) {
            throw "$PackageId icon.png must be 128x128 (actual: ${width}x${height})"
        }

        $readmeEntry = Assert-EntryExists -Zip $pkgZip -FullName "README.md" -PackageLabel $PackageId
        $readmeBytes = Read-ZipEntryBytes -Entry $readmeEntry
        if ($readmeBytes.Length -ge 3 -and $readmeBytes[0] -eq 0xEF -and $readmeBytes[1] -eq 0xBB -and $readmeBytes[2] -eq 0xBF) {
            throw "$PackageId README.md must not contain a UTF-8 BOM"
        }

        $readmeText = [System.Text.Encoding]::UTF8.GetString($readmeBytes)
        $relativeLinks = @([regex]::Matches($readmeText, '\]\((?!https?://|#|mailto:)[^)]+\)') | ForEach-Object { $_.Value })
        if ($relativeLinks.Count -gt 0) {
            $joined = $relativeLinks -join ", "
            throw "$PackageId README.md contains relative Markdown links: $joined"
        }
    }
    finally {
        $pkgZip.Dispose()
    }
}

if (-not (Test-Path $ArtifactsDir)) {
    throw "Artifacts directory does not exist: $ArtifactsDir"
}

$resolvedArtifacts = (Resolve-Path $ArtifactsDir).Path

$allPackages = @(
    "Graft.Protocol",
    "Graft.Core",
    "Graft.Docs",
    "Graft.Docs.Skia",
    "Graft.Instrumentation",
    "Graft.Instrumentation.Analyzer",
    "Graft.Instrumentation.Wpf",
    "Graft.TestUtilities",
    "Graft.McpServer"
)
foreach ($packageId in $allPackages) {
    Assert-PackagePresentation -ArtifactsPath $resolvedArtifacts -PackageId $packageId
}

$libraryTfms = @("net8.0", "net10.0")
$wpfTargets = @(
    @{ Lib = "net8.0-windows7.0"; GraftTest = "net8.0-windows" },
    @{ Lib = "net10.0-windows7.0"; GraftTest = "net10.0-windows" }
)

function Get-BytesSha256 {
    param(
        [Parameter(Mandatory = $true)]
        [byte[]]$Bytes
    )

    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        return [System.BitConverter]::ToString($sha.ComputeHash($Bytes))
    }
    finally {
        $sha.Dispose()
    }
}

# Multi-targeted libraries (lib/net8.0 and lib/net10.0)
foreach ($packageId in @("Graft.Protocol", "Graft.Core", "Graft.TestUtilities")) {
    $libPkg = Get-ChildItem $resolvedArtifacts -Filter "*.nupkg" |
        Where-Object { $_.Name -match "^$([regex]::Escape($packageId))\.\d" } |
        Select-Object -First 1
    if ($null -eq $libPkg) {
        throw "$packageId nupkg was not produced in $resolvedArtifacts"
    }

    $libZip = [System.IO.Compression.ZipFile]::OpenRead($libPkg.FullName)
    try {
        foreach ($tfm in $libraryTfms) {
            [void](Assert-EntryExists -Zip $libZip -FullName "lib/$tfm/$packageId.dll" -PackageLabel $packageId)
        }
    }
    finally {
        $libZip.Dispose()
    }
}

# Graft.Instrumentation
$instrumentation = Get-ChildItem $resolvedArtifacts -Filter "*.nupkg" |
    Where-Object { $_.Name -match '^Graft\.Instrumentation\.\d' } |
    Select-Object -First 1
if ($null -eq $instrumentation) {
    throw "Graft.Instrumentation nupkg was not produced in $resolvedArtifacts"
}

$zip = [System.IO.Compression.ZipFile]::OpenRead($instrumentation.FullName)
try {
    foreach ($tfm in $libraryTfms) {
        $libDll = Assert-EntryExists -Zip $zip -FullName "lib/$tfm/Graft.Instrumentation.dll" -PackageLabel "Graft.Instrumentation"
        $testDll = Assert-EntryExists -Zip $zip -FullName "grafttest/$tfm/Graft.Instrumentation.dll" -PackageLabel "Graft.Instrumentation"

        if (Test-ZipEntryContainsAscii -Entry $libDll -Needle "AgentPipeServer") {
            throw "Packed lib/$tfm/Graft.Instrumentation.dll must not contain AgentPipeServer"
        }

        if (-not (Test-ZipEntryContainsAscii -Entry $testDll -Needle "AgentPipeServer")) {
            throw "Packed grafttest/$tfm/Graft.Instrumentation.dll was built without the agent"
        }
    }

    [void](Assert-EntryExists -Zip $zip -FullName "analyzers/dotnet/cs/Graft.Instrumentation.Analyzer.dll" -PackageLabel "Graft.Instrumentation")
    [void](Assert-EntryExists -Zip $zip -FullName "buildTransitive/Graft.Instrumentation.props" -PackageLabel "Graft.Instrumentation")
    [void](Assert-EntryExists -Zip $zip -FullName "buildTransitive/Graft.Instrumentation.targets" -PackageLabel "Graft.Instrumentation")

    $nuspec = Read-NuspecXml -Zip $zip -PackageLabel "Graft.Instrumentation"
    Assert-NoDependency -Nuspec $nuspec -PackageLabel "Graft.Instrumentation" -DependencyId "Graft.Instrumentation.Analyzer"
}
finally {
    $zip.Dispose()
}

# Graft.Instrumentation.Wpf
$wpf = Get-ChildItem $resolvedArtifacts -Filter "*.nupkg" |
    Where-Object { $_.Name -match '^Graft\.Instrumentation\.Wpf\.\d' } |
    Select-Object -First 1
if ($null -eq $wpf) {
    throw "Graft.Instrumentation.Wpf nupkg was not produced in $resolvedArtifacts"
}

$wpfZip = [System.IO.Compression.ZipFile]::OpenRead($wpf.FullName)
try {
    $harmonyHashes = @{}
    foreach ($target in $wpfTargets) {
        $libTfm = $target.Lib
        $testTfm = $target.GraftTest
        $wpfLibDll = Assert-EntryExists -Zip $wpfZip -FullName "lib/$libTfm/Graft.Instrumentation.Wpf.dll" -PackageLabel "Graft.Instrumentation.Wpf"
        $wpfTestDll = Assert-EntryExists -Zip $wpfZip -FullName "grafttest/$testTfm/Graft.Instrumentation.Wpf.dll" -PackageLabel "Graft.Instrumentation.Wpf"
        $harmonyEntry = Assert-EntryExists -Zip $wpfZip -FullName "grafttest/$testTfm/0Harmony.dll" -PackageLabel "Graft.Instrumentation.Wpf"
        $harmonyHashes[$testTfm] = Get-BytesSha256 -Bytes (Read-ZipEntryBytes -Entry $harmonyEntry)

        if (Test-ZipEntryContainsAscii -Entry $wpfLibDll -Needle "MessageBoxPatch") {
            throw "Packed lib/$libTfm/Graft.Instrumentation.Wpf.dll must not contain MessageBoxPatch"
        }

        if (-not (Test-ZipEntryContainsAscii -Entry $wpfTestDll -Needle "MessageBoxPatch")) {
            throw "Packed grafttest/$testTfm/Graft.Instrumentation.Wpf.dll was built without MessageBoxPatch"
        }
    }

    if ($harmonyHashes["net8.0-windows"] -eq $harmonyHashes["net10.0-windows"]) {
        throw "Packed grafttest/net8.0-windows/0Harmony.dll and grafttest/net10.0-windows/0Harmony.dll must come from their matching Lib.Harmony TFMs"
    }

    [void](Assert-EntryExists -Zip $wpfZip -FullName "analyzers/dotnet/cs/Graft.Instrumentation.Analyzer.dll" -PackageLabel "Graft.Instrumentation.Wpf")
    [void](Assert-EntryExists -Zip $wpfZip -FullName "buildTransitive/Graft.Instrumentation.Wpf.props" -PackageLabel "Graft.Instrumentation.Wpf")
    [void](Assert-EntryExists -Zip $wpfZip -FullName "buildTransitive/Graft.Instrumentation.Wpf.targets" -PackageLabel "Graft.Instrumentation.Wpf")

    $wpfNuspec = Read-NuspecXml -Zip $wpfZip -PackageLabel "Graft.Instrumentation.Wpf"
    Assert-NoDependency -Nuspec $wpfNuspec -PackageLabel "Graft.Instrumentation.Wpf" -DependencyId "Graft.Instrumentation.Analyzer"
    Assert-NoDependency -Nuspec $wpfNuspec -PackageLabel "Graft.Instrumentation.Wpf" -DependencyId "Lib.Harmony"
}
finally {
    $wpfZip.Dispose()
}

# Graft.Docs
$docs = Get-ChildItem $resolvedArtifacts -Filter "*.nupkg" |
    Where-Object { $_.Name -match '^Graft\.Docs\.\d' } |
    Select-Object -First 1
if ($null -eq $docs) {
    throw "Graft.Docs nupkg was not produced in $resolvedArtifacts"
}

$docsZip = [System.IO.Compression.ZipFile]::OpenRead($docs.FullName)
try {
    foreach ($tfm in $libraryTfms) {
        [void](Assert-EntryExists -Zip $docsZip -FullName "lib/$tfm/Graft.Docs.dll" -PackageLabel "Graft.Docs")
    }
    $docsNuspec = Read-NuspecXml -Zip $docsZip -PackageLabel "Graft.Docs"
    Assert-NoDependency -Nuspec $docsNuspec -PackageLabel "Graft.Docs" -DependencyId "SkiaSharp"
    $skiaDeps = @($docsNuspec.SelectNodes("//*[local-name()='dependency']") | Where-Object { $_.GetAttribute("id") -match '^SkiaSharp(\.|$)' })
    if ($skiaDeps.Count -gt 0) {
        $ids = ($skiaDeps | ForEach-Object { $_.GetAttribute("id") }) -join ", "
        throw "Graft.Docs.nuspec must not declare SkiaSharp dependencies ($ids)"
    }
}
finally {
    $docsZip.Dispose()
}

# Graft.Docs.Skia
$docsSkia = Get-ChildItem $resolvedArtifacts -Filter "*.nupkg" |
    Where-Object { $_.Name -match '^Graft\.Docs\.Skia\.\d' } |
    Select-Object -First 1
if ($null -eq $docsSkia) {
    throw "Graft.Docs.Skia nupkg was not produced in $resolvedArtifacts"
}

$docsSkiaZip = [System.IO.Compression.ZipFile]::OpenRead($docsSkia.FullName)
try {
    foreach ($tfm in $libraryTfms) {
        [void](Assert-EntryExists -Zip $docsSkiaZip -FullName "lib/$tfm/Graft.Docs.Skia.dll" -PackageLabel "Graft.Docs.Skia")
    }
    $docsSkiaNuspec = Read-NuspecXml -Zip $docsSkiaZip -PackageLabel "Graft.Docs.Skia"
    Assert-Dependency -Nuspec $docsSkiaNuspec -PackageLabel "Graft.Docs.Skia" -DependencyId "Graft.Docs"
    Assert-Dependency -Nuspec $docsSkiaNuspec -PackageLabel "Graft.Docs.Skia" -DependencyId "SkiaSharp"
    Assert-Dependency -Nuspec $docsSkiaNuspec -PackageLabel "Graft.Docs.Skia" -DependencyId "SkiaSharp.NativeAssets.Win32"
    Assert-Dependency -Nuspec $docsSkiaNuspec -PackageLabel "Graft.Docs.Skia" -DependencyId "SkiaSharp.NativeAssets.Linux"
}
finally {
    $docsSkiaZip.Dispose()
}

# Graft.McpServer (dotnet tool)
$mcp = Get-ChildItem $resolvedArtifacts -Filter "*.nupkg" |
    Where-Object { $_.Name -match '^Graft\.McpServer\.\d' } |
    Select-Object -First 1
if ($null -eq $mcp) {
    throw "Graft.McpServer nupkg was not produced in $resolvedArtifacts"
}

$mcpZip = [System.IO.Compression.ZipFile]::OpenRead($mcp.FullName)
try {
    [void](Assert-EntryExists -Zip $mcpZip -FullName "tools/net8.0/any/DotnetToolSettings.xml" -PackageLabel "Graft.McpServer")
    $runtimeConfigEntry = Assert-EntryExists -Zip $mcpZip -FullName "tools/net8.0/any/Graft.McpServer.runtimeconfig.json" -PackageLabel "Graft.McpServer"
    $runtimeConfig = [System.Text.Encoding]::UTF8.GetString((Read-ZipEntryBytes -Entry $runtimeConfigEntry))
    if ($runtimeConfig -notmatch '"rollForward"\s*:\s*"Major"') {
        throw "Graft.McpServer.runtimeconfig.json must specify rollForward=Major so graft-mcp runs on .NET 10-only runtimes"
    }
}
finally {
    $mcpZip.Dispose()
}

if ($ExpectSymbols) {
    # Exclude Graft.Instrumentation.Analyzer (no lib/ output) and Graft.McpServer (PackAsTool).
    foreach ($prefix in @("Graft.Protocol", "Graft.Core", "Graft.Docs", "Graft.Docs.Skia", "Graft.Instrumentation", "Graft.Instrumentation.Wpf", "Graft.TestUtilities")) {
        $snupkg = Get-ChildItem $resolvedArtifacts -Filter "*.snupkg" |
            Where-Object { $_.Name -match "^$([regex]::Escape($prefix))\.\d" } |
            Select-Object -First 1
        if ($null -eq $snupkg) {
            throw "$prefix symbol package (.snupkg) was not produced in $resolvedArtifacts"
        }
    }
}

Write-Host "Package verification succeeded for $resolvedArtifacts."
