#Requires -Version 5.1
# Removes BatteryGuard and lets the battery charge to 100% again. The SMC driver stays installed.
param([switch] $RemoveData)
$ErrorActionPreference = 'Stop'

$name = 'BatteryGuard'
$app = Join-Path $env:ProgramFiles $name
$data = Join-Path $env:ProgramData $name
$logFile = Join-Path $env:TEMP 'batteryguard-uninstall.log'

$me = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    $arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    if ($RemoveData) { $arguments += ' -RemoveData' }
    $elevated = Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList $arguments -Wait -PassThru
    exit $elevated.ExitCode
}

function Say([string] $text) {
    $line = '{0:HH:mm:ss} {1}' -f (Get-Date), $text
    Write-Host $line
    Add-Content -LiteralPath $logFile -Value $line -Encoding UTF8
}

try {
    Set-Content -LiteralPath $logFile -Value "Uninstall started $(Get-Date -Format s)" -Encoding UTF8
    Set-Location $env:TEMP

    if (Get-Service -Name $name -ErrorAction SilentlyContinue) {
        Stop-Service -Name $name -Force -ErrorAction SilentlyContinue
        (Get-Service -Name $name).WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
    }
    Get-Process -Name $name -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$app\*" } | Stop-Process -Force

    # The limit lives in the hardware, so it must be lifted before the program goes.
    $probe = Join-Path $app 'smcprobe.exe'
    if (Test-Path -LiteralPath $probe) {
        if ((Get-Service -Name AppleSMC -ErrorAction SilentlyContinue).Status -ne 'Running') { & sc.exe start AppleSMC | Out-Null; Start-Sleep -Seconds 2 }
        $out = & $probe set 100
        if ($LASTEXITCODE -eq 0) { Say "Charge limit lifted. $($out -join ' ')" }
        else { throw 'Could not set the charge limit to 100%. Nothing was removed. Close other SMC apps and try again.' }
    }

    if (Get-Service -Name $name -ErrorAction SilentlyContinue) {
        & sc.exe delete $name | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "sc.exe delete failed ($LASTEXITCODE)." }
        Say 'Service removed.'
    }
    Remove-ItemProperty -Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run' -Name $name -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath (Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\$name.lnk") -Force -ErrorAction SilentlyContinue

    $bin = Join-Path $app 'bin'
    $environment = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Control\Session Manager\Environment', $true)
    try {
        $parts = ([string] $environment.GetValue('Path', '', 'DoNotExpandEnvironmentNames')) -split ';'
        if ($parts -contains $bin) {
            $environment.SetValue('Path', (($parts | Where-Object { $_ -ne $bin }) -join ';'), $environment.GetValueKind('Path'))
        }
    } finally { $environment.Close() }

    Start-Sleep -Seconds 1
    if (Test-Path -LiteralPath $app) { Remove-Item -LiteralPath $app -Recurse -Force }
    if ($RemoveData -and (Test-Path -LiteralPath $data)) { Remove-Item -LiteralPath $data -Recurse -Force; Say 'Settings and history removed.' }
    Remove-Item -LiteralPath "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\$name" -Recurse -Force -ErrorAction SilentlyContinue
    Say 'DONE: BatteryGuard is removed.'
    exit 0
} catch {
    Say "FAILED: $($_.Exception.Message)"
    exit 1
}
