# BatteryGuard: Design and Implementation Plan

**Purpose:** the charger may stay plugged in, but the battery is held around 55-65% and is not charged when hot.
**Device:** MacBook Pro 16" 2019 (Intel, T2 chip), Windows 10 Pro 22H2 running directly from an external USB SSD.
**Readers:** the laptop owner (sections 1-3) and the AI coding agent executing this (section 4 onward).

---

## 1. Summary

The app is 100% a Windows app. macOS is not used. Windows residing on an external SSD does not change the design.

One part remains MacBook-specific: **the button to stop charging**. Windows has no general command "stop charging at 65%". On this laptop, charging is controlled by the SMC on the T2 chip, and the limit is stored in a value called `BCLM`.

```mermaid
flowchart LR
  UI[Tray app] --> SVC[Windows Service]
  CLI[CLI for AI agent] --> SVC
  SVC --> CORE[55-65% and temperature logic]
  CORE --> DRV[AppleSMC Driver]
  DRV --> SMC[SMC on T2 chip: BCLM]
  SMC --> BAT[Battery charging]
```

Only the "AppleSMC Driver" and "SMC" boxes are MacBook-specific. Their code is confined to one file (`AppleSmcTransport.cs`).

### Evidence status

| Item | Status |
|---|---|
| `BCLM` limits charging on MacBookPro16,1 | Proven on Linux |
| SMC can be accessed from Windows on MacBookPro16,1 | Proven for fans and sensors |
| Limit persists while Windows is running, sleeping, or off | According to AlDente documentation, yes; some users report failure |
| `BCLM` **written from Windows** on MacBookPro16,1 | **Proven on this laptop, 23 December 2026** |
| 55-65% logic, heat pause, data reads | Already written, passed 81 tests with simulated SMC |

### Audit results 23 December 2026

| Item | Result | Impact |
|---|---|---|
| Model | MacBookPro16,1 | Matches |
| Battery | 84% (73,860 / 87,900) | Safe to continue; no physical signs of damage |
| Numbers from Windows | Cycle count 0; labeled capacity mWh but likely mAh x 10 | Do not use. Read `B0CT`, `B0FC`, `B0DC` from SMC; measured 188 cycles, 7333 / 8790 mAh = 83% |
| SMC driver | **Installed and RUNNING (T1A)**, version 1.0.7.0, demand start. Previously absent; `ACPI\\APP0001` only uses a null Apple driver | Installed at T1. Do not create your own driver |
| Memory Integrity | Inactive | Not a blocker. Do not change |
| SSD | USB enclosure (RTL9210), not Thunderbolt | SMC access unaffected. Sleep test (G6) is more important |
| Sleep | S3 and Hibernate | G6 tests both |
| .NET 10 SDK | Not yet present | Installed by the owner before T0 |
| Boot Camp components | Running normally | Leave them. Do not stop or remove |
| Initial load | CPU 12.26%, RAM 17 GB, including agents | Context only; performance budget is measured per process |

**T4B, 23 December 2026:** the service controls the real battery. Charging turns on within 6 seconds, stops within 5 seconds, CPU 0.005%, memory 7 MB.

### Phase 0 results: passed

| Test | Result |
|---|---|
| G1 read | Passed. `BRSC` differs by 1% from Windows |
| G2 write | Passed |
| G3 stop charging | Passed. Stopped exactly at 78%, average current -6 mA |
| G4 above the limit | Held, average -10.5 mA. Sailing 55-65 is safe to use |
| G5 restart | Passed. Briefly -550 mA right after boot, then normal |
| G6 S3 sleep | Passed. Driver still RUNNING. Hibernate not yet tested |
| G7 overnight shutdown | Moved to T8 |

**Phase 0 determines whether the project continues or stops. Do not build the UI before Phase 0 passes.**

---

## 2. Decisions and assumptions

Items marked (A) are assumptions because they have not been answered. Change them here before execution if they do not fit.

| Topic | Decision | Reason |
|---|---|---|
| v1 features (A) | Charge limit, Sailing, Heat Protection, monitor, CLI | All candidates; Phase 1 is already useful even if the rest is postponed |
| macOS (A) | Assumed unavailable | All tests and recovery can be done without macOS |
| Executor (A) | Neutral, any model | Small tasks, with runnable pass criteria |
| Programming language | C# / .NET 10, WinForms | Direct access to the driver and Windows services. .NET 8 is already out of support (10 Nov 2026); .NET 10 through Nov 2028. Tauri + Rust adds two layers with no benefit here |
| Driver | `AppleSMC` shipped with Macs Fan Control 1.5.16 | Already signed, supports T2, and can write `BCLM`. The signed T2 PawnIO module may only write fan keys |
| Defaults | Stop at 65%, resume at 55%, pause at 40°C, resume at 37°C | From the initial discussion; user-changeable |
| Lowest limit | 50% | The range used by OpenBootCamp on Windows |

