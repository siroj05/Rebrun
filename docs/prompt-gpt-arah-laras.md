# Tugas: Perbaiki arah laras yang terbalik dari arah tembakan (Faction II)

Proyek: `D:\code\GAME DEV\experimental` (Unity 6000.6.7f1, URP, bukan repo git).

## Gejala

Buka scene `Assets/Scenes/LightTankFire.unity` lalu tekan Play. Mode **Light Tank Fire Test** berjalan otomatis: 10 Light Tank Team 1 bergerak bolak-balik ke utara dan selatan, dan target ada di sisi timur. Di Play Mode, laras menunjuk ke satu sisi sementara tembakan keluar ke sisi lain. Saat target berada tepat di depan, gejala ini tidak terlihat. Karena itu uji rig sebelumnya lolos.

## Diagnosis Claude (sudah diukur, mohon dicek ulang)

Data diambil dari log `Logs/Pathfinding/recoil-live-53078/firetest.pkl`, berisi pickle list `(frame, baris_pesan)` dari skenario fire test. Untuk setiap `FIRE`, Claude mengambil `SHOT` terdekat pada frame yang sama. Arah kecepatan peluru dibandingkan dengan arah dunia laras sesuai perhitungan Unity, yaitu `Quaternion.Euler(0, heading * 360/65536, 0)` × `LookRotation(forward, up)` dari pesan `PIECE|...|laras|...`. Hasilnya untuk 191 tembakan:

| Konversi rotasi bagian | Selisih median | Persentil 90 |
|---|---:|---:|
| Sekarang (sumbu X model dinegasikan) | 122° | 169° |
| Tanpa negasi X pada rotasi | 9° | 46° |

Sumber dugaan ada di `Tools/recoil_unity_faction2.lua`, fungsi `pieces()`. Di sana posisi dikirim sebagai `-x/8` dan sumbu rotasi sebagai `-g, h, i` / `-d, e, f`, dengan komentar "Native S3O matrices use the opposite model-space X basis".

Masalahnya, `Faction2Match.World()` memetakan koordinat dunia Recoil langsung (x→x, z→z), dan heading langsung menjadi Euler Y. Recoil memakai sistem tangan kanan, sedangkan Unity tangan kiri. Akibatnya, dunia Unity sudah merupakan cermin dari dunia Recoil. Model yang tidak ikut dicermin akan membalik semua hal lateral relatif terhadap badan unit: bidikan kiri/kanan, orbit laras di sekitar turret, dan kemungkinan juga sisi `kanan`/`kiri`. Negasi X pada bagian model membuat posisi pivot cocok dengan mesh, tetapi yaw turret jadi terbalik.

Catatan: hentakan laras di `TrackedVehicleMotion.cs` sekarang dihitung dari pose laras Recoil pada frame yang sama. Bagian itu hanya mengubah posisi sepanjang sumbu laras, jadi bukan penyebab bug ini. Pastikan bug tetap terlihat dengan tombol HUD **Light Tank: Recoil** untuk memisahkan kedua hal ini.

## Yang diminta

1. **Konfirmasi diagnosis.** Ukur di kedua mode (Unity dan Recoil) dan untuk semua unit bersenjata. Unit dengan banyak laras atau senjata samping kemungkinan juga kena, misalnya Heavy Tank dan Tank Destroyer.
2. **Pilih perbaikan yang konsisten untuk seluruh rantai**, lalu jelaskan alasannya di laporan. Dua arah yang terlihat:
   - **(a)** Cerminkan pemetaan dunia sekali di satu tempat. Contohnya membalik satu sumbu dunia dan tanda heading. Model tetap tidak dicermin. Pengaruhnya ke medan, klik, minimap, deposit, `SHOT`/`HIT`/`FIRE`, dan kamera harus ikut dibereskan.
   - **(b)** Pertahankan pemetaan dunia dan cerminkan model secara utuh (mesh dan pose bagian bersama-sama), sehingga kanan/kiri tetap benar terhadap arah tembakan.

   Jangan menambal hanya laras atau turret. Posisi orbit laras, rotasi bagian, dan mesh harus berada dalam satu konvensi yang sama.
3. **Pertahankan yang sudah benar:** roda dan track Light Tank versi Unity (arah putar dan belok di tempat), animasi Recoil untuk unit lain, penempatan bangunan dan deposit, serta klik tujuan.

## Batasan

- Jangan mengubah gameplay Recoil: kecepatan, jalur, senjata, AI, slot formasi, dan pengatur jarak antar-tank.
- Jangan menyentuh `D:\code\GAME DEV\rts-pc-v3`.
- Jangan menimpa model atau tekstur di `Assets/Resources/Faction2/Models/` tanpa alasan yang ditulis di laporan. Kalau importer harus diubah, ubah `Tools/import_faction2.py` dan jalankan ulang.
- Regresi wajib lulus: `Tools/test_faction2_rigs.py`, uji produksi `Tools/test_faction2.py`, dan `Tools/test_light_tank_motion.py`.
- C# harus ter-compile tanpa error.

## Bukti yang harus dilaporkan

- Uji otomatis baru yang membandingkan arah laras dunia di Unity dengan arah kecepatan `SHOT` untuk target di depan, kiri, kanan, dan belakang. Target lulus: median ≤ 5° dan persentil 90 ≤ 15°, untuk setiap unit bersenjata. Masukkan uji ini ke regresi.
- Screenshot Play Mode 960×540 dari scene `LightTankFire`, saat turret menghadap ke samping dan tracer tembakan terlihat keluar dari moncong. Sertakan juga satu screenshot unit lain yang bersenjata samping.
- Bagian baru di `docs/uji.md` dengan format yang sama seperti bagian lain.
- `docs/serah-terima-arah-laras.md` berisi daftar **semua file yang diubah atau dibuat** (satu baris per file), konvensi sumbu yang dipilih, dan hal yang masih ragu. Claude akan mereview dari daftar itu.
