# Local verification gate matching hosted CI (.github/workflows/ci.yml),
# including Release pack and package verification, without launched-app tests.
# Usage: ./build.ps1 [-SkipDocs]
# Windows only. Exits non-zero on failure.
param([switch] $SkipDocs)

$ErrorActionPreference = "Stop"

if ($env:OS -ne "Windows_NT") {
    Write-Error "build.ps1 is Windows-only. Run dotnet tool restore, dotnet csharpier check ., dotnet build Graft.slnx, the unit-test projects listed in this script, GraftTest builds, Release pack, and tools/verify-packages.ps1."
    exit 1
}

$root = $PSScriptRoot
Set-Location $root

dotnet tool restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

dotnet csharpier check .
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

dotnet restore Graft.slnx -m:1
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

dotnet build Graft.slnx -m:1 --no-restore -c Debug
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$tests = @(
    "tests/Graft.Protocol.Tests/Graft.Protocol.Tests.csproj",
    "tests/Graft.TestUtilities.Tests/Graft.TestUtilities.Tests.csproj",
    "tests/Graft.Instrumentation.Tests/Graft.Instrumentation.Tests.csproj",
    "tests/Graft.Instrumentation.Surface.Tests/Graft.Instrumentation.Surface.Tests.csproj",
    "tests/Graft.Instrumentation.Analyzer.Tests/Graft.Instrumentation.Analyzer.Tests.csproj",
    "tests/Graft.Instrumentation.Wpf.Tests/Graft.Instrumentation.Wpf.Tests.csproj",
    "tests/Graft.Core.Tests/Graft.Core.Tests.csproj",
    "tests/Graft.Docs.Tests/Graft.Docs.Tests.csproj",
    "tests/Graft.Docs.Skia.Tests/Graft.Docs.Skia.Tests.csproj",
    "tests/Graft.Guide.Tests/Graft.Guide.Tests.csproj",
    "tests/Graft.McpServer.Tests/Graft.McpServer.Tests.csproj"
)

foreach ($project in $tests) {
    $filterArgs = @()
    if ($project -match 'Graft\.Core\.Tests|Graft\.McpServer\.Tests') {
        $filterArgs = @("--filter", "Category!=UI")
    }

    dotnet test $project -m:1 --no-build --no-restore -c Debug @filterArgs
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

dotnet build src/Graft.Instrumentation/Graft.Instrumentation.csproj -m:1 -c GraftTest --no-restore --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet build src/Graft.Instrumentation.Wpf/Graft.Instrumentation.Wpf.csproj -m:1 -c GraftTest --no-restore --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$packages = @(
    "src/Graft.Protocol/Graft.Protocol.csproj",
    "src/Graft.Core/Graft.Core.csproj",
    "src/Graft.Docs/Graft.Docs.csproj",
    "src/Graft.Docs.Skia/Graft.Docs.Skia.csproj",
    "src/Graft.Instrumentation.Analyzer/Graft.Instrumentation.Analyzer.csproj",
    "src/Graft.Instrumentation/Graft.Instrumentation.csproj",
    "src/Graft.Instrumentation.Wpf/Graft.Instrumentation.Wpf.csproj",
    "src/Graft.TestUtilities/Graft.TestUtilities.csproj",
    "src/Graft.McpServer/Graft.McpServer.csproj"
)

$artifactsDir = Join-Path ([System.IO.Path]::GetTempPath()) ("graft-pack-" + [System.Guid]::NewGuid().ToString("N"))
try {
    New-Item -ItemType Directory -Path $artifactsDir | Out-Null
    foreach ($project in $packages) {
        dotnet pack $project -m:1 -c Release --no-restore -o $artifactsDir --nologo
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }

    & "$root\tools\verify-packages.ps1" -ArtifactsDir $artifactsDir -ExpectSymbols
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
finally {
    if (Test-Path $artifactsDir) {
        Remove-Item -Recurse -Force $artifactsDir
    }
}

if (-not $SkipDocs) {
    & "$root\tools\build-docs.ps1"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

Write-Host "build.ps1 completed successfully."