**Meaning of "powerful" here:** reliable, not feature-rich. The limit stays correct after sleep, restart, and crash, and can be controlled by an AI agent.

**Out of v1:** fan control, automatic calibration, draining the battery while plugged in, other laptop brands, network access.

### Performance budget (mandatory, tested in T5, T6, T7)

These numbers are design targets, not measurement results yet.

| Measure | Target |
|---|---|
| CPU of service and tray with window closed | average below 0.1% over 10 minutes, for each process |
| Service memory (Private Working Set) | below 40 MB |
| Tray memory, window closed / open | below 40 MB / 80 MB |
| Click on icon until window appears | below 500 ms; first time below 1 second |
| Limit value changed | immediately visible on screen, without waiting for the service |
| Work on the UI thread | nothing longer than 50 ms |

How to achieve it:
- The UI thread never calls pipes, reads files, or waits. Everything goes through `async`, with a 2-second timeout.
- Windows are created when opened and `Dispose`d when closed. Only the tray icon lives permanently.
- Repaint only when data changes, with `DoubleBuffered = true`. No continuously running animations.
- No WebView, Electron, or UI libraries. The only additional fonts are two JetBrains Mono files.
- If the memory target fails, report the numbers. Do not swap technologies without approval.

---

## 3. How Sailing works

`BCLM` is only an upper limit. The lower limit is made by moving its value:

```
65% ───●───────────────╮                      ╭──● reaches 65 → BCLM = 55 (hold)
      ╱                 ╲ drains naturally, slowly ╱
55% ─╯                   ╰───────●──────────╯
                                 reaches 55 → BCLM = 65 (charge)
```

| Condition | BCLM value | State |
|---|---|---|
| SoC >= 65 | 55 | Holding |
| SoC <= 55 | 65 | Charging |
| In between | follows the last state; on fresh start: hold | |
| Temperature >= 40°C, until it drops to 37°C | 50 | HeatPause |
| "Charge to full once" | 100, then returns automatically | FullOnce |
| Turned off by the user | 100 | Off |

If the app crashes, `BCLM` stays at the last value. In Protect mode its value is 50-65, so the battery remains protected. In FullOnce its value is 100 until the service runs again.

**Limitation:** heat pause cannot stop charging when the battery charge is below 50%.

---

## 4. Rules for the agent (mandatory)

1. Do **one task per session**, in order. Commit after all criteria pass.
2. Tasks marked **[HUMAN]** are done by the owner on their laptop. Do not make up results. Stop and ask for the results.
3. SMC may only be written through `SmcBattery.EnsureLimit`. **Only key `BCLM`, only 50-100.** Never write other keys, including for experimentation.
4. Do not disable Memory Integrity, Secure Boot, driver blocklist, or antivirus. Do not use test signing.
5. Do not modify `ChargePolicy.cs`, `Smc.cs`, `GuardEngine.cs`, `SettingsStore.cs`, `SimulatedSmc.cs`, `PipeProtocol.cs`, the `Core/Ui` folder, or existing tests in order to make tests pass. If something seems wrong, stop and explain.
6. Do not add NuGet packages other than those mentioned in the task.
7. If a criterion fails 3 times, stop and report the command, output, and suspected cause.
8. Existing test files are **locked**. The agent may add new tests, but must not modify, skip, or delete old tests.
9. Start a session by reading `docs/DEVLOG.md`. End a session by adding one entry: task, result of each criterion, small decisions made, number of attempts, and token estimate.
10. "Passed" must be proven with real command output, not a statement. The owner may request review by another model, but it is not required.
11. Do not copy code from ChargeGuard (noncommercial license). OpenBootCamp is MIT licensed; attribution is in `NOTICE.txt`.

---

## 5. Structure

```
BatteryGuard/
  README.md  LICENSE  NOTICE.txt  BatteryGuard.slnx  docs/DESIGN.md  docs/DEVLOG.md
  docs/ui/                    ALREADY EXISTS  UI design images and sources
  src/BatteryGuard.Core/      ALREADY EXISTS  logic, SMC reads, driver access
  src/BatteryGuard.Probe/     ALREADY EXISTS  smcprobe.exe for Phase 0
  src/BatteryGuard.Service/   T2, T3          loop and named pipe (LocalSystem)
  src/BatteryGuard.Cli/       T4              batteryguard.exe
  src/BatteryGuard.Tray/      T5, T6          WinForms UI
  scripts/                    T7              install.ps1, uninstall.ps1
  tests/BatteryGuard.Tests/   ALREADY EXISTS  112 test cases after T4
```

