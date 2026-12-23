# BatteryGuard: rencana pembuatan aplikasi manajemen baterai untuk Windows

**Tujuan:** charger boleh dicolok terus, tetapi baterai ditahan di sekitar 55-65% dan tidak diisi saat panas.
**Perangkat:** MacBook Pro 16" 2019 (Intel, chip T2), Windows 10 Pro 22H2 berjalan langsung dari SSD USB eksternal.
**Pembaca:** pemilik laptop (bagian 1-3) dan AI coding agent yang mengeksekusi (bagian 4 dan seterusnya).

---

## 1. Ringkasan

Aplikasinya 100% aplikasi Windows. macOS tidak dipakai. Letak Windows di SSD eksternal tidak mengubah desain.

Satu bagian tetap khusus MacBook: **tombol untuk menghentikan pengisian**. Windows tidak punya perintah umum "berhenti mengisi di 65%". Di laptop ini yang mengatur pengisian adalah SMC di chip T2, dan batasnya disimpan di nilai bernama `BCLM`.

```mermaid
flowchart LR
  UI[Aplikasi tray] --> SVC[Service Windows]
  CLI[CLI untuk AI agent] --> SVC
  SVC --> CORE[Logika 55-65% dan suhu]
  CORE --> DRV[Driver AppleSMC]
  DRV --> SMC[SMC di chip T2: BCLM]
  SMC --> BAT[Pengisian baterai]
```

Hanya kotak "Driver AppleSMC" dan "SMC" yang khusus MacBook. Kodenya dikurung di satu file (`AppleSmcTransport.cs`).

### Status bukti

| Hal | Status |
|---|---|
| `BCLM` membatasi pengisian di MacBookPro16,1 | Terbukti di Linux |
| SMC bisa diakses dari Windows di MacBookPro16,1 | Terbukti untuk kipas dan sensor |
| Batas tetap berlaku saat Windows berjalan, tidur, atau mati | Menurut dokumentasi AlDente, ya; ada pengguna yang melaporkan gagal |
| `BCLM` **ditulis dari Windows** di MacBookPro16,1 | **Terbukti di laptop ini, 23 Desember 2026** |
| Logika 55-65%, jeda panas, pembacaan data | Sudah ditulis, lolos 81 tes dengan SMC simulasi |

### Hasil audit 23 Desember 2026

| Hal | Hasil | Dampak |
|---|---|---|
| Model | MacBookPro16,1 | Sesuai |
| Baterai | 84% (73.860 / 87.900) | Layak dilanjutkan; tidak ada tanda fisik rusak |
| Angka dari Windows | Cycle count 0; kapasitas berlabel mWh tetapi kemungkinan mAh x 10 | Jangan dipakai. Baca `B0CT`, `B0FC`, `B0DC` dari SMC; terukur 188 siklus, 7333 / 8790 mAh = 83% |
| Driver SMC | **Terpasang dan RUNNING (T1A)**, versi 1.0.7.0, demand start. Sebelumnya belum ada; `ACPI\\APP0001` hanya memakai null driver Apple | Dipasang pada T1. Jangan membuat driver sendiri |
| Memory Integrity | Tidak aktif | Bukan penghalang. Jangan diubah |
| SSD | Enclosure USB (RTL9210), bukan Thunderbolt | Akses SMC tidak terpengaruh. Uji sleep (G6) lebih penting |
| Sleep | S3 dan Hibernate | G6 menguji keduanya |
| SDK .NET 10 | Belum ada | Dipasang pemilik sebelum T0 |
| Komponen Boot Camp | Berjalan normal | Biarkan. Jangan dihentikan atau dihapus |
| Beban awal | CPU 12,26%, RAM 17 GB, termasuk agent | Hanya konteks; anggaran performa diukur per proses |

**T4B, 23 Desember 2026:** service mengendalikan baterai asli. Mengisi menyala dalam 6 detik, berhenti dalam 5 detik, CPU 0,005%, memori 7 MB.

### Hasil Fase 0: lulus

| Uji | Hasil |
|---|---|
| G1 baca | Lulus. `BRSC` selisih 1% dari Windows |
| G2 tulis | Lulus |
| G3 berhenti mengisi | Lulus. Berhenti tepat di 78%, arus rata-rata -6 mA |
| G4 di atas batas | Ditahan, rata-rata -10,5 mA. Sailing 55-65 aman dipakai |
| G5 restart | Lulus. Sempat -550 mA sesaat setelah boot, lalu normal |
| G6 sleep S3 | Lulus. Driver tetap RUNNING. Hibernate belum diuji |
| G7 mati semalaman | Dipindah ke T8 |

**Fase 0 menentukan proyek lanjut atau berhenti. Jangan membuat UI sebelum Fase 0 lolos.**

---

## 2. Keputusan dan asumsi

Yang bertanda (A) adalah asumsi karena belum dijawab. Ubah di sini sebelum eksekusi bila tidak cocok.

| Topik | Keputusan | Alasan |
|---|---|---|
| Fitur v1 (A) | Batas charging, Sailing, Heat Protection, monitor, CLI | Semua kandidat; Fase 1 sudah berguna walau sisanya ditunda |
| macOS (A) | Dianggap tidak tersedia | Semua tes dan pemulihan bisa dilakukan tanpa macOS |
| Eksekutor (A) | Netral, model apa pun | Tugas kecil, dengan kriteria lulus yang bisa dijalankan |
| Bahasa program | C# / .NET 10, WinForms | Akses driver dan service Windows langsung. .NET 8 sudah habis masa dukungannya (10 Nov 2026); .NET 10 sampai Nov 2028. Tauri + Rust menambah dua lapis tanpa manfaat di sini |
| Driver | `AppleSMC` yang dibawa Macs Fan Control 1.5.16 | Sudah ditandatangani, mendukung T2, dan bisa menulis `BCLM`. Modul T2 PawnIO yang ditandatangani hanya boleh menulis kunci kipas |
| Default | Berhenti 65%, mulai lagi 55%, jeda di 40°C, lanjut di 37°C | Dari diskusi awal; bisa diubah pengguna |
| Batas terendah | 50% | Rentang yang dipakai OpenBootCamp di Windows |

