# Serah terima pilot animasi Light Tank Fraksi 2

**7 Desember 2026**

Pilot aktif secara default untuk **Light Tank** di Galangan Runtuh. Gunakan tombol **Light Tank: Unity** di HUD untuk berpindah ke **Light Tank: Recoil** dan klik lagi untuk kembali. Tombol menampilkan mode setelah menerima konfirmasi dari Recoil.

## File proyek

| File | Perubahan |
| --- | --- |
| [Assets/Scripts/TrackedVehicleMotion.cs](../Assets/Scripts/TrackedVehicleMotion.cs) | Komponen visual dengan konfigurasi roda, fase track, bagian badan, dan hentakan laras. |
| [Assets/Scripts/TrackedVehicleMotion.cs.meta](../Assets/Scripts/TrackedVehicleMotion.cs.meta) | Metadata impor komponen Unity. |
| [Assets/Scripts/Faction2Match.cs](../Assets/Scripts/Faction2Match.cs) | Konfigurasi rig Light Tank, peralihan mode, sambungan event tembak, dan pembaruan animasi dari transform yang sudah diinterpolasi. Menyediakan pemutaran paket untuk verifikasi Editor. |
| [Assets/Scripts/LightTankMotionCapture.cs](../Assets/Scripts/LightTankMotionCapture.cs) | Alat khusus Unity Editor untuk memutar ulang paket A/B, memeriksa kesetaraan pose, dan mengambil delapan screenshot. |
| [Assets/Scripts/LightTankMotionCapture.cs.meta](../Assets/Scripts/LightTankMotionCapture.cs.meta) | Metadata impor alat pengambilan screenshot Unity. |
| [Assets/Scripts/RtsInterface.cs](../Assets/Scripts/RtsInterface.cs) | Tombol A/B di HUD skirmish dan production test. |
| [Tools/recoil_unity_faction2.lua](../Tools/recoil_unity_faction2.lua) | Mengalihkan pengiriman roda dan track Light Tank sesuai mode, meneruskan event tembak, dan mengirim ulang pose native ketika masuk mode Recoil. |
| [Tools/recoil_unity_faction2_fx.lua](../Tools/recoil_unity_faction2_fx.lua) | Membaca ID penembak Light Tank, tick, dan posisi moncong ketika proyektil dibuat dalam simulasi. |
| [Tools/test_faction2_rigs.py](../Tools/test_faction2_rigs.py) | Regresi rig memeriksa bahwa roda dan track Light Tank ditangani Unity dan pose bidik tetap dikirim. |
| [Tools/test_light_tank_motion.py](../Tools/test_light_tank_motion.py) | Skenario 20 Light Tank, pengukur payload, dan verifikasi saklar saat sesi berjalan. |
| [docs/uji.md](uji.md) | Hasil pengukuran, parameter visual, bukti Play Mode, dan regresi. |
| [docs/serah-terima-gerak-unity.md](serah-terima-gerak-unity.md) | Petunjuk review, daftar berkas, dan batas pengujian. |

Model, tekstur, dan pengaturan gameplay untuk perbandingan A/B berasal dari sumber yang sama. Salinan sementara Recoil, paket mentah, dan log engine berada di `Logs/Pathfinding/recoil-live-*`. Play Mode menghasilkan bukti di `Logs/RtsUiCheck/`.

## Bukti utama