### SMC keys read

| Key | Meaning | Format |
|---|---|---|
| `BCLM` | Charge limit, % (the only one written) | 1 byte |
| `BRSC` | Battery charge, % | 2-byte big-endian |
| `B0AC` | Current, mA; positive = charging | 2-byte big-endian, signed |
| `TB0T` | Battery temperature, °C | 2-byte big-endian divided by 256, or 4-byte little-endian float |
| `B0CT` | Cycle count | 2-byte big-endian |
| `B0FC` | Current full capacity, mAh | 2-byte big-endian |
| `B0DC` | Design capacity, mAh | 2-byte **little-endian** (measured on this laptop) |

The percentage from SMC can differ by a few percent from the Windows icon. The logic always uses `BRSC`; the UI displays `BRSC`.

### Driver `\\.\APPLESMC`

- Only one program may open it at a time. Error 5 means it is in use.
- Open, do work, close on every call. Do not keep handles.
- Macs Fan Control, OpenBootCamp, or other SMC apps must be closed.

---

## 6. Phase 0: proof on the real laptop

### T0 [AGENT] Build smcprobe
Prerequisite: `dotnet --list-sdks` shows version 10. If not, stop and ask the owner to install it.
```
dotnet test
dotnet publish src/BatteryGuard.Probe -c Release -r win-x64 --self-contained -o publish/probe
```
**Pass if:** 20 tests are green and `publish/probe/smcprobe.exe` exists. If restoring test packages fails, replace the versions with those generated by `dotnet new xunit`.

### T1 [HUMAN] Test on the MacBook

**Preparation**
1. Create a Windows restore point and note the Windows version (`winver`).
2. Check model: `(Get-CimInstance Win32_ComputerSystem).Model`. Expected `MacBookPro16,1` or `MacBookPro16,4`.
3. Open PowerShell as Administrator: `sc.exe query AppleSMC`.
   - `RUNNING`: continue to the tests.
   - `STOPPED`: `sc.exe start AppleSMC`.
   - Not present: download Macs Fan Control 1.5.16 from
     `https://github.com/crystalidea/macs-fan-control/releases/download/v1.5.16/macsfancontrol_setup.exe`
4. Before installing it, run `Get-FileHash macsfancontrol_setup.exe`. SHA-256 must be
   `a87e90fb6bee36be1a8076f79b9a90c79ad386680b26485eb04705e09bb8439c`. **If different, do not install.**
5. Install it, leave the fans on Auto, turn off its autostart, close the app, then repeat step 3.

If Windows rejects the driver because of Memory Integrity or blocklist: **stop and report**. Do not turn off the protection.

6. Check battery condition: `powercfg /batteryreport`, then compare Full Charge Capacity with Design Capacity. This laptop is a 2019 model, so the battery may already be worn out. **If the body is swollen, the trackpad is lifted, or the battery drains very quickly: stop and take it to service first.**

**Tests** (run `smcprobe` from the `publish/probe` folder)

| # | Step | Pass if |
|---|---|---|
| G1 | `smcprobe` | `BCLM` 1 byte; `BRSC` close to the Windows percentage; temperature plausible (around 20-45°C) |
| G2 | Note the initial BCLM. `smcprobe set 80` | "BCLM after: 80" |
| G3 | Charge battery to 50-90%, charger plugged in. Set limit = charge + 3, then `smcprobe watch` | Charging stops around the limit; current near 0 |
| G4 | Charger plugged in, set limit = charge - 5 (minimum 50), monitor for 30 minutes | Current near 0. **Note if current stays below -300 mA** |
| G5 | Restart to Windows, `smcprobe` | BCLM unchanged |
| G6 | Sleep for 15 minutes, wake, `smcprobe`. Repeat with Hibernate | BCLM unchanged and the driver still responds |
| G7 | Shut the laptop down overnight with charger, limit 65, initial charge below 60 | Morning charge is around 65% |

**Restore original state:** `smcprobe set 100`. If that fails, do an SMC reset per Apple's instructions for notebooks with a T2 chip; the reset returns `BCLM` to 100.

**Decision**

