# BatteryGuard

[![CI](https://github.com/GIDEO333/BatteryGuard/actions/workflows/ci.yml/badge.svg)](https://github.com/GIDEO333/BatteryGuard/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4.svg)](https://dotnet.microsoft.com/)
![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D4)

BatteryGuard is a native Windows application (.NET 10) that keeps a MacBook running Windows within a chosen battery charge range. The charger can stay plugged in while charging is stopped and resumed automatically by writing the `BCLM` charge-limit value to the Apple SMC through the `AppleSMC` driver.

![BatteryGuard now and history views](docs/ui/batteryguard-main.png)

> **Warning:** this project writes values to the SMC and has only been tested on a **MacBook Pro 16-inch 2019 (MacBookPro16,1)** running Windows 10 Pro 22H2. Do not use it on other devices. Read [Prerequisites](#prerequisites) and [Limitations and warnings](#limitations-and-warnings) before installing.

## Contents

- [Features](#features)
- [Architecture](#architecture)
- [Prerequisites](#prerequisites)
- [Build and test](#build-and-test)
- [Installation](#installation)
- [CLI usage](#cli-usage)
- [How it works](#how-it-works)
- [Repository layout](#repository-layout)
- [Documentation](#documentation)
- [Limitations and warnings](#limitations-and-warnings)
- [License and credits](#license-and-credits)

## Features

- **Charge limit (Sailing):** stop charging at the upper limit (default 65%) and resume at the lower limit (default 55%). Both limits can be changed from the tray or the CLI.
- **Heat protection:** pause charging when the battery temperature reaches 40 °C and resume after it drops to 37 °C.
- **Modes:** `Protect` (default), `Full once` (charge to 100% once, then return automatically), and `Off` (BCLM 100).
- **Windows service:** runs as `LocalSystem` with delayed automatic start, keeps working with no window open, and restarts automatically on failure.
- **WinForms tray app:** battery status, limits, settings, and 24-hour / 7-day history charts. No Electron or WebView.
- **CLI:** `batteryguard status`, `limit`, `heat`, `full`, `on`, `off`, with `--json` output for automation.
- **SMC probe:** `smcprobe.exe` reads SMC keys and (for testing only) writes `BCLM`.

## Architecture

```mermaid
flowchart LR
  Tray["WinForms tray app"] --> Pipe["Named pipe"]
  CLI["batteryguard CLI"] --> Pipe
  Pipe --> Service["Windows service (LocalSystem)"]
  Service --> Policy["Charge policy<br/>Sailing + heat protection"]
  Policy --> Smc["SMC access layer"]
  Smc --> Driver["AppleSMC driver"]
  Driver --> Hardware["Apple SMC (BCLM)"]
```

The tray application and CLI never access the SMC directly; all hardware access goes through the service over a named pipe. Only the `BCLM` key is written, and only within the 50-100% range.

## Prerequisites

- Windows 10/11 x64.
- **MacBookPro16,1** or **MacBookPro16,4** (the installer only accepts these models).
- The **`AppleSMC` driver** from [Macs Fan Control 1.5.16](https://github.com/crystalidea/macs-fan-control/releases/tag/v1.5.16) - not included in this repository; `Setup.cmd` installs it. The driver must be `RUNNING` and validly signed.
- To build from source: the **.NET 10 SDK**. The release zip needs no separate .NET.
- Close `MacsFanControl.exe` while BatteryGuard is active; only one process can open the SMC at a time.

## Build and test

Run from PowerShell at the repository root:

```powershell
.\scripts\build.ps1
```

The script runs all tests and publishes four programs to `publish\app`:

- `BatteryGuard.Service.exe` — Windows service
- `BatteryGuard.exe` — tray/window app
- `batteryguard-cli.exe` — CLI (`batteryguard` after installation)
- `smcprobe.exe` — SMC probe

## Installation

1. Download `BatteryGuard-<version>.zip` from [Releases](https://github.com/GIDEO333/BatteryGuard/releases/latest).
2. Extract the whole zip.
3. Double-click `Setup.cmd` and allow administrator access.

The zip contains .NET. If the `AppleSMC` driver is missing, setup asks first, then downloads Macs Fan Control 1.5.16 from its official GitHub release, checks its SHA-256 and installs it. The programs are not code-signed, so Windows may show a warning before the first start.

### Install a local build

Run **Windows PowerShell 5.1 (64-bit) as Administrator**:

```powershell
$ps = "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe"
Start-Process $ps -Verb RunAs -Wait -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-File','<path-to-repo>\scripts\install.ps1','-Source','<path-to-repo>\publish\app'
```

The installer checks the laptop model, driver, driver signature, and runtime; copies the program to `C:\Program Files\BatteryGuard`; creates the service; secures `%ProgramData%\BatteryGuard` with ACLs; adds `batteryguard` to PATH; and creates the shortcut and autostart entry. The log is at `%TEMP%\batteryguard-install.log`; its last line must be `DONE`.

### Uninstall

Run `scripts\uninstall.ps1` the same way (Administrator, Windows PowerShell 5.1). The uninstaller stops and removes the service, program folder, PATH entry, autostart entry, and shortcut, then resets `BCLM` to 100. The `AppleSMC` driver is left in place.

## CLI usage

```powershell
batteryguard status
batteryguard status --json
batteryguard limit 55 65     # resumeAt 55%, stopAt 65%
batteryguard heat on
batteryguard heat off
batteryguard full            # charge to 100% once
batteryguard on              # Protect mode
batteryguard off             # disable protection (BCLM 100)
```

Valid limits: `resumeAt` at least 50%, at least 5 points between `resumeAt` and `stopAt`, and `stopAt` at most 100%. Settings can also be changed from the tray window.

## How it works

`BCLM` is the upper charge limit. To enforce a lower bound, BatteryGuard moves the limit up and down:

| Condition | BCLM value | State |
|---|---|---|
| Battery percentage >= upper limit | lower limit (e.g. 55) | `Holding` |
| Battery percentage <= lower limit | upper limit (e.g. 65) | `Charging` |
| Temperature >= 40 °C until it drops to 37 °C | 50 | `HeatPause` |
| Full once mode | 100, then restored automatically | `FullOnce` |
| Off mode | 100 | `Off` |

If the service stops unexpectedly in Protect mode, `BCLM` stays at its last value (50-65). Heat pause cannot stop charging when the battery is below 50%.

## Repository layout

```text
src/
  BatteryGuard.Core/      charge policy, SMC access, named pipe, logging, settings
  BatteryGuard.Service/   Windows service and named pipe server
  BatteryGuard.Cli/       batteryguard command-line interface
  BatteryGuard.Tray/      WinForms tray application
  BatteryGuard.Probe/     smcprobe for reading and testing SMC
tests/BatteryGuard.Tests/ unit tests
scripts/                  Setup.cmd, setup.ps1, install.ps1, uninstall.ps1, build.ps1, release.ps1
docs/
  DESIGN.md               design, architecture, and validation plan
  DEVLOG.md               implementation and hardware test history
  test-logs/              recorded battery test data
  ui/                     application screenshots and UI design sources
assets/                   application icon
.github/workflows/        tests on every push, release zip on every version tag
README.md  LICENSE  NOTICE.txt  BatteryGuard.slnx
```

## Documentation

- [Design and Implementation Plan](docs/DESIGN.md) — architecture, SMC keys, validation phases, and performance budget.
- [Development Log](docs/DEVLOG.md) — implementation milestones and hardware validation history.
- [Test logs](docs/test-logs/) — recorded charge-limit and sleep test data.
- [Documentation index](docs/README.md) — guide to the `docs/` folder.

## Limitations and warnings

- This is a local utility for a specific laptop and Windows version, not a general-purpose product. It has not been tested on other hardware.
- The app requires a signed third-party driver (`AppleSMC` from Macs Fan Control). Do not disable Memory Integrity, Secure Boot, or antivirus to run it.
- Writing to the SMC can affect hardware. Use at your own risk and create a Windows restore point first.
- Only `BCLM` is written; the app does not modify any other SMC key.

## License and credits

Released under the [MIT License](LICENSE).

- Driver access for `\\.\APPLESMC` is adapted from [OpenBootCamp](https://github.com/jorgechavezxyz/OpenBootCamp) (MIT) — see [NOTICE.txt](NOTICE.txt).
- The [JetBrains Mono](https://www.jetbrains.com/lp/mono/) font is included under the SIL Open Font License 1.1 — see `src/BatteryGuard.Tray/Fonts/OFL.txt`.
