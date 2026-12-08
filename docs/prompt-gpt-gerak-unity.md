# Tugas: Pilot animasi gerak di Unity untuk Light Tank (tank_ringan_f2)

Proyek: `D:\code\GAME DEV\experimental` (Unity 6000.6.7f1, URP, bukan repo git). Mode yang dipakai: **Galangan Runtuh → Faction II Skirmish** dan **Faction II Production Test**.

## Tujuan

Recoil tetap menjadi otak: posisi, arah hadap, pathfinding, tabrakan, AI Expert, bidikan, dan tembakan. Unity mengambil alih semua yang **terasa dan terlihat** untuk Light Tank:

1. Putaran roda dan fase track diturunkan dari jarak tempuh nyata tiap sisi (bukan dari pose Recoil). Saat belok di tempat, sisi kiri dan kanan berputar berlawanan.
2. Badan miring karena percepatan: mendongak saat menyentak maju, menunduk saat mengerem, miring ke luar saat belok. Kecil saja, beberapa derajat, kembali halus.
3. Laras mundur dan kembali (recoil) saat event tembak, ditambah sedikit hentakan badan.
4. Interpolasi posisi dan arah tetap halus. Pakai yang sudah ada kalau sudah cukup.

Efek dan suara belum masuk tugas ini. **Tanpa suspensi per roda**: kamera game ini tidak banyak zoom in, jadi detail sekecil itu tidak terlihat. Roda tetap di posisi model, cukup berputar.

## Yang tetap dari Recoil (jangan dikarang Unity)

- Posisi dan arah hadap unit.
- Yaw turret dan pitch laras. Bagian `turret` dan `laras` tetap memakai pose dari Recoil, supaya laras selalu menunjuk ke arah peluru.
- Event tembak dan posisi `moncong`.

## Kondisi kode sekarang (sudah dicek)

- `Tools/recoil_unity_faction2.lua`, fungsi `pieces()` (sekitar baris 147–166), mengirim `PIECE|unit|nama|pose` untuk setiap bagian yang berubah, sampai 30 Hz.
- `Assets/Scripts/Faction2Match.cs`:
  - Menerima `PIECE` (sekitar baris 316–325).
  - Menginterpolasi badan dan bagian (sekitar baris 239–247).
- Bagian Light Tank (dari `Logs/Pathfinding/recoil-live-54238/rig-audit.json`):
  - Roda: `roda_0_kanan` … `roda_7_kanan`, `roda_0_kiri` … `roda_7_kiri`.
  - Fase track: `track_kanan`, `track_kanan_1` … `track_kanan_7`, dan versi `kiri`. Tepat satu fase aktif per sisi.
  - Bagian tempur: `turret`, `laras`, `moncong`.

## Langkah

1. **Ukur dulu.** Hitung byte per detik dari jembatan Recoil → Unity untuk 20 Light Tank yang bergerak dan bertempur. Catat angka sebelum perubahan.
2. **Di Lua:** berhenti mengirim `PIECE` untuk roda dan track **Light Tank saja**. Tambahkan pesan event tembak berisi ID unit kalau belum ada. Unit lain tidak berubah.
3. **Di Unity:** buat satu komponen terpisah (misalnya `TrackedVehicleMotion.cs`) yang:
   - Menerima daftar nama roda dan track per sisi, nama laras, dan jarak mundur laras.
   - Menghitung animasi dari posisi dan arah unit hasil interpolasi.

   Komponen ini harus bisa dipakai ulang untuk 11 unit lain nanti, cukup dengan konfigurasi.
4. **Saklar A/B:** sediakan cara mudah (toggle di inspector atau tombol debug) untuk kembali ke pose Recoil lama, supaya bisa dibandingkan langsung di Play Mode.
5. **Ukur ulang** byte per detik setelah perubahan.

## Batasan

- Jangan mengubah gameplay Recoil: kecepatan, jalur, tabrakan, senjata, AI, slot formasi, retry, dan pengatur jarak antar-tank.
- Jangan menyentuh unit selain Light Tank, dan jangan menyentuh `D:\code\GAME DEV\rts-pc-v3`.
- Jangan menimpa model atau tekstur di `Assets/Resources/Faction2/Models/`.
- Regresi wajib tetap lulus:
  - `Tools/test_faction2_rigs.py`. Untuk Light Tank, sesuaikan cek roda dan track karena tidak dikirim lagi, tapi `turret`, `laras`, dan `moncong` tetap dicek.
  - Uji produksi di `Tools/test_faction2.py`.
- Pastikan C# ter-compile tanpa error.

## Bukti yang harus dilaporkan

Tulis bagian baru di `docs/uji.md` dengan format yang sama seperti bagian lain (Cerita, Masalah, Solusi, Masalah yang belum terselesaikan). Isinya:

- Byte per detik jembatan sebelum dan sesudah, dengan skenario yang sama.
- Hasil regresi rig dan produksi, dengan tautan log.
- Screenshot Play Mode dalam ukuran 960×540: Light Tank berjalan, belok, mengerem, dan menembak, untuk mode lama dan mode baru dari kamera yang sama.
- Nilai parameter yang dipakai: sudut miring maksimum, kecepatan kembali ke posisi datar, serta jarak dan durasi mundur laras.

Terakhir, buat `docs/serah-terima-gerak-unity.md` berisi:

- Daftar **semua file yang diubah atau dibuat**, dengan ringkasan satu baris per file.
- Hal yang belum selesai atau masih ragu.

Claude akan mereview pekerjaan ini dari daftar itu.
