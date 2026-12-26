#Requires -Version 5.1
# One-step setup for a new Windows installation: SMC driver, then BatteryGuard. Started by Setup.cmd.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$driverVersion = '1.5.16'
$driverUrl = "https://github.com/crystalidea/macs-fan-control/releases/download/v$driverVersion/macsfancontrol_setup.exe"
$driverHash = 'A87E90FB6BEE36BE1A8076F79B9A90C79AD386680B26485EB04705E09BB8439C'

$me = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    try {
        $elevated = Start-Process -FilePath 'powershell.exe' -Verb RunAs -Wait -PassThru `
            -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
        exit $elevated.ExitCode
    } catch { Write-Host 'Administrator permission is needed. Nothing was changed.'; exit 1 }
}

function Test-Driver { [bool] (Get-CimInstance Win32_SystemDriver -Filter "Name='AppleSMC'") }

function Install-Driver {
    # A copy next to Setup.cmd is used first, so setup also works without internet.
    $local = Join-Path $PSScriptRoot 'macsfancontrol_setup.exe'
    $work = Join-Path $env:WINDIR ('Temp\BatteryGuard-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $work | Out-Null
    $installer = Join-Path $work 'macsfancontrol_setup.exe'
    try {
        if (Test-Path -LiteralPath $local) { Copy-Item -LiteralPath $local -Destination $installer }
        else {
            Write-Host "Downloading Macs Fan Control $driverVersion ..."
            [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
            Invoke-WebRequest -Uri $driverUrl -OutFile $installer -UseBasicParsing
        }
        if ((Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash -ne $driverHash) {
            throw 'The driver installer is not the expected file. It was not started.'
        }
        Write-Host 'Installing the SMC driver ...'
        # No -Wait: the installer opens Macs Fan Control at the end, and -Wait would also wait for that.
        $p = Start-Process -FilePath $installer -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -PassThru
        $null = $p.Handle
        if (-not $p.WaitForExit(300000)) { throw 'The driver installer did not finish in 5 minutes.' }
        if ($p.ExitCode -ne 0) { throw "The driver installer failed ($($p.ExitCode))." }
        for ($i = 0; $i -lt 15 -and -not (Test-Driver); $i++) { Start-Sleep -Seconds 1 }
        Get-Process -Name 'MacsFanControl' -ErrorAction SilentlyContinue | Stop-Process -Force
        foreach ($key in 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run',
                         'HKLM:\Software\Microsoft\Windows\CurrentVersion\Run',
                         'HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run') {
            Remove-ItemProperty -Path $key -Name 'MacsFanControl' -ErrorAction SilentlyContinue
        }
        if (-not (Test-Driver)) { throw 'The SMC driver was not registered. Restart Windows and run Setup.cmd again.' }
    } finally { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
}

$code = 1
try {
    Write-Host 'BatteryGuard setup'
    Write-Host ''
    $model = (Get-CimInstance Win32_ComputerSystem).Model
    if ($model -notin 'MacBookPro16,1', 'MacBookPro16,4') { throw "BatteryGuard was only tested on the 16-inch 2019 MacBook Pro. This is: $model" }
    $source = Join-Path $PSScriptRoot 'app'
    if (-not (Test-Path -LiteralPath (Join-Path $source 'BatteryGuard.Service.exe'))) { throw 'Extract the whole zip first, then run Setup.cmd.' }

    if (Test-Driver) { Write-Host 'SMC driver: already installed.' }
    else {
        Write-Host "This installs Macs Fan Control $driverVersion (its signed driver is needed) and BatteryGuard."
        $answer = Read-Host 'Continue? (Y/N)'
        if ($answer -notmatch '^[Yy]') { throw 'Cancelled. Nothing was changed.' }
        Install-Driver
        Write-Host 'SMC driver: installed.'
    }

    # The files carry the "downloaded from the internet" mark, which would block the tray at sign-in.
    Get-ChildItem -LiteralPath $source -Recurse -File | Unblock-File
    & (Join-Path $PSScriptRoot 'install.ps1') -Source $source
    $code = $LASTEXITCODE
} catch { Write-Host "FAILED: $($_.Exception.Message)" }

Write-Host ''
if ($code -eq 0) {
    Write-Host 'Ready. The battery percentage is next to the clock (click ^ if it is hidden).'
    Write-Host 'Keep Macs Fan Control installed, but do not open it.'
}
Read-Host 'Press Enter to close' | Out-Null
exit $code
