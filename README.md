# BatteryGuard

BatteryGuard adalah aplikasi Windows (.NET 10) untuk menjaga baterai MacBook yang menjalankan Windows tetap di rentang pengisian yang dipilih. Charger boleh tetap tercolok, tetapi pengisian dihentikan dan dilanjutkan otomatis dengan menulis batas pengisian `BCLM` pada SMC Apple melalui driver `AppleSMC`.

![Tampilan utama BatteryGuard](docs/ui/jendela-utama.png)

> **Peringatan:** proyek ini menulis nilai ke SMC dan hanya diuji pada **MacBook Pro 16 inci 2019 (MacBookPro16,1)** dengan Windows 10 Pro 22H2. Jangan gunakan pada perangkat lain. Baca bagian [Prasyarat](#prasyarat) dan [Batasan dan peringatan](#batasan-dan-peringatan) sebelum memasang.

## Fitur

- **Batas pengisian (Sailing):** berhenti mengisi di batas atas (default 65%) dan mulai lagi di batas bawah (default 55%). Rentang dapat diatur lewat tray atau CLI.
- **Perlindungan panas:** pengisian dijeda saat suhu baterai mencapai 40 °C dan dilanjutkan setelah turun ke 37 °C.
- **Mode:** `Protect` (default), `Full once` (isi penuh 100% sekali lalu kembali), dan `Off` (BCLM 100).
- **Service Windows:** berjalan sebagai `LocalSystem` dengan start otomatis (delayed), tetap bekerja tanpa jendela terbuka dan pulih sendiri saat gagal.
- **Tray WinForms:** status baterai, batas, pengaturan, dan grafik riwayat 24 jam / 7 hari. Tanpa Electron/WebView.
- **CLI:** `batteryguard status`, `limit`, `heat`, `full`, `on`, `off`, dengan output `--json` untuk otomasi.
- **Probe SMC:** `smcprobe.exe` untuk membaca kunci SMC dan (khusus pengujian) menulis `BCLM`. 

## Prasyarat

- Windows 10/11 x64.
- **MacBookPro16,1** atau **MacBookPro16,4** (hanya model ini yang lolos pengecekan installer).
- **Driver `AppleSMC`** dari [Macs Fan Control 1.5.16](https://github.com/crystalidea/macs-fan-control/releases/tag/v1.5.16) — tidak disertakan dalam repo ini. Driver harus berstatus `RUNNING` dan bertanda tangan valid.
- **.NET 10 Desktop Runtime** untuk menjalankan aplikasi hasil build (memakai publish framework-dependent), dan **.NET 10 SDK** untuk build dari sumber.
- Tutup `MacsFanControl.exe` saat BatteryGuard dipakai; SMC hanya dapat dibuka satu proses pada satu waktu.

## Build dan tes

Jalankan dari PowerShell di root repo:

```powershell
.\scripts\build.ps1
```

Skrip ini menjalankan seluruh tes lalu mem-publish empat program ke `publish\app`:

- `BatteryGuard.Service.exe` — service Windows
- `BatteryGuard.exe` — tray/aplikasi jendela
- `batteryguard-cli.exe` — CLI (`batteryguard` setelah dipasang)
- `smcprobe.exe` — probe SMC

## Instalasi

Jalankan **Windows PowerShell 5.1 64-bit sebagai Administrator**:

```powershell
$ps = "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe"
Start-Process $ps -Verb RunAs -Wait -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-File','<path-ke-repo>\scripts\install.ps1','-Source','<path-ke-repo>\publish\app'
```

Installer akan memeriksa model, driver, tanda tangan driver, runtime, menyalin program ke `C:\Program Files\BatteryGuard`, membuat service, mengatur ACL `%ProgramData%\BatteryGuard`, menambahkan `batteryguard` ke PATH, serta membuat shortcut dan autostart. Log ada di `%TEMP%\batteryguard-install.log`; baris terakhir harus `DONE`.

### Uninstall

Jalankan `scripts\uninstall.ps1` dengan cara yang sama (Administrator, PowerShell 5.1). Uninstaller menghentikan dan menghapus service, folder program, entri PATH, autostart, shortcut, dan mengembalikan `BCLM` ke 100. Driver `AppleSMC` tetap dibiarkan.

## Penggunaan CLI

```powershell
batteryguard status
batteryguard status --json
batteryguard limit 55 65     # resumeAt 55%, stopAt 65%
batteryguard heat on
batteryguard heat off
batteryguard full            # isi penuh 100% sekali
batteryguard on              # mode Protect
batteryguard off             # matikan perlindungan (BCLM 100)
```

Batas yang valid: `resumeAt` minimal 50%, `resumeAt` dan `stopAt` berbeda minimal 5 poin, `stopAt` maksimal 100%. Pengaturan juga dapat diubah lewat jendela tray.

## Cara kerja

Nilai `BCLM` adalah batas atas pengisian. Untuk membuat batas bawah, BatteryGuard memindahkan nilainya:

| Kondisi | Nilai BCLM | Status |
|---|---|---|
| Persentase baterai >= batas atas | batas bawah (mis. 55) | `Holding` |
| Persentase baterai <= batas bawah | batas atas (mis. 65) | `Charging` |
| Suhu >= 40 °C sampai turun ke 37 °C | 50 | `HeatPause` |
| Mode Full once | 100 lalu kembali otomatis | `FullOnce` |
| Mode Off | 100 | `Off` |

Jika service berhenti mendadak pada mode Protect, `BCLM` tetap berada di nilai terakhir (50–65). Jeda panas tidak dapat menahan pengisian bila baterai di bawah 50%.

## Struktur repo

```text
src/BatteryGuard.Core/      logika kebijakan, SMC, named pipe, log, pengaturan
src/BatteryGuard.Service/   service Windows dan named pipe server
src/BatteryGuard.Cli/       CLI batteryguard-cli
src/BatteryGuard.Tray/      aplikasi tray WinForms
src/BatteryGuard.Probe/     smcprobe.exe untuk membaca/menguji SMC
tests/BatteryGuard.Tests/   tes unit
scripts/                    build.ps1, install.ps1, uninstall.ps1
docs/                       log pengujian dan aset desain UI
PLAN.md, PROGRESS.md        catatan perancangan dan riwayat pengerjaan
NOTICE.txt                  atribusi pihak ketiga
```

## Batasan dan peringatan

- Proyek ini adalah utilitas lokal untuk perangkat dan versi Windows tertentu, bukan produk umum. Pengujian di perangkat lain di luar MacBookPro16,1 belum dilakukan.
- Aplikasi memerlukan driver pihak ketiga bertanda tangan (`AppleSMC` dari Macs Fan Control). Jangan menonaktifkan Memory Integrity, Secure Boot, atau antivirus untuk menjalankannya.
- Menulis SMC dapat memengaruhi perangkat keras. Gunakan dengan risiko sendiri dan pastikan memiliki titik pemulihan (restore point) Windows.
- Versi saat ini adalah **1.0.0**. Perubahan 1.0.1 sempat di-rollback karena bug pengisian ulang 1% saat `stopAt` dinaikkan di atas persentase baterai saat itu.
- Hanya `BCLM` yang ditulis; aplikasi tidak mengubah kunci SMC lain.

## Lisensi dan kredit

Dirilis di bawah lisensi [MIT](LICENSE).

- Akses driver `\\.\APPLESMC` diadaptasi dari [OpenBootCamp](https://github.com/jorgechavezxyz/OpenBootCamp) (MIT) — lihat [NOTICE.txt](NOTICE.txt).
- Font [JetBrains Mono](https://www.jetbrains.com/lp/mono/) disertakan dengan lisensi SIL Open Font License 1.1 — lihat `src/BatteryGuard.Tray/Fonts/OFL.txt`.