**Arti "powerful" di sini:** andal, bukan banyak fitur. Batas tetap benar setelah sleep, restart, dan crash, dan bisa dikendalikan AI agent.

**Di luar v1:** kontrol kipas, kalibrasi otomatis, menguras baterai saat dicolok, merek laptop lain, akses jaringan.

### Anggaran performa (wajib, diuji di T5, T6, T7)

Angka ini target desain, belum hasil pengukuran.

| Ukuran | Target |
|---|---|
| CPU service dan tray saat jendela tertutup | rata-rata di bawah 0,1% selama 10 menit, untuk tiap proses |
| Memori service (Private Working Set) | di bawah 40 MB |
| Memori tray, jendela tertutup / terbuka | di bawah 40 MB / 80 MB |
| Klik ikon sampai jendela tampil | di bawah 500 ms; pertama kali di bawah 1 detik |
| Nilai batas diubah | langsung terlihat di layar, tanpa menunggu service |
| Pekerjaan di UI thread | tidak ada yang lebih dari 50 ms |

Cara mencapainya:
- UI thread tidak pernah memanggil pipe, membaca file, atau menunggu. Semua lewat `async`, dengan batas waktu 2 detik.
- Jendela dibuat saat dibuka dan di-`Dispose` saat ditutup. Yang selalu hidup hanya ikon tray.
- Gambar ulang hanya bila data berubah, dengan `DoubleBuffered = true`. Tidak ada animasi yang berjalan terus.
- Tanpa WebView, Electron, atau library UI. Font tambahan hanya dua file JetBrains Mono.
- Bila target memori gagal, laporkan angkanya. Jangan mengganti teknologi tanpa persetujuan.

---

## 3. Cara kerja Sailing

`BCLM` hanya batas atas. Batas bawah dibuat dengan memindahkan nilainya:

```
65% ───●───────────────╮                      ╭──● capai 65 → BCLM = 55 (tahan)
      ╱                 ╲ turun alami, pelan ╱
55% ─╯                   ╰───────●──────────╯
                                 capai 55 → BCLM = 65 (isi)
```

| Kondisi | Nilai BCLM | Status |
|---|---|---|
| SoC >= 65 | 55 | Holding |
| SoC <= 55 | 65 | Charging |
| Di antara keduanya | ikut status terakhir; saat baru menyala: tahan, kecuali pengisian ke batas atas sedang berjalan | |
| Batas atas dinaikkan pengguna, SoC di bawahnya | batas atas baru | Charging, langsung |
| Pengaturan lain diubah | tidak berubah | status terakhir dipertahankan |
| Suhu >= 40°C, sampai turun ke 37°C | 50 | HeatPause |
| "Isi penuh sekali" | 100, lalu kembali otomatis | FullOnce |
| Dimatikan pengguna | 100 | Off |

Bila aplikasi crash, `BCLM` tertinggal di nilai terakhir. Pada mode Protect nilainya 50-65, jadi baterai tetap terlindungi. Pada FullOnce nilainya 100 sampai service hidup lagi.

**Keterbatasan:** jeda panas tidak bisa menghentikan pengisian bila isi baterai di bawah 50%.

---

## 4. Aturan untuk agent (wajib)

1. Kerjakan **satu tugas per sesi**, berurutan. Commit setelah semua kriteria lulus.
2. Tugas bertanda **[MANUSIA]** dilakukan pemilik di laptopnya. Jangan mengarang hasilnya. Berhenti dan minta hasilnya.
3. SMC hanya boleh ditulis lewat `SmcBattery.EnsureLimit`. **Hanya kunci `BCLM`, hanya 50-100.** Jangan pernah menulis kunci lain, termasuk untuk mencoba-coba.
4. Jangan mematikan Memory Integrity, Secure Boot, blocklist driver, atau antivirus. Jangan memakai test signing.
5. Jangan mengubah `ChargePolicy.cs`, `Smc.cs`, `GuardEngine.cs`, `SettingsStore.cs`, `SimulatedSmc.cs`, `PipeProtocol.cs`, folder `Core/Ui`, atau tes yang ada agar tes lulus. Bila tampak salah, berhenti dan jelaskan.
6. Jangan menambah paket NuGet selain yang disebut di tugas.
7. Bila satu kriteria gagal 3 kali, berhenti dan laporkan perintah, output, dan dugaan sebab.
8. File tes yang sudah ada **terkunci**. Agent boleh menambah tes baru, tetapi tidak boleh mengubah, melewati, atau menghapus tes lama.
9. Mulai sesi dengan membaca `PROGRESS.md`. Akhiri sesi dengan menambah satu entri: tugas, hasil tiap kriteria, keputusan kecil yang diambil, jumlah percobaan, dan perkiraan token.
10. "Lulus" harus dibuktikan dengan output perintah asli, bukan pernyataan. Pemilik boleh meminta peninjauan model lain, tetapi tidak wajib.
11. Jangan menyalin kode dari ChargeGuard (lisensi nonkomersial). OpenBootCamp berlisensi MIT; atribusinya ada di `NOTICE.txt`.

