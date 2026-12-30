param([string]$WslDistribution)
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Build-Workspace.ps1')
dotnet run --project (Join-Path $PSScriptRoot 'SmokeTests/SmokeTests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Workspace smoke checks failed.' }

if ($WslDistribution) {
    dotnet run --project (Join-Path $PSScriptRoot 'SmokeTests/SmokeTests.csproj') -c Release -- --wsl $WslDistribution
    if ($LASTEXITCODE -ne 0) { throw 'WSL smoke checks failed.' }
}