| Result | Action |
|---|---|
| G1-G6 pass | Continue to Phase 1 |
| G4 shows battery draining while plugged in | Continue, but default `ResumeAt` = `StopAt` - 5, because a wide gap actually adds cycles |
| G5 or G6 fails | Continue. The service re-applies the limit, but protection during sleep or shutdown is not guaranteed |
| G7 fails | Continue. Write in the UI that the limit does not apply when the laptop is off |
| G2 or G3 fails | Try the charge limit feature in OpenBootCamp. If it works there, compare its code. If it also fails, **stop the project** |

---

## 7. Phase 1: MVP without UI

### T2 [AGENT] Service

The logic is **already done and tested**: `GuardEngine`, `SettingsStore`, `ChargePolicy`, `SmcBattery`, `SimulatedSmc` in Core. Do not change them. This task only wraps them into a Windows service.

**Files that may be created**

| File | Contents |
|---|---|
| `src/BatteryGuard.Core/HistoryLog.cs` | per-minute CSV log |
| `src/BatteryGuard.Core/FileLog.cs` | text log |
| `src/BatteryGuard.Service/BatteryGuard.Service.csproj` | SDK `Microsoft.NET.Sdk.Worker`, `net10.0-windows`, `AssemblyName` = `BatteryGuard.Service` |
| `src/BatteryGuard.Service/Program.cs` | arguments, host, dependencies |
| `src/BatteryGuard.Service/GuardWorker.cs` | loop |
| `src/BatteryGuard.Service/DriverStarter.cs` | starts the driver |
| `tests/BatteryGuard.Tests/LogTests.cs` | tests for `HistoryLog` and `FileLog` |

Old files that may be changed: `BatteryGuard.slnx` (register the project) and `docs/DEVLOG.md`. New package allowed: `Microsoft.Extensions.Hosting.WindowsServices` version 10.x.

**Contract**

```csharp
// Core. Never throws an exception because of disk; failure = false.
public sealed class HistoryLog(string directory, TimeProvider time)
{
    public bool Append(EngineStatus status);   // at most 1 row per minute; skip if Battery is null
}
public sealed class FileLog(string path, TimeProvider time)
{
    public void Write(string message);         // thread-safe
}
// Service
public static class DriverStarter
{
    // null = RUNNING. Otherwise an English message for the log.
    public static string? EnsureRunning(TimeSpan timeout);
}
```

