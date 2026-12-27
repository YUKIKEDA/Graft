# Regenerate static visual assets under docs/guide/assets/ from SampleWpfApp.
# Requires an interactive Windows desktop session (non-locked screen).
# Usage: ./tools/generate-doc-assets.ps1 [-OutputDir <path>]
param(
    [string] $OutputDir = ""
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot "docs/guide/assets"
}

dotnet run --project (Join-Path $repoRoot "tools/Graft.DocAssetGenerator/Graft.DocAssetGenerator.csproj") -- --output $OutputDir
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}
