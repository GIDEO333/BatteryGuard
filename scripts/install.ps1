#Requires -Version 5.1
# Installs or updates BatteryGuard. Run elevated. Messages go to the console and to install.log.
param([Parameter(Mandatory)] [string] $Source)
$ErrorActionPreference = 'Stop'

$name = 'BatteryGuard'
$app = Join-Path $env:ProgramFiles $name
$data = Join-Path $env:ProgramData $name
$uninstallKey = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\$name"
$runKey = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'
$shortcut = Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\$name.lnk"
$logFile = Join-Path $env:TEMP 'batteryguard-install.log'

function Say([string] $text) {
    $line = '{0:HH:mm:ss} {1}' -f (Get-Date), $text
    Write-Host $line
    Add-Content -LiteralPath $logFile -Value $line -Encoding UTF8
}
function Native([string] $exe, [string[]] $arguments) {
    $out = & $exe @arguments
    if ($LASTEXITCODE -ne 0) { throw "$exe $($arguments -join ' ') failed ($LASTEXITCODE): $out" }
}
function Stop-App {
    $service = Get-Service -Name $name -ErrorAction SilentlyContinue
    if ($service -and $service.Status -ne 'Stopped') {
        Stop-Service -Name $name -Force
        $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
    }
    Get-Process -Name $name -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$app\*" } | Stop-Process -Force
    Start-Sleep -Milliseconds 800
}