- `HistoryLog`: `yyyy-MM-dd.csv` file by local time, header `time,soc,currentMa,tempC,limit,state`. Numbers use `InvariantCulture`, temperature 1 decimal, temperature empty when null. When the day changes, delete CSV files named with dates older than 90 days; do not touch other files.
- `FileLog`: line `yyyy-MM-dd HH:mm:ss message`. Above 1 MB, rename to `.old` (overwrite the old one), then start a new file.
- `DriverStarter`: `ServiceController("AppleSMC")`. Not installed -> `SMC driver not installed.`; failed to start -> message containing the cause. This driver is `DEMAND_START`, so it must be started after restart.
- `GuardWorker`: call `DriverStarter`, then `Tick()` immediately, then every 30 seconds with `PeriodicTimer`. After each tick, `HistoryLog.Append`. When `Health` = `Error`, call `DriverStarter` again at most once per minute. When the gap between ticks is more than 90 seconds, log `Resumed after sleep.` Unexpected exceptions are logged and the loop keeps running. On stop, **do not** change `BCLM`.
- Data folder: `%ProgramData%\BatteryGuard` containing `settings.json`, `batteryguard.log`, and `history\`. Can be changed with `--data <folder>`.
- `--simulate`: uses `SimulatedSmc` (initial SoC 60), does not touch the driver, ticks every 1 second, and `Step()` after each tick. Default data folder becomes `%TEMP%\BatteryGuard-sim`.
- Service name `BatteryGuard`. All messages in English.

**Specific prohibitions:** do not run the service without `--simulate`, do not register it with Windows (that is T7), and do not create the pipe (that is T3).

**Mandatory tests in `LogTests.cs`**
1. Two `Append` calls in the same minute produce one row; the next minute produces two rows.
2. Header is written only once.
3. Number formatting is correct when `CultureInfo.CurrentCulture` = `id-ID`.
4. A 91-day-old file is deleted, an 89-day-old file and `notes.txt` remain.
5. A folder that cannot be written returns `false` without an exception.
6. `FileLog` rotates after 1 MB and leaves only one `.old`.

**Pass if**
1. `dotnet build` without errors and without warnings.
2. `dotnet test`: 31 old tests plus new tests, all green.
3. `dotnet run --project src/BatteryGuard.Service -- --simulate` runs for 2 minutes. The log contains no exceptions and shows the limit switching from 55 to 65 or vice versa. Show the log contents and 3 CSV rows.
4. Measure the Release-published process with `--simulate` for 2 minutes: average CPU and Private Working Set. Report against the budget; simulation ticks 30 times more often, so the numbers are not final values.
5. `git diff --stat` against the commit before T2 contains only the files above.

**Stop and ask** if the contract conflicts with the Core code, or if other packages are needed.

### T3 [AGENT] Named pipe

Command contents are **already done and tested**: `PipeProtocol.Handle` and `GuardReply` in Core. Do not change them. This task only creates the channel.

**Files that may be created:** `src/BatteryGuard.Core/PipeClient.cs`, `src/BatteryGuard.Service/PipeServer.cs`, `tests/BatteryGuard.Tests/PipeClientTests.cs`.
**Old files that may be changed:** `src/BatteryGuard.Service/Program.cs` (register `PipeServer` and the `--pipe` argument), `docs/DEVLOG.md`. No new packages.

```csharp
// Core. One connection per request.
public static class PipeClient
{
    public const string DefaultPipe = "BatteryGuard";
    // Service absent, timeout, or corrupted reply -> null. Never throws an exception because of pipe network errors.
    public static Task<GuardReply?> SendAsync(string json, string pipe = DefaultPipe, int timeoutMs = 2000, CancellationToken ct = default);
}
// Service
public sealed class PipeServer(GuardEngine engine, string pipeName, FileLog log) : BackgroundService
```

- UTF-8 without BOM, one line ending with `\n` in each direction, then the connection is closed.
- The `PipeProtocol.MaxBytes` limit is counted **while reading**, not afterwards. More than that: reply `{"ok":false,"error":"Request too long."}` then close.
- A client that is silent for more than 5 seconds is disconnected. Maximum 4 concurrent connections. Broken or disconnected clients must not stop the server.
- Created with `NamedPipeServerStreamAcl.Create`. ACL: LocalSystem and the user running the process = FullControl; Authenticated Users = `ReadWrite` only (without `CreateNewInstance`); Network SID = **Deny** FullControl. The first instance uses `PipeOptions.FirstPipeInstance`; if it fails because the name is already in use, log it and retry every 30 seconds.
- Client uses `TokenImpersonationLevel.Identification`.
- Default name `BatteryGuard`; with `--simulate` it becomes `BatteryGuard-sim`; `--pipe <name>` overrides both.

| Request | Effect |
|---|---|
| `{"cmd":"status"}` | changes nothing |
| `{"cmd":"set","stopAt":65,"resumeAt":55}` | change the limits |
| `{"cmd":"heat","enabled":true,"pauseC":40,"resumeC":37}` | `pauseC` and `resumeC` optional |
| `{"cmd":"mode","mode":"protect"}` | `protect`, `fullOnce`, or `off` |

Response: `ok` = request handled. SMC problems are in `health` (`starting`, `ok`, `error`, `conflict`) and `error`. `healthPercent` is battery health.

**Pass if** (against the `--simulate` service)
1. `PipeClient` tests: pipe does not exist -> `null` within the timeout; corrupted reply -> `null`.
2. Direct test, show output: each command; malformed JSON; 5,000-byte message; a client that connects then goes silent; 20 parallel `status` requests. After all of them, `status` still responds.
3. Show the actual pipe ACL.
4. `dotnet build` without warnings, all tests green.

### T4 [AGENT] CLI for humans and AI agents

**Files that may be created:** `src/BatteryGuard.Core/CliCommand.cs`, `src/BatteryGuard.Cli/BatteryGuard.Cli.csproj` (`net10.0`, `AssemblyName` = `batteryguard`), `src/BatteryGuard.Cli/Program.cs`, `tests/BatteryGuard.Tests/CliCommandTests.cs`. **May be changed:** `BatteryGuard.slnx`, `docs/DEVLOG.md`.

```csharp
// Core. Pure function: arguments become request JSON, or an error message.
public sealed record CliCommand(string? RequestJson, bool JsonOutput, string? Error, string? Pipe)
{
    public static CliCommand Parse(string[] args);
}
```

```
batteryguard status [--json]
batteryguard limit 55 65          start and stop, same order as the UI
batteryguard heat on|off
batteryguard full | on | off      on = protect
batteryguard help
Options for all: --json, --pipe <name>
```

- Command names are the same as the command column in the UI.
- Exit code: 0 success, 1 rejected by service, 2 invalid arguments, 3 service not running, 4 success but `health` = `error` or `conflict`.
- Normal output max 4 lines, English, example: `Holding at 61% (limit 55-65%)` then `33.5°C, health 83%, 188 cycles`. `--json` output = the service response as-is, one line. Errors go to stderr; with `--json` errors are also `{"ok":false,"error":"..."}` on stdout.
- CLI does not touch SMC.

**Pass if:** `CliCommand` has tests for each command and at least 6 invalid inputs; exit codes 0, 1, 2, 3 are shown directly against the `--simulate` service; `status --json` passes `ConvertFrom-Json`.

---

## 8. Phase 2: UI

Reference design: **transparent terminal style**, `docs/ui/terminal-1.png` and `terminal-2.png`. Exact numbers are in `docs/ui/Terminal.dc.html`; that file is reference only, **do not** embed it as a web page. The mountain image behind the window is not part of the app.

### Language

All user-visible text uses **English**: window, tray, CLI, error messages, logs, and installation scripts. Decimals use a dot (`33.5°C`). The design notes and development log are maintained in English.

### Design tokens

| Name | Value | Used for |
|---|---|---|
| Ground | `#0B0E12`, alpha 80% (`204`) | window background |
| GroundSolid | `#12161B` | background when transparency is off |
| Ink | `#EDEFF1` | primary text |
| InkSoft | `#C3C9CF` | supporting text |
| Line | white, alpha 14% | separator lines |
| Select | white, alpha 10% | selected row, command column |
| Charge | `#8FD6BD` | battery fill, title when normal |
| Band | `#F3B75E` | start-stop range, keyboard focus |
| Heat | `#FF9068` | paused due to heat |
| Idle | `#AEB6BD` | protection off or error |

