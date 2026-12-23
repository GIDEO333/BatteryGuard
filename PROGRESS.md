# Catatan kemajuan

Tambahkan entri baru di bawah. Jangan mengubah entri lama.

| Tugas | Tanggal | Model | Percobaan | Token | Hasil kriteria | Keputusan kecil / masalah |
|---|---|---|---|---|---|---|
| T0 [AGENT] Bangun smcprobe | 2026-12-23 | DeepSeek V4.1 Flash | 1 | ~15k | LULUS: `dotnet --list-sdks` menampilkan 10.0.405; `dotnet test` 20/20 lolos (Failed 0); `publish/probe/smcprobe.exe` ada | Folder ini belum punya `.git` sendiri (hanya berada di bawah repo induk C:\Users\USER), jadi dijalankan `git init` + commit awal `5e14705`. `smcprobe.exe` tidak dijalankan, driver tidak dipasang, kode inti dan tes tidak diubah. |
| T1A [MANUSIA, izin pemilik] Pasang driver SMC lalu baca data | 2026-12-23 | DeepSeek V4.1 Flash | 1 | ~25k | GAGAL di Langkah 2a (sebelum instalasi): `Checkpoint-Computer` gagal dengan pesan "the service cannot be started because it is disabled or does not have enabled devices associated with it." Exit 10. Installer tidak dijalankan, driver tidak dipasang, SMC tidak dibaca/ditulis; Langkah 3 dan 4 tidak dijalankan | SHA-256 installer cocok (`a87e90...8439c`). Empat perubahan skrip dari pemilik diterapkan; parser Windows PowerShell 5.1 melaporkan 0 error sintaks; dijalankan dengan Windows PowerShell 5.1 64-bit elevated. Berhenti sesuai instruksi, tanpa jalan pintas. |