---

## 5. Struktur

```
BatteryGuard/
  PLAN.md  PROGRESS.md  NOTICE.txt  BatteryGuard.slnx
  docs/ui/                    SUDAH ADA  gambar dan sumber desain UI
  src/BatteryGuard.Core/      SUDAH ADA  logika, pembacaan SMC, akses driver
  src/BatteryGuard.Probe/     SUDAH ADA  smcprobe.exe untuk Fase 0
  src/BatteryGuard.Service/   T2, T3     loop dan named pipe (LocalSystem)
  src/BatteryGuard.Cli/       T4         batteryguard.exe
  src/BatteryGuard.Tray/      T5, T6     UI WinForms
  scripts/                    T7         install.ps1, uninstall.ps1
  tests/BatteryGuard.Tests/   SUDAH ADA  120 kasus tes setelah pembaruan 7
```

### Kunci SMC yang dibaca

| Kunci | Isi | Format |
|---|---|---|
| `BCLM` | Batas pengisian, % (satu-satunya yang ditulis) | 1 byte |
| `BRSC` | Isi baterai, % | 2 byte big-endian |
| `B0AC` | Arus, mA; positif = mengisi | 2 byte big-endian, bertanda |
| `TB0T` | Suhu baterai, °C | 2 byte big-endian dibagi 256, atau 4 byte float little-endian |
| `B0CT` | Cycle count | 2 byte big-endian |
| `B0FC` | Kapasitas penuh sekarang, mAh | 2 byte big-endian |
| `B0DC` | Kapasitas desain, mAh | 2 byte **little-endian** (terukur di laptop ini) |

Persentase dari SMC bisa berbeda beberapa persen dari ikon Windows. Logika selalu memakai `BRSC`; UI menampilkan `BRSC`.

### Driver `\\.\APPLESMC`

- Hanya satu program boleh membukanya pada satu waktu. Error 5 berarti sedang dipakai.
- Buka, kerjakan, tutup di setiap panggilan. Jangan menyimpan handle.
- Macs Fan Control, OpenBootCamp, atau aplikasi SMC lain harus ditutup.

---

## 6. Fase 0: pembuktian di laptop asli

### T0 [AGENT] Bangun smcprobe
Prasyarat: `dotnet --list-sdks` menampilkan versi 10. Bila tidak, berhenti dan minta pemilik memasangnya.
```
dotnet test
dotnet publish src/BatteryGuard.Probe -c Release -r win-x64 --self-contained -o publish/probe
```
**Lulus bila:** 20 tes hijau dan `publish/probe/smcprobe.exe` ada. Bila restore paket tes gagal, ganti versinya dengan yang dihasilkan `dotnet new xunit`.

### T1 [MANUSIA] Uji di MacBook

**Persiapan**
1. Buat Windows restore point dan catat versi Windows (`winver`).
2. Cek model: `(Get-CimInstance Win32_ComputerSystem).Model`. Harapannya `MacBookPro16,1` atau `MacBookPro16,4`.
3. Buka PowerShell sebagai Administrator: `sc.exe query AppleSMC`.
   - `RUNNING`: lanjut ke pengujian.
   - `STOPPED`: `sc.exe start AppleSMC`.
   - Tidak ada: unduh Macs Fan Control 1.5.16 dari
     `https://github.com/crystalidea/macs-fan-control/releases/download/v1.5.16/macsfancontrol_setup.exe`
4. Sebelum memasangnya, jalankan `Get-FileHash macsfancontrol_setup.exe`. SHA-256 harus
   `a87e90fb6bee36be1a8076f79b9a90c79ad386680b26485eb04705e09bb8439c`. **Bila beda, jangan dipasang.**
5. Pasang, biarkan kipas di Auto, matikan autostart-nya, tutup aplikasinya, lalu ulangi langkah 3.

Bila Windows menolak driver karena Memory Integrity atau blocklist: **berhenti dan laporkan**. Jangan mematikan perlindungannya.

6. Cek kondisi baterai: `powercfg /batteryreport`, lalu bandingkan Full Charge Capacity dengan Design Capacity. Laptop ini keluaran 2019, jadi baterainya mungkin sudah aus. **Bila bodi menggembung, trackpad terangkat, atau baterai cepat sekali habis: berhenti dan bawa ke servis dulu.**

**Pengujian** (jalankan `smcprobe` dari folder `publish/probe`)

| # | Langkah | Lulus bila |
|---|---|---|
| G1 | `smcprobe` | `BCLM` 1 byte; `BRSC` mendekati persen di Windows; suhu masuk akal (sekitar 20-45°C) |
| G2 | Catat BCLM awal. `smcprobe set 80` | "BCLM after: 80" |
| G3 | Isi baterai 50-90%, charger terpasang. Set batas = isi + 3, lalu `smcprobe watch` | Pengisian berhenti di sekitar batas; arus mendekati 0 |
| G4 | Charger terpasang, set batas = isi - 5 (minimal 50), pantau 30 menit | Arus mendekati 0. **Catat bila arus terus di bawah -300 mA** |
| G5 | Restart ke Windows, `smcprobe` | BCLM tidak berubah |
| G6 | Tidurkan 15 menit, bangunkan, `smcprobe`. Ulangi dengan Hibernate | BCLM tidak berubah dan driver masih menjawab |
| G7 | Matikan laptop semalam dengan charger, batas 65, isi awal di bawah 60 | Isi paginya sekitar 65% |