JetBrains Mono Regular and Bold fonts (OFL license, files and license included, loaded with `PrivateFontCollection`), Consolas fallback. Title 24 px bold, the rest 14 px, line height 22 px. Sizes at 100% scale; use `PerMonitorV2` and multiply by `DeviceDpi / 96`.

### Transparency without lag

1. Primary target is Windows 10 22H2. Call `SetWindowCompositionAttribute` with `ACCENT_ENABLE_BLURBEHIND` (3). **Do not** use `ACCENT_ENABLE_ACRYLICBLURBEHIND` (4): the window stutters when dragged.
2. This API is undocumented by Microsoft. Confine it to one file `Backdrop.cs`; if it fails, use GroundSolid without an error message.
3. Also use GroundSolid if any of these is true: `EnableTransparency` = 0 in `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize`, High Contrast active, laptop running on battery, or Remote Desktop session.
4. Draw the entire window content to one `Format32bppPArgb` bitmap, then show it all at once. Text is drawn with GDI+ `DrawString` and `AntiAliasGridFit`. `TextRenderer` (GDI) makes letters translucent.
5. No repeating animations. Repaint only when data, selection, or typed text changes.
6. Tray menu uses solid colors.

### T5 [AGENT] Tray and main window

The logic is **already done and tested** in `src/BatteryGuard.Core/Ui`: `StatusText` (all status sentences), `UiCommand` (command column), `UiLogic` (limits and 100 bars), `HistoryReader` (chart data). Do not change them and do not rewrite their sentences elsewhere.

**Files that may be created** in `src/BatteryGuard.Tray/`: `BatteryGuard.Tray.csproj` (`net10.0-windows`, WinForms, `WinExe`, `AssemblyName` = `BatteryGuard`), `app.manifest`, `Program.cs`, `TrayIcon.cs`, `MainForm.cs`, `ScreenState.cs`, `Screen.cs`, `Theme.cs`, `Backdrop.cs`, `ScreenAccessibility.cs`. Fonts are in `Fonts/`, made embedded resources; `OFL.txt` is also copied to output.
**May be changed:** `BatteryGuard.slnx`, `docs/DEVLOG.md`. No new packages.

```csharp
// Everything that needs to be drawn. No I/O here.
public sealed record ScreenState(GuardReply? Reply, bool OnAc, bool History, int HistoryHours, HistoryBar[] Bars,
    int Row, int Start, int Stop, string Input, int Caret, bool InputFocused, string Message, string? Hover, bool Solid);
public static class Screen
{
    public static readonly Size Size = new(640, 590);
    public static void Paint(Graphics g, ScreenState s, float scale);
    public static string? HitTest(Point logicalPoint, ScreenState s);   // control id, or null
}
```

**Layout, pixels at 100% scale.** Content left x = 24, content width 592.

