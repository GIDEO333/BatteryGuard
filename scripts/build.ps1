#Requires -Version 5.1
# Runs the tests and publishes all BatteryGuard programs into publish/app.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $root

function Invoke-Dotnet([string] $label, [string[]] $arguments) {
    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw "$label failed with exit code $LASTEXITCODE" }
}

Invoke-Dotnet 'dotnet test' @('test')

$out = Join-Path $root 'publish\app'
if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Recurse -Force }
New-Item -ItemType Directory -Path $out -Force | Out-Null

foreach ($project in @(
    'src\BatteryGuard.Service',
    'src\BatteryGuard.Tray',
    'src\BatteryGuard.Cli',
    'src\BatteryGuard.Probe'
)) {
    Invoke-Dotnet "publish $project" @('publish', $project, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'false', '-o', $out)
}

Copy-Item -LiteralPath (Join-Path $root 'scripts\uninstall.ps1') -Destination $out -Force
$files = (Get-ChildItem -LiteralPath $out -File | Select-Object -ExpandProperty Name) -join ', '
Write-Host "Published to $out"
Write-Host "Top-level files: $files"