| File | Isi |
| --- | --- |
| [light-motion-before.json](../Logs/Pathfinding/light-motion-before.json) | Pengukuran versi awal Recoil. |
| [light-motion-after.json](../Logs/Pathfinding/light-motion-after.json) | Pengukuran animasi Unity pada skenario yang sama. |
| [light-motion-switch.json](../Logs/Pathfinding/light-motion-switch.json) | Jumlah paket roda dan track saat A/B berpindah. |
| [light-motion-rig-regression.txt](../Logs/Pathfinding/light-motion-rig-regression.txt) | Hasil regresi rig 12 jenis unit. |
| [light-motion-production.txt](../Logs/Pathfinding/light-motion-production.txt) | Hasil regresi produksi dua pabrik dan 12 unit. |
| [light-motion-render-test.txt](../Logs/RtsUiCheck/light-motion-render-test.txt) | Verifikasi pose, markah frame, arah roda, dan status Play Mode. |
| [light-motion-recoil-jalan.png](../Logs/RtsUiCheck/light-motion-recoil-jalan.png) | Mode Recoil saat berjalan. |
| [light-motion-unity-jalan.png](../Logs/RtsUiCheck/light-motion-unity-jalan.png) | Mode Unity saat berjalan. |
| [light-motion-recoil-belok.png](../Logs/RtsUiCheck/light-motion-recoil-belok.png) | Mode Recoil saat berbelok. |
| [light-motion-unity-belok.png](../Logs/RtsUiCheck/light-motion-unity-belok.png) | Mode Unity saat berbelok. |
| [light-motion-recoil-rem.png](../Logs/RtsUiCheck/light-motion-recoil-rem.png) | Mode Recoil saat mengerem. |
| [light-motion-unity-rem.png](../Logs/RtsUiCheck/light-motion-unity-rem.png) | Mode Unity saat mengerem. |
| [light-motion-recoil-tembak.png](../Logs/RtsUiCheck/light-motion-recoil-tembak.png) | Mode Recoil saat menembak. |
| [light-motion-unity-tembak.png](../Logs/RtsUiCheck/light-motion-unity-tembak.png) | Mode Unity saat menembak. |
| [light-motion-perbandingan.png](../Logs/RtsUiCheck/light-motion-perbandingan.png) | Delapan screenshot dalam satu lembar perbandingan. |
| [light-motion-live-unity.png](../Logs/RtsUiCheck/light-motion-live-unity.png) | HUD skirmish dengan mode awal Unity. |
| [light-motion-live-recoil.png](../Logs/RtsUiCheck/light-motion-live-recoil.png) | HUD sesudah tombol beralih ke Recoil. |
| [light-motion-live-restored.png](../Logs/RtsUiCheck/light-motion-live-restored.png) | HUD sesudah tombol beralih kembali ke Unity. |

Untuk mengambil ulang gambar, buat `Logs/RtsUiCheck/light-motion-request.json` dengan `before` dan `after` dari field `capture` pada kedua laporan JSON. Isi `move: 60`, `turn: 140`, `brake: 241`, dan `fire: 310`, lalu masuk Play Mode. Alat membaca dan menghapus file permintaan. Angka baseline memakai salinan bridge awal yang tersimpan bersama salah satu log. Mode `recoil` pada skrip pengukuran bisa dipakai ulang untuk mengukur fallback pada bridge sekarang.

## Masih perlu diperiksa

- Perpindahan dari pose Recoil ke Unity di tengah gerak dapat melompat satu kali ke fase dasar.
- Komponen menerima konfigurasi rig untuk kendaraan berantai lain. Kendaraan berkemudi dan robot berkaki masih membutuhkan pengendali kemudi dan langkah tersendiri.
- Uji ini memakai 20 Light Tank dan satu peta. Performa pertempuran besar dan perilaku visual di lereng ekstrem belum diukur.

## Uji ulang tembakan samping

| File proyek | Perubahan pada uji ulang |
| --- | --- |
| [Assets/Scripts/Faction2Match.cs](../Assets/Scripts/Faction2Match.cs) | Menyamakan refleksi X mesh, pivot, normal, winding, dan pose Light Tank, termasuk mesh bangkai. |
| [Assets/Scripts/TrackedVehicleMotion.cs](../Assets/Scripts/TrackedVehicleMotion.cs) | Menghitung putaran track luar dan dalam dari sisi fisik tank. |
| [Assets/Scripts/LightTankMotionCapture.cs](../Assets/Scripts/LightTankMotionCapture.cs) | Menambah verifikasi posisi moncong di Unity dan tangkapan tembakan samping. |
| [Tools/test_light_tank_motion.py](../Tools/test_light_tank_motion.py) | Menambah opsi `--side-fire` untuk mencocokkan pose moncong dan event tembak pada tick yang sama. |
| [docs/uji.md](uji.md) | Hasil uji ulang A/B, regresi, dan perbandingan posisi moncong. |
| [docs/serah-terima-gerak-unity.md](serah-terima-gerak-unity.md) | Daftar file dan bukti untuk review perubahan lanjutan. |