| Part | Position |
|---|---|
| Top bar | y 0-44, bottom line at y 44. `batteryguard` bold at x 24. `now` and `history` tabs start at x 149, height 44, left-right padding 12, active tab background white alpha 14%. `×` in 44 x 44 box at the far right |
| Status title | y 66-98, 24 px bold, color according to `Tone` |
| Description | y 100, line height 22 px, max 2 lines, InkSoft, word-wrapped |
| 100 battery bars | y 158-218. Bar i at x = 24 + i * 5.9, width 4.3. `Full` = Tone color, `Band` = Band alpha 62%, `Empty` = white alpha 16% |
| Range line | y 222-226, from bar `Start` to `Stop`, Band color. Only when `Guarded` |
| Range labels | baseline y 238, Band color. Start right-aligned 6 px left of the line, Stop left-aligned 6 px right of the line, kept inside the content |
| Three settings rows | start y 254, height 44. Selected row highlight x 12-628, white alpha 10%. Label x 24. `‹` at 480-524, bold value centered 524-584, `›` at 584-628 |
| Numbers | y 396: `temp 33.5°C   health 83%   cycles 188`, names InkSoft, values bold Ink, spacing 32 |
| Reply line | y 460, InkSoft |
| Command column | y 486-532, x 24-616, white alpha 9%, corner radius 4. `>` bold Tone color at x 38, text x 58. Empty: `limit 55 65` InkSoft |
| Bottom buttons | line at y 546, height 44, x starting at 24, spacing 24. Shortcut button bold Ink, its label InkSoft |

Row labels: `start charging at`, `stop charging at`, `pause when battery hits 40°C` (the number comes from `HeatPauseC`; value `on` or `off`). Bottom buttons: `F2 charge to 100% once` / `F2 cancel full charge`, `F3 turn protection off` / `F3 turn protection on`; if the service is unreachable or `Health` = error: only `F5 reconnect`.

**Behavior**
- No Windows frame; drag the window via the top bar. Corner radius 8, border white alpha 22%. Not resizable. Last position remembered and always inside the screen.
- Up/down arrows select the row; left/right 1%, Shift + left/right 5%; `‹` `›` buttons can be held. Use `UiLogic.MoveStart/MoveStop`. The screen changes immediately, `UiCommand.SetLimits` is sent 400 ms after the last change. While waiting, status replies must not overwrite numbers being edited.
- When the command column has text, left/right move the text cursor. Typing letters fills the column directly. Enter runs `UiCommand.Parse`. Max 60 characters; Ctrl+V supported.
- Tab switches tabs. F2, F3, F5 as above. Esc clears the command column, or closes the window if already empty.
- `ok:false` replies are shown in the reply line. That line is cleared on the next action.
- Status is fetched via `PipeClient` every 5 seconds while the window is open, 30 seconds while closed, and immediately after a command. `OnAc` from `SystemInformation.PowerStatus`.
- Tray: percentage number icon, background Tone color. Left click opens or closes the window. Menu: `Open BatteryGuard`, `Charge to 100% once`, `Turn protection off` / `on`, `Close tray icon`. Release the old icon handle with `DestroyIcon`. Restore the icon when Explorer restarts.
- Single instance; a second instance opens the first instance's window.
- Closing the window disposes the form and its bitmaps. The service does not stop.
- Arguments: `--pipe <name>`, `--history <folder>` (default `%ProgramData%\BatteryGuard\history`), `--show` (open the window immediately), `--render <folder>`. Invalid arguments: exit code 2.
- `--render <folder>`: no window and no service, save PNGs from `Screen.Paint` over GroundSolid: `holding`, `charging`, `heat`, `fullonce`, `off`, `battery`, `noservice`, `conflict`, `history` (sample data), each at scale 1 and 2. For `holding` also create a transparent Ground version over white and black backgrounds.

**Pass if**
1. Build without warnings; all old tests green.
2. `--render` output compared with `docs/ui/terminal-1.png` and `terminal-2.png`: no text clipped, overlapping, or outside its box.
3. Against the `--simulate` service: every button, shortcut, and command tried; the results match `batteryguard status`.
4. The UI remains draggable and clickable when the service is stopped, then recovers on its own.
5. Open-close the window 50 times: GDI object count and memory do not keep rising.
6. Performance budget measured and reported.

### T6 [AGENT] History tab

Use `HistoryReader.Read` in the background, refreshed every minute while the tab is open. Drawn by `Screen`, no extra packages.

| Part | Position |
|---|---|
| Title | y 66-98, Ink: `Battery, last 24 hours` or `Battery, last 7 days` |
| `battery level` | y 116, InkSoft |
| Charge chart | y 144-284. Bar i at x = 68 + i * 7, width 5, Charge color. Scale from `SocRange`. Start-Stop range shaded Band alpha 26%, its label at x 24 |
| `battery temperature` | y 302, InkSoft |
| Temperature chart | y 330-426, InkSoft color, scale from `TempRange`. Heat line 1.5 px at `HeatPauseC`, its label at x 24 |
| Time axis | y 434: `24 hours ago` or `7 days ago` on the left, `now` on the right |