**Mengembalikan semula:** `smcprobe set 100`. Bila tidak bisa, lakukan SMC reset sesuai petunjuk Apple untuk notebook dengan chip T2; reset mengembalikan `BCLM` ke 100.

**Keputusan**

| Hasil | Tindakan |
|---|---|
| G1-G6 lulus | Lanjut Fase 1 |
| G4 menunjukkan baterai terkuras saat dicolok | Lanjut, tetapi default `ResumeAt` = `StopAt` - 5, karena jarak lebar justru menambah cycle |
| G5 atau G6 gagal | Lanjut. Service memasang ulang batas, tetapi perlindungan saat tidur atau mati tidak dijanjikan |
| G7 gagal | Lanjut. Tulis di UI bahwa batas tidak berlaku saat laptop mati |
| G2 atau G3 gagal | Coba fitur charge limit di OpenBootCamp. Bila di sana berhasil, bandingkan kodenya. Bila gagal juga, **hentikan proyek** |

---

## 7. Fase 1: MVP tanpa UI

### T2 [AGENT] Service

Logikanya **sudah jadi dan teruji**: `GuardEngine`, `SettingsStore`, `ChargePolicy`, `SmcBattery`, `SimulatedSmc` di Core. Jangan mengubahnya. Tugas ini hanya membungkusnya menjadi service Windows.

**File yang boleh dibuat**

| File | Isi |
|---|---|
| `src/BatteryGuard.Core/HistoryLog.cs` | catatan CSV per menit |
| `src/BatteryGuard.Core/FileLog.cs` | log teks |
| `src/BatteryGuard.Service/BatteryGuard.Service.csproj` | SDK `Microsoft.NET.Sdk.Worker`, `net10.0-windows`, `AssemblyName` = `BatteryGuard.Service` |
| `src/BatteryGuard.Service/Program.cs` | argumen, host, dependency |
| `src/BatteryGuard.Service/GuardWorker.cs` | loop |
| `src/BatteryGuard.Service/DriverStarter.cs` | menyalakan driver |
| `tests/BatteryGuard.Tests/LogTests.cs` | tes `HistoryLog` dan `FileLog` |

File lama yang boleh diubah: `BatteryGuard.slnx` (mendaftarkan proyek) dan `PROGRESS.md`. Paket baru yang boleh: `Microsoft.Extensions.Hosting.WindowsServices` versi 10.x.

**Kontrak**

```csharp
// Core. Tidak pernah melempar exception karena disk; gagal = false.
public sealed class HistoryLog(string directory, TimeProvider time)
{
    public bool Append(EngineStatus status);   // paling banyak 1 baris per menit; lewati bila Battery null
}
public sealed class FileLog(string path, TimeProvider time)
{
    public void Write(string message);         // thread-safe
}
// Service
public static class DriverStarter
{
    // null = RUNNING. Selain itu pesan bahasa Inggris untuk log.
    public static string? EnsureRunning(TimeSpan timeout);
}
```