try {
    Set-Content -LiteralPath $logFile -Value "Install started $(Get-Date -Format s)" -Encoding UTF8

    # 1. Checks. Nothing is changed before all of them pass.
    $me = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run this script as administrator.' }
    $Source = (Resolve-Path -LiteralPath $Source).ProviderPath.TrimEnd('\')
    if ($Source -like "$app*") { throw 'Source must not be the install folder.' }
    foreach ($file in 'BatteryGuard.Service.exe', 'BatteryGuard.exe', 'batteryguard-cli.exe', 'smcprobe.exe', 'uninstall.ps1') {
        if (-not (Test-Path -LiteralPath (Join-Path $Source $file))) { throw "Missing in source: $file" }
    }
    $model = (Get-CimInstance Win32_ComputerSystem).Model
    if ($model -notin 'MacBookPro16,1', 'MacBookPro16,4') { throw "Not tested on this model: $model" }
    $driver = Get-CimInstance Win32_SystemDriver -Filter "Name='AppleSMC'"
    if (-not $driver) { throw 'SMC driver not installed.' }
    $driverFile = $driver.PathName -replace '^\\\?\?\\', ''
    if ((Get-AuthenticodeSignature -LiteralPath $driverFile).Status -ne 'Valid') { throw "SMC driver signature is not valid: $driverFile" }
    if (-not (Test-Path -LiteralPath (Join-Path $Source 'coreclr.dll'))) {   # release packages bring .NET along
        $dotnet = "$env:ProgramFiles\dotnet\dotnet.exe"
        $runtimes = if (Test-Path -LiteralPath $dotnet) { & $dotnet --list-runtimes }
        if (-not ($runtimes -match '^Microsoft\.WindowsDesktop\.App 10\.')) { throw '.NET 10 Desktop Runtime is not installed.' }
    }
    if ((Test-Path -LiteralPath $data) -and ((Get-Item -LiteralPath $data -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "$data is a link. Remove it first."
    }
    Say "Checks passed: $model, driver $driverFile"

    # 2. Program files
    Stop-App
    if (Test-Path -LiteralPath $app) { Remove-Item -LiteralPath $app -Recurse -Force }
    New-Item -ItemType Directory -Path $app | Out-Null
    Copy-Item -Path "$Source\*" -Destination $app -Recurse -Force
    Say "Copied to $app"

    # 3. Data folder: only SYSTEM and Administrators may write, users may read.
    New-Item -ItemType Directory -Path $data -Force | Out-Null
    Native 'icacls.exe' @($data, '/setowner', '*S-1-5-32-544', '/T', '/C', '/Q')
    Native 'icacls.exe' @($data, '/reset', '/T', '/C', '/Q')
    Native 'icacls.exe' @($data, '/inheritance:r', '/grant:r', '*S-1-5-18:(OI)(CI)F', '*S-1-5-32-544:(OI)(CI)F', '*S-1-5-32-545:(OI)(CI)RX', '/Q')
    Say "Data folder secured: $data"

    # 4. Service
    $binary = '"{0}"' -f (Join-Path $app 'BatteryGuard.Service.exe')
    if (-not (Get-Service -Name $name -ErrorAction SilentlyContinue)) {
        New-Service -Name $name -BinaryPathName $binary -DisplayName $name -StartupType Automatic `
            -Description 'Keeps the battery between the charge levels you choose.' | Out-Null
    }
    Native 'sc.exe' @('config', $name, 'start=', 'delayed-auto')
    Native 'sc.exe' @('failure', $name, 'reset=', '86400', 'actions=', 'restart/5000/restart/30000/restart/60000')
    Native 'sc.exe' @('failureflag', $name, '1')
    Start-Service -Name $name
    Say 'Service started.'

    # 5. Prove that it controls the battery
    $cli = Join-Path $app 'batteryguard-cli.exe'
    $status = $null
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Seconds 2
        $text = & $cli status --json
        if ($text) { $status = $text | Select-Object -First 1 | ConvertFrom-Json }
        if ($status -and $status.ok -and $status.health -eq 'ok') { break }
    }
    if (-not ($status -and $status.ok -and $status.health -eq 'ok')) {
        Stop-Service -Name $name -Force
        throw "The service does not control the battery. See $data\batteryguard.log. Last answer: $text"
    }
    Say "Battery $($status.soc)%, $($status.state), limit $($status.limit)%."

    # 6. Tray at sign-in, Start menu, command line, Settings > Apps
    $tray = Join-Path $app 'BatteryGuard.exe'
    Set-ItemProperty -Path $runKey -Name $name -Value ('"{0}"' -f $tray)
    $link = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
    $link.TargetPath = $tray
    $link.Arguments = '--show'
    $link.WorkingDirectory = $app
    $link.IconLocation = "$tray,0"
    $link.Description = 'Battery charge limits'
    $link.Save()

    $bin = Join-Path $app 'bin'
    New-Item -ItemType Directory -Path $bin -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $bin 'batteryguard.cmd') -Encoding ASCII -Value '@"%~dp0..\batteryguard-cli.exe" %*'
    $environment = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Control\Session Manager\Environment', $true)
    try {
        $path = [string] $environment.GetValue('Path', '', 'DoNotExpandEnvironmentNames')
        if (($path -split ';') -notcontains $bin) {
            $environment.SetValue('Path', ($path.TrimEnd(';') + ';' + $bin), $environment.GetValueKind('Path'))
            Say "Added to PATH: $bin"
        }
    } finally { $environment.Close() }

    New-Item -Path $uninstallKey -Force | Out-Null
    $values = @{
        DisplayName = $name; DisplayIcon = "$tray,0"; InstallLocation = $app; Publisher = 'Personal build'
        DisplayVersion = (Get-Item -LiteralPath $tray).VersionInfo.ProductVersion
        UninstallString = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$app\uninstall.ps1`""
    }
    foreach ($key in $values.Keys) { New-ItemProperty -Path $uninstallKey -Name $key -Value $values[$key] -Force | Out-Null }
    New-ItemProperty -Path $uninstallKey -Name NoModify -Value 1 -PropertyType DWord -Force | Out-Null
    New-ItemProperty -Path $uninstallKey -Name NoRepair -Value 1 -PropertyType DWord -Force | Out-Null

    # Explorer starts the tray without administrator rights.
    Start-Process -FilePath "$env:WINDIR\explorer.exe" -ArgumentList ('"{0}"' -f $shortcut)
    Say 'DONE: BatteryGuard is installed.'
    exit 0
} catch {
    Say "FAILED: $($_.Exception.Message)"
    exit 1
}
