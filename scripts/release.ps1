#Requires -Version 5.1
# Builds publish\BatteryGuard-<version>.zip: everything a new laptop needs, .NET included.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

function Run([string[]] $arguments) {
    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($arguments -join ' ') failed ($LASTEXITCODE)." }
}

$version = ([xml] (Get-Content -LiteralPath 'src\BatteryGuard.Tray\BatteryGuard.Tray.csproj' -Raw)).SelectSingleNode('//Version').InnerText
$folder = Join-Path $root "publish\BatteryGuard-$version"
$zip = "$folder.zip"
Remove-Item -LiteralPath $folder, $zip -Recurse -Force -ErrorAction SilentlyContinue

Run @('test')
# The tray comes last: its desktop runtime files must win over the smaller ones of the other programs.
foreach ($project in 'Service', 'Cli', 'Probe', 'Tray') {
    Run @('publish', "src\BatteryGuard.$project", '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-o', "$folder\app")
}
Copy-Item -LiteralPath 'scripts\uninstall.ps1' -Destination "$folder\app"
Copy-Item -LiteralPath 'scripts\Setup.cmd', 'scripts\setup.ps1', 'scripts\install.ps1', 'README.md', 'LICENSE', 'NOTICE.txt' -Destination $folder
Get-ChildItem -LiteralPath "$folder\app" -Filter '*.pdb' | Remove-Item
Compress-Archive -Path "$folder\*" -DestinationPath $zip
'{0}  {1:N1} MB' -f $zip, ((Get-Item -LiteralPath $zip).Length / 1MB)
(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