- `HistoryLog`: file `yyyy-MM-dd.csv` menurut waktu lokal, header `time,soc,currentMa,tempC,limit,state`. Angka memakai `InvariantCulture`, suhu 1 desimal, suhu kosong bila null. Saat hari berganti, hapus file CSV bernama tanggal yang lebih tua dari 90 hari; jangan menyentuh file lain.
- `FileLog`: baris `yyyy-MM-dd HH:mm:ss message`. Di atas 1 MB, ganti nama menjadi `.old` (timpa yang lama), lalu mulai file baru.
- `DriverStarter`: `ServiceController("AppleSMC")`. Tidak terpasang -> `SMC driver not installed.`; gagal menyala -> pesan berisi penyebabnya. Driver ini `DEMAND_START`, jadi wajib dinyalakan setelah restart.
- `GuardWorker`: panggil `DriverStarter`, lalu `Tick()` segera, kemudian tiap 30 detik dengan `PeriodicTimer`. Setelah tiap tick, `HistoryLog.Append`. Bila `Health` = `Error`, panggil lagi `DriverStarter` paling sering sekali per menit. Bila jeda antar tick lebih dari 90 detik, catat `Resumed after sleep.` Exception tak terduga dicatat dan loop tetap jalan. Saat berhenti, **jangan** mengubah `BCLM`.
- Folder data: `%ProgramData%\BatteryGuard` berisi `settings.json`, `batteryguard.log`, dan `history\`. Bisa diganti dengan `--data <folder>`.
- `--simulate`: memakai `SimulatedSmc` (Soc awal 60), tidak menyentuh driver, tick tiap 1 detik, dan `Step()` setelah tiap tick. Folder data default menjadi `%TEMP%\BatteryGuard-sim`.
- Nama service `BatteryGuard`. Semua pesan bahasa Inggris.

**Larangan khusus:** jangan menjalankan service tanpa `--simulate`, jangan mendaftarkannya ke Windows (itu T7), dan jangan membuat pipe (itu T3).

**Tes wajib di `LogTests.cs`**
1. Dua `Append` dalam menit yang sama menghasilkan satu baris; menit berikutnya dua baris.
2. Header hanya ditulis sekali.
3. Format angka benar saat `CultureInfo.CurrentCulture` = `id-ID`.
4. File 91 hari dihapus, file 89 hari dan `notes.txt` tetap ada.
5. Folder yang tidak bisa ditulis mengembalikan `false` tanpa exception.
6. `FileLog` berputar setelah 1 MB dan hanya menyisakan satu `.old`.

**Lulus bila**
1. `dotnet build` tanpa error dan tanpa warning.
2. `dotnet test`: 31 tes lama ditambah tes baru, semuanya hijau.
3. `dotnet run --project src/BatteryGuard.Service -- --simulate` berjalan 2 menit. Log tidak berisi exception dan menunjukkan batas berganti dari 55 ke 65 atau sebaliknya. Tampilkan isi log dan 3 baris CSV.
4. Ukur proses hasil publish Release dengan `--simulate` selama 2 menit: rata-rata CPU dan Private Working Set. Laporkan terhadap anggaran; simulasi 30 kali lebih sering tick, jadi angkanya bukan nilai akhir.
5. `git diff --stat` terhadap commit sebelum T2 hanya memuat file di atas.

**Berhenti dan tanyakan** bila kontrak bertentangan dengan kode Core, atau bila perlu paket lain.

### T3 [AGENT] Named pipe

Isi perintah **sudah jadi dan teruji**: `PipeProtocol.Handle` dan `GuardReply` di Core. Jangan mengubahnya. Tugas ini hanya membuat jalurnya.

**File yang boleh dibuat:** `src/BatteryGuard.Core/PipeClient.cs`, `src/BatteryGuard.Service/PipeServer.cs`, `tests/BatteryGuard.Tests/PipeClientTests.cs`.
**File lama yang boleh diubah:** `src/BatteryGuard.Service/Program.cs` (mendaftarkan `PipeServer` dan argumen `--pipe`), `PROGRESS.md`. Tidak ada paket baru.

```csharp
// Core. Satu koneksi per permintaan.
public static class PipeClient
{
    public const string DefaultPipe = "BatteryGuard";
    // Service tidak ada, timeout, atau jawaban rusak -> null. Tidak pernah melempar exception karena jaringan pipe.
    public static Task<GuardReply?> SendAsync(string json, string pipe = DefaultPipe, int timeoutMs = 2000, CancellationToken ct = default);
}
// Service
public sealed class PipeServer(GuardEngine engine, string pipeName, FileLog log) : BackgroundService
```

- UTF-8 tanpa BOM, satu baris berakhiran `\n` ke tiap arah, lalu koneksi ditutup.
- Batas `PipeProtocol.MaxBytes` dihitung **saat membaca**, bukan sesudahnya. Lebih dari itu: jawab `{"ok":false,"error":"Request too long."}` lalu tutup.
- Klien yang diam lebih dari 5 detik diputus. Maksimal 4 koneksi bersamaan. Klien yang rusak atau putus tidak boleh menghentikan server.
- Dibuat dengan `NamedPipeServerStreamAcl.Create`. ACL: LocalSystem dan pengguna yang menjalankan proses = FullControl; Authenticated Users = `ReadWrite` saja (tanpa `CreateNewInstance`); SID Network = **Deny** FullControl. Instance pertama memakai `PipeOptions.FirstPipeInstance`; bila gagal karena nama sudah dipakai, catat di log dan coba lagi tiap 30 detik.
- Klien memakai `TokenImpersonationLevel.Identification`.
- Nama default `BatteryGuard`; dengan `--simulate` menjadi `BatteryGuard-sim`; `--pipe <nama>` menimpa keduanya.

| Permintaan | Efek |
|---|---|
| `{"cmd":"status"}` | tidak mengubah apa pun |
| `{"cmd":"set","stopAt":65,"resumeAt":55}` | ubah batas |
| `{"cmd":"heat","enabled":true,"pauseC":40,"resumeC":37}` | `pauseC` dan `resumeC` opsional |
| `{"cmd":"mode","mode":"protect"}` | `protect`, `fullOnce`, atau `off` |

Jawaban: `ok` = permintaan ditangani. Masalah SMC ada di `health` (`starting`, `ok`, `error`, `conflict`) dan `error`. `healthPercent` adalah kesehatan baterai.

**Lulus bila** (terhadap service `--simulate`)
1. Tes `PipeClient`: pipe tidak ada -> `null` dalam batas waktu; jawaban rusak -> `null`.
2. Uji langsung, tampilkan output: tiap perintah; JSON rusak; pesan 5.000 byte; klien yang tersambung lalu diam; 20 permintaan `status` paralel. Setelah semuanya, `status` tetap dijawab.
3. Tampilkan ACL pipe yang sebenarnya.
4. `dotnet build` tanpa warning, semua tes hijau.

### T4 [AGENT] CLI untuk manusia dan AI agent

**File yang boleh dibuat:** `src/BatteryGuard.Core/CliCommand.cs`, `src/BatteryGuard.Cli/BatteryGuard.Cli.csproj` (`net10.0`, `AssemblyName` = `batteryguard`), `src/BatteryGuard.Cli/Program.cs`, `tests/BatteryGuard.Tests/CliCommandTests.cs`. **Boleh diubah:** `BatteryGuard.slnx`, `PROGRESS.md`.

```csharp
// Core. Fungsi murni: argumen menjadi JSON permintaan, atau pesan salah.
public sealed record CliCommand(string? RequestJson, bool JsonOutput, string? Error, string? Pipe)
{
    public static CliCommand Parse(string[] args);
}
```

```
batteryguard status [--json]
batteryguard limit 55 65          start dan stop, urutannya sama dengan UI
batteryguard heat on|off
batteryguard full | on | off      on = protect
batteryguard help
Opsi untuk semua: --json, --pipe <nama>
```

- Nama perintah sama dengan kolom perintah di UI.
- Exit code: 0 sukses, 1 ditolak service, 2 argumen salah, 3 service tidak berjalan, 4 sukses tetapi `health` = `error` atau `conflict`.
- Output biasa maksimal 4 baris, bahasa Inggris, contoh: `Holding at 61% (limit 55-65%)` lalu `33.5°C, health 83%, 188 cycles`. Output `--json` = jawaban service apa adanya, satu baris. Galat ke stderr; dengan `--json` galat juga berbentuk `{"ok":false,"error":"..."}` di stdout.
- CLI tidak menyentuh SMC.

**Lulus bila:** `CliCommand` punya tes untuk tiap perintah dan minimal 6 masukan salah; exit code 0, 1, 2, 3 ditunjukkan langsung terhadap service `--simulate`; `status --json` lolos `ConvertFrom-Json`.

---

## 8. Fase 2: UI

Desain acuan: **gaya terminal transparan**, `docs/ui/terminal-1.png` dan `terminal-2.png`. Angka persis ada di `docs/ui/Terminal.dc.html`; file itu hanya acuan, **jangan** ditanam sebagai halaman web. Gambar gunung di belakang jendela bukan bagian aplikasi.

### Bahasa

Semua teks yang dilihat pengguna memakai **bahasa Inggris**: jendela, tray, CLI, pesan galat, log, dan skrip pemasangan. Desimal memakai titik (`33.5°C`). `PLAN.md` dan `PROGRESS.md` tetap bahasa Indonesia.

### Token desain

| Nama | Nilai | Dipakai untuk |
|---|---|---|
| Ground | `#0B0E12`, alpha 80% (`204`) | latar jendela |
| GroundSolid | `#12161B` | latar bila transparansi mati |
| Ink | `#EDEFF1` | teks utama |
| InkSoft | `#C3C9CF` | teks pendukung |
| Line | putih, alpha 14% | garis pemisah |
| Select | putih, alpha 10% | baris terpilih, kolom perintah |
| Charge | `#8FD6BD` | isi baterai, judul saat normal |
| Band | `#F3B75E` | rentang mulai-berhenti, fokus keyboard |
| Heat | `#FF9068` | dijeda karena panas |
| Idle | `#AEB6BD` | perlindungan mati atau galat |