| Bukti | Isi |
| --- | --- |
| [light-motion-side-fire.json](../Logs/Pathfinding/light-motion-side-fire.json) | Jarak moncong untuk 76 tembakan samping. |
| [light-motion-recoil-retest.json](../Logs/Pathfinding/light-motion-recoil-retest.json) | Pengukuran trafik pada mode Recoil. |
| [light-motion-after-retest.json](../Logs/Pathfinding/light-motion-after-retest.json) | Pengukuran trafik pada mode Unity. |
| [light-motion-switch-retest.json](../Logs/Pathfinding/light-motion-switch-retest.json) | Pengukuran trafik roda dan track saat perpindahan mode. |
| [light-motion-rig-retest.txt](../Logs/Pathfinding/light-motion-rig-retest.txt) | Ulang regresi rig seluruh unit. |
| [light-motion-production-retest.txt](../Logs/Pathfinding/light-motion-production-retest.txt) | Ulang regresi produksi dua pabrik. |
| [light-motion-unity-tembak-samping.png](../Logs/RtsUiCheck/light-motion-unity-tembak-samping.png) | Render Play Mode 960×540 saat Light Tank menembak ke samping. |

Untuk mereproduksi render samping, isi `lateral` pada permintaan Play Mode dengan field `capture` dari laporan uji samping, `lateralFrame` dengan 239, dan `lateralUnit` dengan 14327. Refleksi berlaku pada model Light Tank yang dimuat di Unity. Pemeriksaan tembakan samping unit lain di luar pilot ini.

## Perluasan ke semua unit bergerak Fraksi 2

| File | Perubahan |
| --- | --- |
| [Faction2Match.cs](../Assets/Scripts/Faction2Match.cs) | Membaca rig per unit, memasang pengendali kendaraan atau robot, menerapkan refleksi pose dan mesh, dan mengalihkan mode untuk semua unit. |
| [TrackedVehicleMotion.cs](../Assets/Scripts/TrackedVehicleMotion.cs) | Memakai konfigurasi sabuk dan ban, membaca sisi fisik dari mesh track, serta menghitung recoil laras terhadap pivot induknya. |
| [WalkerMotion.cs](../Assets/Scripts/WalkerMotion.cs) | Memutar siklus langkah dari rig v3 dan menyusun pose kaki sesuai hierarki model. |
| [WalkerMotion.cs.meta](../Assets/Scripts/WalkerMotion.cs.meta) | Metadata impor komponen baru. |
| [RtsInterface.cs](../Assets/Scripts/RtsInterface.cs) | Tombol HUD **Unit motion** berlaku untuk semua unit Fraksi 2. |
| [LightTankMotionCapture.cs](../Assets/Scripts/LightTankMotionCapture.cs) | Menambah playback dan verifikasi Play Mode 12 unit, belok di tempat, serta hentakan kendaraan. |
| [recoil_unity_faction2.lua](../Tools/recoil_unity_faction2.lua) | Meneruskan konfigurasi rig dan mengganti pengiriman pose gerak sesuai mode. |
| [recoil_unity_faction2_fx.lua](../Tools/recoil_unity_faction2_fx.lua) | Meneruskan event tembak untuk delapan kendaraan dan memilih moncong yang paling dekat dengan proyektil saat kendaraan memakai beberapa laras. |
| [test_faction2_rigs.py](../Tools/test_faction2_rigs.py) | Memeriksa kedua mode untuk 12 unit serta mengecek bagian yang dipakai Unity dan bagian yang dikirim Recoil. |
| [uji.md](uji.md) | Merangkum bukti perpanjangan integrasi dan hal yang belum diperiksa. |
| [serah-terima-gerak-unity.md](serah-terima-gerak-unity.md) | Menambah peta file untuk seluruh roster. |

Mode Unity menangani animasi gerak setiap unit dan recoil visual kendaraan. Evaluasi lintasan dan semua keadaan tempur masih memakai simulasi Recoil. Detail visual kiri dan kanan tercermin bersama pose. Sinkronisasi moncong di seluruh sudut dan perpindahan fase A/B saat berjalan masih perlu diperiksa.