Bars without data are not drawn. If everything is empty: `No history yet. Charts appear after a few minutes.` Commands `history` and `history 7` select the range.

**Pass if:** 7 days of data (about 10,000 rows) displays in under 1 second without freezing the UI; an empty folder and corrupted rows do not cause a crash.

---

## 9. Phase 3: installation and final tests

### T7 [AGENT] Icon, packages, and installation

`scripts/install.ps1`, `scripts/uninstall.ps1`, and `assets/BatteryGuard.ico` are **already done**. Do not change them; if something is wrong, stop and report.

**May be changed:** `*.csproj` of Service, Cli, and Tray; `MainForm.cs` only for the window icon; `.gitignore`; `docs/DEVLOG.md`. **May be created:** `scripts/build.ps1`.

- `ApplicationIcon` = `..\..\assets\BatteryGuard.ico` and `Version` = `1.0.0` in all three.
- CLI `AssemblyName` becomes `batteryguard-cli`, because `batteryguard.exe` and `BatteryGuard.exe` collide in one folder. Users still type `batteryguard` via `bin\batteryguard.cmd` created by the installer.
- `build.ps1`: `dotnet test`, empty `publish/app`, publish Service, Tray, Cli, and Probe to `publish/app` (`-c Release -r win-x64 --self-contained false`), copy `uninstall.ps1`. Stop if any step fails.
- The installer refuses to run if model, driver, driver signature, or runtime do not match, and only declares `DONE` after the service is proven to control the battery.

**Pass if:** install, uninstall, and install again end with `DONE`; ACL of `%ProgramData%\BatteryGuard` grants write access only to SYSTEM and Administrators; tray runs without admin rights; after restart the service and tray start on their own and `BCLM` is correct; all performance budget rows measured on the installed version.

### T8 [HUMAN] 7-day test

| # | Test | Pass if |
|---|---|---|
| U1 | Normal use for 3 days with charger | Percentage stays around 55-65 |
| U2 | Restart 3 times, sleep 5 times | Status is correct again within 1 minute |
| U3 | Stop the service via Task Manager | Service restarts; limit not lost |
| U4 | Charge to full once | Reaches 100%, then status becomes Holding |
| U5 | Unplug charger, use until below 55, plug back in | Charges to 65 then stops |
| U6 | Lower the heat limit to 30°C temporarily | HeatPause status appears; restore to 40 |
| U8 | Let it drain from 77% while plugged in | Held at 55-65%, does not rise above 65 |
| U9 | Shut down overnight with charger | Morning percentage does not rise above the limit |
| U7 | Check the CSV history | No rapid repeated BCLM rewrites |

---

## 10. Risks

| Risk | Mitigation |
|---|---|
| `BCLM` cannot be written from Windows on this model | Phase 0 finds it before much cost is spent |
| Driver blocked by Windows updates | Clear error status. Alternative: PawnIO module `AppleT2Smc` if it later supports `BCLM` |
| Wrong SMC write | Only one function may write, one key, range 50-100, always read back |
| Other SMC apps contend for the driver | Retry 2 seconds, then busy or conflict status |
| Old battery already swollen or damaged | Software cannot fix it. Stop using it and take it to service |

---

## 11. Prompt for the executor

```
Read docs/DESIGN.md and docs/DEVLOG.md to the end. Follow section 4 without exception.
Do only task T0. Run every command in "Pass if" and
show its output. If this task is marked [HUMAN], stop and
give me the steps. Do not start the next task.
```
Replace `T0` for each session. After T1, paste the `smcprobe` output and G1-G7 results into the T2 session.

---

## 12. References

- OpenBootCamp (MIT), driver access and `BCLM` on Windows: https://github.com/jorgechavezxyz/OpenBootCamp
- Technical notes on SMC on T2 Macs: https://github.com/jorgechavezxyz/t2-mac-research
- `BCLM` test on MacBookPro16,1 (Linux): https://github.com/t2linux/linux-t2-patches/pull/69
- RPMac, SMC access on MacBookPro16,1 from Windows: https://github.com/golirt1/RPMAC
- Charge limit behavior on Intel MacBooks: https://apphousekitchen.com/aldentes-behavior-on-intel-macbooks/
- .NET support lifecycle: https://dotnet.microsoft.com/platform/support/policy