Font JetBrains Mono Regular dan Bold (lisensi OFL, file dan lisensinya disertakan, dimuat dengan `PrivateFontCollection`), cadangan Consolas. Judul 24 px bold, sisanya 14 px, tinggi baris 22 px. Ukuran pada skala 100%; pakai `PerMonitorV2` dan kalikan dengan `DeviceDpi / 96`.

### Transparansi tanpa lag

1. Target utama Windows 10 22H2. Panggil `SetWindowCompositionAttribute` dengan `ACCENT_ENABLE_BLURBEHIND` (3). **Jangan** memakai `ACCENT_ENABLE_ACRYLICBLURBEHIND` (4): jendela tersendat saat digeser.
2. API ini tidak didokumentasikan Microsoft. Kurung di satu file `Backdrop.cs`; bila gagal, pakai GroundSolid tanpa pesan galat.
3. Pakai GroundSolid juga bila salah satu benar: `EnableTransparency` = 0 di `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize`, High Contrast aktif, laptop memakai baterai, atau sesi Remote Desktop.
4. Gambar seluruh isi jendela ke satu bitmap `Format32bppPArgb`, lalu tampilkan sekaligus. Teks digambar dengan GDI+ `DrawString` dan `AntiAliasGridFit`. `TextRenderer` (GDI) membuat huruf ikut tembus pandang.
5. Tidak ada animasi berulang. Gambar ulang hanya saat data, pilihan, atau ketikan berubah.
6. Menu tray memakai warna solid.

### T5 [AGENT] Tray dan jendela utama

Logikanya **sudah jadi dan teruji** di `src/BatteryGuard.Core/Ui`: `StatusText` (semua kalimat status), `UiCommand` (kolom perintah), `UiLogic` (batas dan 100 batang), `HistoryReader` (data grafik). Jangan mengubahnya dan jangan menulis ulang kalimatnya di tempat lain.

**File yang boleh dibuat** di `src/BatteryGuard.Tray/`: `BatteryGuard.Tray.csproj` (`net10.0-windows`, WinForms, `WinExe`, `AssemblyName` = `BatteryGuard`), `app.manifest`, `Program.cs`, `TrayIcon.cs`, `MainForm.cs`, `ScreenState.cs`, `Screen.cs`, `Theme.cs`, `Backdrop.cs`, `ScreenAccessibility.cs`. Font ada di `Fonts/`, dijadikan embedded resource; `OFL.txt` ikut disalin ke output.
**Boleh diubah:** `BatteryGuard.slnx`, `PROGRESS.md`. Tidak ada paket baru.

```csharp
// Semua yang perlu digambar. Tidak ada I/O di sini.
public sealed record ScreenState(GuardReply? Reply, bool OnAc, bool History, int HistoryHours, HistoryBar[] Bars,
    int Row, int Start, int Stop, string Input, int Caret, bool InputFocused, string Message, string? Hover, bool Solid);
public static class Screen
{
    public static readonly Size Size = new(640, 590);
    public static void Paint(Graphics g, ScreenState s, float scale);
    public static string? HitTest(Point logicalPoint, ScreenState s);   // id kontrol, atau null
}
```

**Tata letak, piksel pada skala 100%.** Kiri isi x = 24, lebar isi 592.

