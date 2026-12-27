# Build the Docusaurus user documentation site (GitHub Pages and offline file:// bundle).
# Usage: ./tools/build-docs.ps1 [-SkipInstall] [-SkipMermaid] [-ArchivePath <zip-path>]
param(
    [switch] $SkipInstall,
    [switch] $SkipMermaid,
    [string] $ArchivePath = ""
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$siteDir = Join-Path $repoRoot "website"
$offlineDir = Join-Path $siteDir "build-files"
$enReferenceDir = Join-Path (Join-Path (Join-Path $repoRoot "docs") "guide") "reference"
$jaReferenceDir = Join-Path (Join-Path (Join-Path (Join-Path $siteDir "i18n") "ja") "docusaurus-plugin-content-docs") "current\reference"
$generatedApiPages = @(
    "core-api.md",
    "docs-annotation-api.md",
    "instrumentation-api.md",
    "protocol-and-error-codes.md"
)

$nodeCmd = Get-Command node -ErrorAction SilentlyContinue
if ($null -eq $nodeCmd) {
    throw "Node.js 22 or later is required to build the documentation site."
}

$nodeVersion = (& node --version).Trim().TrimStart("v")
$nodeMajor = [int](($nodeVersion -split '\.')[0])
if ($nodeMajor -lt 22) {
    throw "Node.js 22 or later is required; found $nodeVersion."
}

$pnpmCmd = Get-Command pnpm -ErrorAction SilentlyContinue
$useCorepack = $false
if ($null -eq $pnpmCmd) {
    $corepackCmd = Get-Command corepack -ErrorAction SilentlyContinue
    if ($null -eq $corepackCmd) {
        throw "pnpm (or corepack) is required to build the documentation site."
    }
    $useCorepack = $true
}

function Invoke-Pnpm {
    param([string[]] $Arguments)
    if ($useCorepack) {
        & corepack pnpm @Arguments
    }
    else {
        & pnpm @Arguments
    }
    if ($LASTEXITCODE -ne 0) {
        throw "pnpm $($Arguments -join ' ') failed with exit code $LASTEXITCODE."
    }
}

Push-Location $siteDir
try {
    if (-not $SkipInstall) {
        Invoke-Pnpm -Arguments @("install", "--frozen-lockfile")
    }

    $previousForFiles = $env:GRAFT_SITE_FOR_FILES
    $previousFileLocale = $env:GRAFT_SITE_LOCALE
    $stagedJaFiles = @()
    try {
        New-Item -ItemType Directory -Force -Path $jaReferenceDir | Out-Null
        foreach ($page in $generatedApiPages) {
            $sourcePage = Join-Path $enReferenceDir $page
            $targetPage = Join-Path $jaReferenceDir $page
            if (-not (Test-Path $targetPage)) {
                Copy-Item -Path $sourcePage -Destination $targetPage
                $stagedJaFiles += $targetPage
            }
        }

        Remove-Item Env:GRAFT_SITE_FOR_FILES -ErrorAction SilentlyContinue
        Remove-Item Env:GRAFT_SITE_LOCALE -ErrorAction SilentlyContinue
        Invoke-Pnpm -Arguments @("run", "build")

        if (-not $SkipMermaid) {
            & node "check-mermaid.mjs"
            if ($LASTEXITCODE -ne 0) {
                throw "check-mermaid.mjs failed with exit code $LASTEXITCODE."
            }
        }

        if (Test-Path $offlineDir) {
            Remove-Item -Recurse -Force $offlineDir
        }

        $offlineJaDir = Join-Path $offlineDir "ja"
        $env:GRAFT_SITE_FOR_FILES = "1"
        $env:GRAFT_SITE_LOCALE = "en"
        Invoke-Pnpm -Arguments @("exec", "docusaurus", "build", "--locale", "en", "--out-dir", $offlineDir)

        $env:GRAFT_SITE_LOCALE = "ja"
        Invoke-Pnpm -Arguments @("exec", "docusaurus", "build", "--locale", "ja", "--out-dir", $offlineJaDir)
    }
    finally {
        foreach ($staged in $stagedJaFiles) {
            if (Test-Path $staged) {
                Remove-Item -Force $staged
            }
        }

        if ($null -eq $previousForFiles) {
            Remove-Item Env:GRAFT_SITE_FOR_FILES -ErrorAction SilentlyContinue
        }
        else {
            $env:GRAFT_SITE_FOR_FILES = $previousForFiles
        }

        if ($null -eq $previousFileLocale) {
            Remove-Item Env:GRAFT_SITE_LOCALE -ErrorAction SilentlyContinue
        }
        else {
            $env:GRAFT_SITE_LOCALE = $previousFileLocale
        }
    }

    $offlineIndex = Join-Path $offlineDir "index.html"
    if (-not (Test-Path $offlineIndex)) {
        throw "Expected offline documentation entry page at $offlineIndex."
    }

    $offlineJaIndex = Join-Path (Join-Path $offlineDir "ja") "index.html"
    if (-not (Test-Path $offlineJaIndex)) {
        throw "Expected Japanese offline documentation entry page at $offlineJaIndex."
    }

    if (-not $SkipMermaid) {
        & node "check-mermaid.mjs" "--offline" $offlineDir
        if ($LASTEXITCODE -ne 0) {
            throw "check-mermaid.mjs --offline failed with exit code $LASTEXITCODE."
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($ArchivePath)) {
        $resolvedArchive = if ([System.IO.Path]::IsPathRooted($ArchivePath)) {
            $ArchivePath
        }
        else {
            Join-Path $repoRoot $ArchivePath
        }

        $archiveParent = Split-Path -Parent $resolvedArchive
        if (-not [string]::IsNullOrWhiteSpace($archiveParent) -and -not (Test-Path $archiveParent)) {
            New-Item -ItemType Directory -Path $archiveParent -Force | Out-Null
        }

        if (Test-Path $resolvedArchive) {
            Remove-Item -Force $resolvedArchive
        }

        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [System.IO.Compression.ZipFile]::CreateFromDirectory($offlineDir, $resolvedArchive)

        $zip = [System.IO.Compression.ZipFile]::OpenRead($resolvedArchive)
        try {
            $entries = @($zip.Entries | ForEach-Object { $_.FullName })
        }
        finally {
            $zip.Dispose()
        }

        if ($entries -notcontains "index.html") {
            throw "Documentation archive $resolvedArchive does not contain index.html at the root."
        }

        Write-Host "Created documentation archive $resolvedArchive ($($entries.Count) entries)."
    }
}
finally {
    Pop-Location
}

Write-Host "build-docs.ps1 completed successfully."
