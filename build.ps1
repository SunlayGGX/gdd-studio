<#
.SYNOPSIS
    Builds the GDD Studio installer (MSI).
.DESCRIPTION
    1. Runs the unit tests.
    2. Publishes the app self-contained for win-x64 (users need no .NET runtime).
    3. Packages it with WiX into artifacts\GDDStudio-Setup-x64.msi.
.EXAMPLE
    .\build.ps1 -Version 1.2.0
#>
param(
    [string]$Version = '1.0.0',
    [switch]$SkipTests
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$artifacts = Join-Path $root 'artifacts'
$publish = Join-Path $artifacts 'publish\'

function Invoke-Step([string]$Title, [scriptblock]$Command) {
    Write-Host "==> $Title" -ForegroundColor Cyan
    & $Command
    if ($LASTEXITCODE) { throw "$Title failed (exit code $LASTEXITCODE)." }
}

if (-not $SkipTests) {
    Invoke-Step 'Tests' { dotnet test "$root\GddStudio.sln" -c Release --nologo }
}

if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
Invoke-Step 'Publish' {
    dotnet publish "$root\src\GddStudio\GddStudio.csproj" -c Release -r win-x64 --self-contained true `
        -p:Version=$Version -p:DebugType=none -o $publish --nologo
}

Invoke-Step 'Installer' {
    dotnet build "$root\installer\GddStudio.Installer.wixproj" -c Release -p:Version=$Version `
        -p:PublishDir=$publish -o $artifacts --nologo
}

$msi = Join-Path $artifacts 'GDDStudio-Setup-x64.msi'
Write-Host "Installer ready: $msi ($([math]::Round((Get-Item $msi).Length / 1MB, 1)) MB)" -ForegroundColor Green