| Bagian | Posisi |
|---|---|
| Bilah atas | y 0-44, garis bawah di y 44. `batteryguard` bold di x 24. Tab `now` dan `history` mulai x 149, tinggi 44, padding kiri-kanan 12, latar tab aktif putih alpha 14%. `×` di kotak 44 x 44 paling kanan |
| Judul status | y 66-98, 24 px bold, warna menurut `Tone` |
| Keterangan | y 100, baris 22 px, maksimal 2 baris, InkSoft, dibungkus per kata |
| 100 batang baterai | y 158-218. Batang ke-i di x = 24 + i * 5.9, lebar 4.3. `Full` = warna Tone, `Band` = Band alpha 62%, `Empty` = putih alpha 16% |
| Garis rentang | y 222-226, dari batang `Start` sampai `Stop`, warna Band. Hanya bila `Guarded` |
| Label rentang | baseline y 238, warna Band. Start rata kanan 6 px di kiri garis, Stop rata kiri 6 px di kanan garis, dijaga tetap di dalam isi |
| Tiga baris pengaturan | mulai y 254, tinggi 44. Sorotan baris terpilih x 12-628, putih alpha 10%. Label x 24. `‹` di 480-524, nilai bold di tengah 524-584, `›` di 584-628 |
| Angka | y 396: `temp 33.5°C   health 83%   cycles 188`, nama InkSoft, nilai bold Ink, jarak 32 |
| Baris balasan | y 460, InkSoft |
| Kolom perintah | y 486-532, x 24-616, putih alpha 9%, sudut 4. `>` bold warna Tone di x 38, teks x 58. Kosong: `limit 55 65` InkSoft |
| Tombol bawah | garis di y 546, tinggi 44, x mulai 24, jarak 24. Tombol pintasan bold Ink, keterangannya InkSoft |

Label baris: `start charging at`, `stop charging at`, `pause when battery hits 40°C` (angka dari `HeatPauseC`; nilai `on` atau `off`). Tombol bawah: `F2 charge to 100% once` / `F2 cancel full charge`, `F3 turn protection off` / `F3 turn protection on`; bila service tidak terjangkau atau `Health` = error: hanya `F5 reconnect`.

**Perilaku**
- Tidak ada bingkai Windows; geser jendela lewat bilah atas. Sudut 8, garis tepi putih alpha 22%. Tidak bisa diubah ukurannya. Posisi terakhir diingat dan selalu berada di dalam layar.
- Panah atas/bawah memilih baris; kiri/kanan 1%, Shift + kiri/kanan 5%; tombol `‹` `›` bisa ditahan. Pakai `UiLogic.MoveStart/MoveStop`. Layar berubah langsung, `UiCommand.SetLimits` dikirim 400 ms setelah perubahan terakhir. Selama menunggu, jawaban status tidak boleh menimpa angka yang sedang diubah.
- Bila kolom perintah berisi teks, kiri/kanan menggerakkan kursor teks. Mengetik huruf langsung mengisi kolom. Enter menjalankan `UiCommand.Parse`. Maksimal 60 karakter; Ctrl+V didukung.
- Tab berpindah tab. F2, F3, F5 seperti di atas. Esc mengosongkan kolom perintah, atau menutup jendela bila sudah kosong.
- Jawaban `ok:false` ditampilkan di baris balasan. Baris itu dikosongkan pada tindakan berikutnya.
- Status diambil lewat `PipeClient` tiap 5 detik saat jendela terbuka, 30 detik saat tertutup, dan segera setelah perintah. `OnAc` dari `SystemInformation.PowerStatus`.
- Tray: ikon angka persen, latar warna Tone. Klik kiri membuka atau menutup jendela. Menu: `Open BatteryGuard`, `Charge to 100% once`, `Turn protection off` / `on`, `Close tray icon`. Lepaskan handle ikon lama dengan `DestroyIcon`. Pulihkan ikon saat Explorer dimulai ulang.
- Satu instance; instance kedua membuka jendela yang pertama.
- Menutup jendela melepaskan form dan bitmap-nya. Service tidak ikut berhenti.
- Argumen: `--pipe <nama>`, `--history <folder>` (default `%ProgramData%\BatteryGuard\history`), `--show` (langsung membuka jendela), `--render <folder>`. Argumen salah: keluar kode 2.
- `--render <folder>`: tanpa jendela dan tanpa service, simpan PNG dari `Screen.Paint` di atas GroundSolid: `holding`, `charging`, `heat`, `fullonce`, `off`, `battery`, `noservice`, `conflict`, `history` (data contoh), masing-masing pada skala 1 dan 2. Untuk `holding` buat juga versi Ground transparan di atas latar putih dan hitam.

**Lulus bila**
1. Build tanpa warning; semua tes lama hijau.
2. Hasil `--render` dibandingkan dengan `docs/ui/terminal-1.png` dan `terminal-2.png`: tidak ada teks terpotong, bertumpuk, atau keluar dari kotaknya.
3. Terhadap service `--simulate`: tiap tombol, pintasan, dan perintah dicoba; hasilnya cocok dengan `batteryguard status`.
4. UI tetap bisa digeser dan diklik saat service dihentikan, lalu pulih sendiri.
5. Buka-tutup jendela 50 kali: jumlah GDI object dan memori tidak terus naik.
6. Anggaran performa diukur dan dilaporkan.

### T6 [AGENT] Tab history

Pakai `HistoryReader.Read` di background, diperbarui tiap menit saat tab terbuka. Digambar oleh `Screen`, tanpa paket tambahan.

| Bagian | Posisi |
|---|---|
| Judul | y 66-98, Ink: `Battery, last 24 hours` atau `Battery, last 7 days` |
| `battery level` | y 116, InkSoft |
| Grafik isi | y 144-284. Batang ke-i di x = 68 + i * 7, lebar 5, warna Charge. Skala dari `SocRange`. Rentang Start-Stop diarsir Band alpha 26%, labelnya di x 24 |
| `battery temperature` | y 302, InkSoft |
| Grafik suhu | y 330-426, warna InkSoft, skala dari `TempRange`. Garis Heat 1.5 px di `HeatPauseC`, labelnya di x 24 |
| Sumbu waktu | y 434: `24 hours ago` atau `7 days ago` di kiri, `now` di kanan |

