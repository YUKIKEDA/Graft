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

if (-not (Test-Path $ArtifactsDir)) {
    throw "Artifacts directory does not exist: $ArtifactsDir"
}

$resolvedArtifacts = (Resolve-Path $ArtifactsDir).Path

# Graft.Instrumentation
$instrumentation = Get-ChildItem $resolvedArtifacts -Filter "*.nupkg" |
    Where-Object { $_.Name -match '^Graft\.Instrumentation\.\d' } |
    Select-Object -First 1
if ($null -eq $instrumentation) {
    throw "Graft.Instrumentation nupkg was not produced in $resolvedArtifacts"
}

$zip = [System.IO.Compression.ZipFile]::OpenRead($instrumentation.FullName)
try {
    $libDll = $zip.Entries |
        Where-Object { $_.Name -eq "Graft.Instrumentation.dll" -and $_.FullName -like "lib/*" } |
        Select-Object -First 1
    if ($null -eq $libDll) {
        throw "Graft.Instrumentation package is missing lib/**/Graft.Instrumentation.dll"
    }

    $testDll = Assert-EntryExists -Zip $zip -FullName "grafttest/net8.0/Graft.Instrumentation.dll" -PackageLabel "Graft.Instrumentation"
    [void](Assert-EntryExists -Zip $zip -FullName "analyzers/dotnet/cs/Graft.Instrumentation.Analyzer.dll" -PackageLabel "Graft.Instrumentation")
    [void](Assert-EntryExists -Zip $zip -FullName "buildTransitive/Graft.Instrumentation.props" -PackageLabel "Graft.Instrumentation")
    [void](Assert-EntryExists -Zip $zip -FullName "buildTransitive/Graft.Instrumentation.targets" -PackageLabel "Graft.Instrumentation")

    $nuspec = Read-NuspecXml -Zip $zip -PackageLabel "Graft.Instrumentation"
    Assert-NoDependency -Nuspec $nuspec -PackageLabel "Graft.Instrumentation" -DependencyId "Graft.Instrumentation.Analyzer"

    if (Test-ZipEntryContainsAscii -Entry $libDll -Needle "AgentPipeServer") {
        throw "Packed lib/ Graft.Instrumentation.dll must not contain AgentPipeServer"
    }

    if (-not (Test-ZipEntryContainsAscii -Entry $testDll -Needle "AgentPipeServer")) {
        throw "Packed grafttest/ Graft.Instrumentation.dll was built without the agent"
    }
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
    $wpfLibDll = $wpfZip.Entries |
        Where-Object { $_.Name -eq "Graft.Instrumentation.Wpf.dll" -and $_.FullName -like "lib/*" } |
        Select-Object -First 1
    if ($null -eq $wpfLibDll) {
        throw "Graft.Instrumentation.Wpf package is missing lib/**/Graft.Instrumentation.Wpf.dll"
    }

    $wpfTestDll = Assert-EntryExists -Zip $wpfZip -FullName "grafttest/net8.0-windows/Graft.Instrumentation.Wpf.dll" -PackageLabel "Graft.Instrumentation.Wpf"
    [void](Assert-EntryExists -Zip $wpfZip -FullName "grafttest/net8.0-windows/0Harmony.dll" -PackageLabel "Graft.Instrumentation.Wpf")
    [void](Assert-EntryExists -Zip $wpfZip -FullName "analyzers/dotnet/cs/Graft.Instrumentation.Analyzer.dll" -PackageLabel "Graft.Instrumentation.Wpf")
    [void](Assert-EntryExists -Zip $wpfZip -FullName "buildTransitive/Graft.Instrumentation.Wpf.props" -PackageLabel "Graft.Instrumentation.Wpf")
    [void](Assert-EntryExists -Zip $wpfZip -FullName "buildTransitive/Graft.Instrumentation.Wpf.targets" -PackageLabel "Graft.Instrumentation.Wpf")

    $wpfNuspec = Read-NuspecXml -Zip $wpfZip -PackageLabel "Graft.Instrumentation.Wpf"
    Assert-NoDependency -Nuspec $wpfNuspec -PackageLabel "Graft.Instrumentation.Wpf" -DependencyId "Graft.Instrumentation.Analyzer"
    Assert-NoDependency -Nuspec $wpfNuspec -PackageLabel "Graft.Instrumentation.Wpf" -DependencyId "Lib.Harmony"

    if (Test-ZipEntryContainsAscii -Entry $wpfLibDll -Needle "MessageBoxPatch") {
        throw "Packed lib/ Graft.Instrumentation.Wpf.dll must not contain MessageBoxPatch"
    }

    if (-not (Test-ZipEntryContainsAscii -Entry $wpfTestDll -Needle "MessageBoxPatch")) {
        throw "Packed grafttest/ Graft.Instrumentation.Wpf.dll was built without MessageBoxPatch"
    }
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
    [void](Assert-EntryExists -Zip $docsZip -FullName "lib/net8.0/Graft.Docs.dll" -PackageLabel "Graft.Docs")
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
    [void](Assert-EntryExists -Zip $docsSkiaZip -FullName "lib/net8.0/Graft.Docs.Skia.dll" -PackageLabel "Graft.Docs.Skia")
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