Batang tanpa data tidak digambar. Bila semuanya kosong: `No history yet. Charts appear after a few minutes.` Perintah `history` dan `history 7` memilih rentang.

**Lulus bila:** 7 hari data (sekitar 10.000 baris) tampil di bawah 1 detik tanpa membekukan UI; folder kosong dan baris rusak tidak membuat crash.

---

## 9. Fase 3: pemasangan dan uji akhir

### T7 [AGENT] Ikon, paket, dan pemasangan

`scripts/install.ps1`, `scripts/uninstall.ps1`, dan `assets/BatteryGuard.ico` **sudah jadi**. Jangan mengubahnya; bila ada yang salah, berhenti dan laporkan.

**Boleh diubah:** `*.csproj` Service, Cli, dan Tray; `MainForm.cs` hanya untuk ikon jendela; `.gitignore`; `PROGRESS.md`. **Boleh dibuat:** `scripts/build.ps1`.

- `ApplicationIcon` = `..\..\assets\BatteryGuard.ico` dan `Version` = `1.0.0` di ketiganya.
- `AssemblyName` CLI menjadi `batteryguard-cli`, karena `batteryguard.exe` dan `BatteryGuard.exe` bentrok di satu folder. Pengguna tetap mengetik `batteryguard` lewat `bin\batteryguard.cmd` yang dibuat installer.
- `build.ps1`: `dotnet test`, kosongkan `publish/app`, publish Service, Tray, Cli, dan Probe ke `publish/app` (`-c Release -r win-x64 --self-contained false`), salin `uninstall.ps1`. Berhenti bila satu langkah gagal.
- Installer menolak berjalan bila model, driver, tanda tangan driver, atau runtime tidak sesuai, dan baru menyatakan `DONE` setelah service terbukti mengendalikan baterai.

**Lulus bila:** pasang, lepas, dan pasang lagi berakhir `DONE`; ACL `%ProgramData%\BatteryGuard` hanya memberi hak tulis ke SYSTEM dan Administrators; tray berjalan tanpa hak admin; setelah restart service dan tray hidup sendiri dan `BCLM` benar; semua baris anggaran performa diukur pada versi terpasang.

### T8 [MANUSIA] Uji 7 hari

| # | Uji | Lulus bila |
|---|---|---|
| U1 | Pemakaian normal 3 hari dengan charger | Persen tetap di sekitar 55-65 |
| U2 | Restart 3 kali, sleep 5 kali | Status kembali benar dalam 1 menit |
| U3 | Hentikan service lewat Task Manager | Service hidup lagi; batas tidak hilang |
| U4 | Isi penuh sekali | Sampai 100%, lalu status menjadi Holding |
| U5 | Cabut charger, pakai sampai di bawah 55, colok lagi | Mengisi sampai 65 lalu berhenti |
| U6 | Turunkan batas panas ke 30°C sementara | Status HeatPause muncul; kembalikan ke 40 |
| U8 | Biarkan turun dari 77% sambil dicolok | Tertahan di 55-65%, tidak naik di atas 65 |
| U9 | Matikan semalaman dengan charger | Persen pagi tidak naik di atas batas |
| U7 | Cek riwayat CSV | Tidak ada tulis-ulang BCLM yang berulang cepat |

---

## 10. Risiko

| Risiko | Penanganan |
|---|---|
| `BCLM` tidak bisa ditulis dari Windows di model ini | Fase 0 menemukannya sebelum banyak biaya keluar |
| Driver diblokir pembaruan Windows | Status error yang jelas. Alternatif: modul PawnIO `AppleT2Smc` bila kelak mendukung `BCLM` |
| Salah menulis SMC | Hanya satu fungsi yang boleh menulis, satu kunci, rentang 50-100, selalu dibaca ulang |
| Aplikasi SMC lain berebut driver | Retry 2 detik, lalu status sibuk atau konflik |
| Baterai lama sudah menggembung atau rusak | Software tidak bisa memperbaiki. Hentikan pemakaian dan bawa ke servis |

---

## 11. Prompt untuk eksekutor

```
Baca PLAN.md dan PROGRESS.md sampai selesai. Patuhi bagian 4 tanpa pengecualian.
Kerjakan hanya tugas T0. Jalankan setiap perintah di "Lulus bila" dan
tunjukkan outputnya. Bila tugas ini bertanda [MANUSIA], berhenti dan
beri saya langkahnya. Jangan mulai tugas berikutnya.
```
Ganti `T0` untuk tiap sesi. Setelah T1, tempel output `smcprobe` dan hasil G1-G7 ke sesi T2.

---

## 12. Rujukan

- OpenBootCamp (MIT), akses driver dan `BCLM` di Windows: https://github.com/jorgechavezxyz/OpenBootCamp
- Catatan teknis SMC pada Mac T2: https://github.com/jorgechavezxyz/t2-mac-research
- Uji `BCLM` di MacBookPro16,1 (Linux): https://github.com/t2linux/linux-t2-patches/pull/69
- RPMac, akses SMC di MacBookPro16,1 dari Windows: https://github.com/golirt1/RPMAC
- Perilaku batas pengisian di MacBook Intel: https://apphousekitchen.com/aldentes-behavior-on-intel-macbooks/
- Masa dukungan .NET: https://dotnet.microsoft.com/platform/support/policy
