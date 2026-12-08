# Serah terima Puncak Hijau

Peta skirmish 1v1 untuk **Faction II** di Experimental. Pilih **Puncak Hijau** di menu, lalu **Faction II Skirmish** atau **Watch AI vs AI**. Pertandingan memakai mode Deathmatch. Unity memuat geometri dan permukaan, sementara salinan Recoil lokal memakai tinggi, tapak penghalang, titik awal, dan deposit dari data peta yang sama.

Sumber review ada di `../blender-assets/peta/puncak-hijau/puncak-hijau.blend`. Teksturnya sudah dipaketkan ke `.blend`. Kamera 01 menampilkan seluruh peta, kamera 02 bukit tengah, kamera 03 markas barat, dan kamera 04 gudang. Kotak biru dan merah menandai titik awal. Siku kuning menandai cadangan besi. Kamera Blender memakai pencahayaan review sendiri. [Jendela Blender](../Logs/RtsUiCheck/puncak-blender-window.png) · [Montase Unity Play Mode](../Logs/RtsUiCheck/puncak-playmode-contact-sheet.jpg)

## Desain ulang layout (2026-12-08, Claude)

User meminta peta "standar tinggi, resolusi tinggi, permukaan bervariasi: rumput, tanah, pasir, pepohonan". Layout lama (bukit-dataran dengan bibir, jalan cincin) diganti. **Bagian "Data peta" sampai "Keterbatasan" di bawah adalah riwayat layout lama.** Angka yang berlaku ada di bagian ini.

**Layout:** markas di teras rendah di belakang dua sungai kering berliku. Tiap sungai punya 3 ford (z = 262, −62, −338). Di tengah ada bukit dua puncak (±24 m) dengan celah yang dilewati jalan utama. Punggung bukit samping punya sadel. Jalan menyebar dari markas tanpa cincin luar: utama, selatan, utara (lewat celah punggung), ladang, dan jalur bukit. Hutan dibentuk dari kepadatan, bukan petak.

| Parameter | Hasil |
| --- | --- |
| Seed | `20261207` |
| Tinggi | 0,60–24,47 m, simetri rotasi 180° (selisih 0) |
| Lereng jalan / jalur bukit | maks 20,97° (batas unit v3 28°) |
| Tebing | maks 42,26° |
| Deposit | 28 (14 per sisi), jarak min 52,5 m, lereng lokal maks 7,94° |
| Mask Blender | 4096² (25 cm/px): `Bentang-4K.png` (pasir, kerikil, rumput kering, jalan) dan `Bentang2-4K.png` (batu, bekas roda, lantai hutan, rumput lembap) |
| Sebaran Blender | 4.324 pohon, 3.751 bongkah/kerikil, 47.697 rumpun rumput 3D |

**Revisi user 2026-12-08:** semua bangunan dihapus (`BUILDING_PAIRS = []`, `blockers` kosong). Deposit ditambah dari 20 jadi **28 (14 per sisi)**, termasuk 4 per sisi di pita tepi kiri/kanan peta: pojok utara, tepi utara, tepi tengah, dan pojok selatan. Di pita barat, deposit sekarang ada di z = +450, +322, +226, +48, −76, −126, −296, −450. Sisi timur mengikuti lewat rotasi 180°. Lereng lokal deposit maks 7,94°, jarak min 52,5 m.

**2v2 (2026-12-08):** peta sekarang punya 4 markas dalam urutan tim: 0 (−384, −96), 1 (+384, +96), 2 (−384, +248), 3 (+384, −248). Tim genap ada di teras barat (AllyTeam 0), tim ganjil di teras timur (AllyTeam 1). 1v1 memakai tim 0 dan 1 saja.
- Markas kedua tiap tim punya 3 deposit aman. Total deposit sekarang **30 (15 per sisi)**. Pojok utara/selatan, tepi tengah, dan pojok seberang tetap terisi.
- Jalan ladang dibelokkan ke markas kedua, ditambah jalan pendek dari markas kedua ke ford utara.
- `prepare_recoil_live.py --players 4` menambah TEAM2/TEAM3, AI kawan dan AI lawan kedua, serta `fraksi_2/3`. Daftar `awal` dipotong sesuai jumlah pemain.
- Bridge Lua menolak perintah serang ke unit kawan (`AreTeamsAllied`).
- Unity: menu Puncak punya tombol **Faction II 2 vs 2**, **Faction II 1 vs 1**, **Watch AI 2 vs 2**, dan **Watch AI 1 vs 1**. Warna tim: kamu biru, kawan toska, lawan merah dan jingga. Klik kanan hanya menargetkan tim lawan (ganjil). Seleksi dan perintah hanya untuk unit kamu sendiri.
- Uji: rute dan deposit 38/38 lulus. AI 1v1: ekstraktor 5/3, pabrik 3/1, 1.588 event tempur. **AI 2v2: keempat tim membangun ekstraktor (2/3/4/4) dan pabrik (2/2/4/4), 1.712 event tempur dalam 435 dtk simulasi.** Kendaraan ke deposit pojok barat laut (−446, 386) sempat diam 5,5 dtk.
- C# lulus compile manual dengan Roslyn memakai rsp Unity. Play Mode 2v2 belum dicoba user.

**Unity disamakan dengan Blender (2026-12-08):**
- **Tanah.** `PuncakTerrain.shader` adalah port material Blender `review_puncak_dataran.py`. Sumbernya foto CC0 yang sama (Poly Haven, 2048²) plus lumpur Wadi, mask 4K yang sama, dan urutan lapisan serta tint yang sama (dua skala anti-ulang, triplanar untuk batu). File disalin oleh `Tools/puncak_unity_detail.py` ke `Assets/Resources/PathTest/puncak/Detail/` (71,5 MB di disk). `GalanganPathTest.ScannedGroundMaterial` memakai shader ini kalau ada, dan kembali ke GreenTerrain kalau shader gagal compile.
- **Pohon dan batu.** `Tools/export_puncak_flora.py` (Blender `-b`) membaca `puncak-hijau-dataran.blend` dan menulis `Flora.bytes` plus tekstur di `Flora/`. Isinya 4.074 pohon (spruce 3.308, alder 766) dan 3.613 batu, atau 11.761 instance mesh (batang dan tajuk dihitung terpisah), dengan total 4,19 juta segitiga. Alder dikurangi untuk Unity: tajuk 1/3 daun dibesarkan 1,5×, batang ±1.800 segitiga (decimate tidak bisa lebih kecil karena cabangnya terpisah-pisah). Batu 80 segitiga.
- `Assets/Scripts/PuncakFlora.cs` menggambar instance dengan `Graphics.RenderMeshInstanced`, sel 128 m, dan frustum culling. Bayangan menyala. Batu tetap kosmetik. Pohon menghalangi di Recoil (lihat di bawah).
- **Kalibrasi warna Unity.** Tint Blender dibuat untuk AgX −0,4 EV. Di URP Neutral hasilnya zaitun dan cokelat, sehingga terbaca seperti cahaya sore. `PuncakTerrain.shader` sekarang memakai properti `_GrassTint`, `_LushTint`, `_DryTint`, `_RoadTint`, `_SandTint`, `_GravelTint`, `_RockTint` (linear, bisa diatur di Inspector) dengan nilai bawaan yang membuat rata-rata tiap lapisan sama dengan palet GreenTerrain lama. Contoh: rumput (0,099; 0,191; 0,045) dibanding lama (0,10; 0,193; 0,045). SSAO di tanah dimatikan lagi seperti shader lama.
- **Pohon menghalangi di Recoil (keputusan user 2026-12-08).** `export_puncak_flora.py` menulis 4.074 batang ke `Map.json` `trees` sebagai `[x, z, radius]`: 2,2 m untuk pohon besar (3.174), 1,6 m untuk anakan (900), simetris rotasi. `raster_mask` menjadikannya petak "Blocked" (13.298 petak 2 m, ±53 ribu m²). Galangan tetap memakai `[x, z]` dengan radius 3 m. Posisinya sama dengan pohon yang digambar Unity. `make_puncak.py` mengosongkan `trees`, jadi `export_puncak_flora.py` harus selalu dijalankan sesudahnya.
- Uji dengan pohon: 38/38 lulus. Rute samping jadi 146–153 dtk (sebelumnya 139–143), tengah tetap 97,5 dtk, deposit terjauh 121,5 dtk. AI 1v1: ekstraktor 8/5, 2.680 event tempur. AI 2v2: ekstraktor 3/3/4/4, pabrik 3/1/4/4, 1.815 event tempur.
- Rumpun rumput 3D (47 ribu) belum dibawa ke Unity.
- Kamera atas Blender sekarang utara di atas, sama seperti Unity. Sebelumnya render atas terputar 180°.
- Urutan: … → `review_puncak_dataran.py` → `export_puncak_flora.py` → `puncak_unity_detail.py`.
- Belum diverifikasi di Unity Play Mode: tampilan shader dan FPS dengan 4,2 juta segitiga pohon.

**Uji Recoil (`Tools/test_puncak.py`, setelah revisi):** 36/36 tujuan lulus. Markas ke puncak 55 dtk. Markas lawan lewat tengah 97,5 dtk, lewat utara/selatan 139,5–143 dtk. 28/28 deposit terjangkau dan bisa dibangun ekstraktor, paling jauh 127,5 dtk. Dua kendaraan yang menuju deposit puncak sempat diam 10,5 dtk di kaki tanjakan (±83, ±71) lalu tetap sampai. Expert vs Expert: 163 event tempur, ekstraktor 2/3, pabrik 2/1.

**Yang masih kurang:**
- Pohon hanya ada di Blender. Belum ada di Unity dan belum menjadi blocker Recoil.
- Unity masih memakai shader GreenTerrain dengan `SurfaceMask` baru. Material 4K Blender belum di-bake ke Unity.
- Play Mode di layout baru belum dicek.

**File yang diubah atau dibuat:**
- `Tools/puncak_layout.py` (baru: layout, tinggi, tutupan lahan, hutan; hanya numpy)
- `Tools/make_puncak.py`
- `Tools/puncak_surface_masks.py`
- `Tools/view_puncak_blender.py`
- `Tools/review_puncak_hutan.py`
- `Tools/review_puncak_dataran.py`
- `Tools/test_puncak.py`
- `Tools/prepare_recoil_live.py`, `Tools/recoil_unity_faction2.lua` (2v2)
- `Assets/Scripts/Faction2Match.cs`, `RecoilMoveSession.cs`, `RtsInterface.cs` (2v2)
- `Tools/PuncakTerrain.shader.txt`, `Tools/puncak_unity_detail.py`, `Tools/export_puncak_flora.py` (baru)
- `Assets/Scripts/PuncakFlora.cs` (baru), `Assets/Scripts/GalanganPathTest.cs` (shader detail + flora)
- Aset hasil generate di `Assets/Resources/PathTest/puncak/` dan `../blender-assets/peta/puncak-hijau/` (termasuk `dataran/`)

Urutan membuat ulang: `make_puncak.py` → `puncak_surface_masks.py` → Blender `-b` untuk `view_puncak_blender.py`, `review_puncak_hutan.py`, lalu `review_puncak_dataran.py` → `test_puncak.py`.

## Data peta (layout lama)

| Parameter | Hasil |
| --- | --- |
| Ukuran | 1.024 × 1.024 m |
| Seed | `20261207` |
| Tinggi | 1,04–23,37 m |
| Medan | Grid 2 m. 32 potongan × 16.384 segitiga, total 524.288 |
| Lereng di koridor jalan | Maksimum 10,89° pada bagian yang ditandai sebagai jalur utama |
| Ramp bukit tengah | Dua akses, maksimum 9,47° pada jalur ramp terukur |
| Tebing penghalang | Maksimum 62,10° |
| Titik awal (X, Z Unity) | Barat (−384, −96), timur (+384, +96) |
| Deposit | 10 per sisi, 20 total, termasuk 3 dekat setiap markas |
| Jarak minimum antardeposit | 56,46 m |
| Lereng maksimum di radius 8 m dari deposit | 1,27° |

Tinggi, bangunan, dan deposit simetris terhadap rotasi 180°. Seed `20261207` menghasilkan koordinat dan grid identik pada dua eksekusi. Seed `20261208` mengubah posisi deposit. Mesh Unity menyimpang maksimum 0,000052 m dari tinggi yang ditulis di JSON. Sampel Recoil di titik grid 2 m menyimpang maksimum 0,000245 m setelah koreksi datum 1 m. Di pusat titik awal, bangunan, dan deposit, selisih maksimum 0,000211 m. [Data generator](../Logs/Pathfinding/puncak-summary.json) · [Cek konsistensi](../Logs/Pathfinding/puncak-konsistensi.txt)

Tekstur rumput, tanah, dan batu dibuat prosedural oleh `make_puncak.py` beserta normal dan kekasarannya. Mask permukaan 2048² menempatkan jalan dan batu. Atlas 4096² dipakai kompilasi peta Recoil. Empat arketipe bangunan dimodelkan lewat Blender 5.2.3 dan masing-masing dipasang dua kali. Penanda bijih di Blender memakai aset besi lokal dari Experimental. Peta ini memakai tekstur internal dan prosedural.

| Bangunan | X, Z (m) | Tapak penghalang (m) | Segitiga |
| --- | --- | --- | ---: |
| Gudang Logistik Barat | −212, +82 | 28 × 16 | 1.560 |
| Gudang Logistik Timur | +212, −82 | 28 × 16 | 1.560 |
| Pos Beton Selatan | −148, −172 | 18 × 14 | 856 |
| Pos Beton Utara | +148, +172 | 18 × 14 | 856 |
| Menara Air Utara | −56, +378 | 14 × 14 | 3.048 |
| Menara Air Selatan | +56, −378 | 14 × 14 | 3.048 |
| Gardu Relai Barat | −292, +268 | 20 × 14 | 2.356 |
| Gardu Relai Timur | +292, −268 | 20 × 14 | 2.356 |

## Pengujian

| Perjalanan Recoil QTPFS | Barat ke timur | Timur ke barat |
| --- | ---: | ---: |
| Markas ke puncak | 51,5 dtk | 51,5 dtk |
| Markas lawan lewat tengah | 99,0 dtk | 99,0 dtk |
| Markas lawan lewat utara | 152,5 dtk | 158,5 dtk |
| Markas lawan lewat selatan | 157,0 dtk | 154,0 dtk |

Uji mencapai 28 dari 28 tujuan kendaraan, termasuk 20 perjalanan ke deposit dalam 8,5–166,0 detik. Pencarian jalur Recoil menemukan akses ke semua 20 deposit dari kedua markas dan `TestBuildOrder` menyatakan 20/20 dapat dipasangi ekstraktor. Tidak ada kendaraan terhenti selama 5 detik atau lebih. [Hasil QTPFS](../Logs/Pathfinding/puncak-path-audit.json)

Uji Expert vs Expert dipercepat hingga 12 menit 50 detik waktu simulasi. Kedua pihak membangun pabrik dan ekstraktor. Jumlah puncak ekstraktor 3 dan 7, dengan 2 dan 4 pabrik. Rekaman memuat kontak di bukit tengah dan 611 pesan efek atau tembakan selama pertandingan. [Laporan Expert vs Expert](../Logs/Pathfinding/puncak-ai-report.json)

Unity Play Mode memuat hasil permainan Recoil dan menghasilkan kelima sudut yang diminta pada 960×540. Pengukuran editor dengan kamera RT 1920×1080, grafis *tuned*, dan 60 sampel menghasilkan 174,6 FPS pada overview (5,73 ms/frame) dan 137,7 FPS pada cuplikan pertempuran (7,26 ms/frame). Regresi Galangan lulus untuk rig 12 unit, produksi 12 jenis unit, dan dua mode uji gerak Light Tank. [Log Play Mode](../Logs/RtsUiCheck/puncak-playmode-report.txt) · [Regresi rig](../Logs/Pathfinding/puncak-reg-rigs.txt) · [Regresi produksi](../Logs/Pathfinding/puncak-reg-produksi.txt) · [Regresi gerak](../Logs/Pathfinding/puncak-reg-gerak-switch.json)

- [Overview](../Logs/RtsUiCheck/puncak-overview.png)
- [Bukit tengah](../Logs/RtsUiCheck/puncak-bukit-tengah.png)
- [Markas dan deposit](../Logs/RtsUiCheck/puncak-markas-deposit.png)
- [Gudang dari dekat](../Logs/RtsUiCheck/puncak-bangunan-dekat.png)
- [Menara air dari dekat](../Logs/RtsUiCheck/puncak-menara-air.png)
- [Pertempuran AI di lereng](../Logs/RtsUiCheck/puncak-pertempuran-lereng.png)

## Membuat ulang dengan seed lain

Jalankan dari `experimental` dengan Python yang memiliki NumPy dan Pillow serta Blender 5.2 terpasang. Ganti `20261208` sesuai seed yang diinginkan. Generator memperbarui aset dan pratinjau Puncak Hijau. Recoil mengompilasi ulang peta ketika input berubah. Untuk hasil review terpisah, gunakan folder Blender baru.

```powershell
python Tools/make_puncak.py --seed 20261208
python Tools/test_puncak.py
& 'C:/Program Files/Blender Foundation/Blender 5.2/blender.exe' -b --python-exit-code 1 --python Tools/view_puncak_blender.py -- '../blender-assets/peta/puncak-hijau-seed-20261208'
```

## Keterbatasan yang terlihat

- Tebing di render dekat masih terlihat halus dan seragam. Jalur terlihat jelas dari sudut RTS.
- Di bagian tebing paling curam, sampel Recoil di tengah sel dapat berbeda hingga 0,47 m. Recoil mengisi titik antara secara bilinear, sementara mesh Unity membagi sel menjadi dua segitiga. Persentil 95 seluruh titik tengah 0,003 m.
- Angka FPS diambil dari pemutaran paket pertandingan di Play Mode. FPS pertandingan interaktif dengan proses Recoil berjalan bersamaan belum diukur.

## File sumber dan hasil

Daftar ini mencakup hasil awal Antigravity dan penyelesaian review. Direktori sesi sementara `recoil-live-*` serta cache compiler dapat dibuat kembali oleh skrip uji.

- `Assets/Scripts/Faction2Match.cs`
- `Assets/Scripts/GalanganPathTest.cs`
- `Assets/Scripts/LightTankMotionCapture.cs`
- `Assets/Scripts/RtsInterface.cs`
- `Assets/Scripts/PuncakMapCapture.cs`
- `Assets/Scripts/PuncakMapCapture.cs.meta`
- `Assets/Resources/PathTest/puncak.meta`
- `Assets/Resources/PathTest/puncak/Map.json`
- `Assets/Resources/PathTest/puncak/Map.json.meta`
- `Assets/Resources/PathTest/puncak/Terrain.bytes`
- `Assets/Resources/PathTest/puncak/Terrain.bytes.meta`
- `Assets/Resources/PathTest/puncak/Ground.jpg`
- `Assets/Resources/PathTest/puncak/Ground.jpg.meta`
- `Assets/Resources/PathTest/puncak/GreenTerrain.shader`
- `Assets/Resources/PathTest/puncak/GreenTerrain.shader.meta`
- `Assets/Resources/PathTest/puncak/SurfaceMask.png`
- `Assets/Resources/PathTest/puncak/SurfaceMask.png.meta`
- `Assets/Resources/PathTest/puncak/GrassSurface.png`
- `Assets/Resources/PathTest/puncak/GrassSurface.png.meta`
- `Assets/Resources/PathTest/puncak/GrassNormal.png`
- `Assets/Resources/PathTest/puncak/GrassNormal.png.meta`
- `Assets/Resources/PathTest/puncak/DirtSurface.png`
- `Assets/Resources/PathTest/puncak/DirtSurface.png.meta`
- `Assets/Resources/PathTest/puncak/DirtNormal.png`
- `Assets/Resources/PathTest/puncak/DirtNormal.png.meta`
- `Assets/Resources/PathTest/puncak/RockSurface.png`
- `Assets/Resources/PathTest/puncak/RockSurface.png.meta`
- `Assets/Resources/PathTest/puncak/RockNormal.png`
- `Assets/Resources/PathTest/puncak/RockNormal.png.meta`
- `Assets/Resources/RtsUi/Maps.json`
- `Assets/Resources/RtsUi/Maps/puncak.jpg`
- `Assets/Resources/RtsUi/Maps/puncak.jpg.meta`
- `Tools/prepare_recoil_live.py`
- `Tools/build_puncak_buildings.py`
- `Tools/make_puncak.py`
- `Tools/test_puncak.py`
- `Tools/view_puncak_blender.py`
- `docs/uji.md`
- `docs/serah-terima-peta-besar.md`
- `../blender-assets/peta/puncak-hijau/puncak-hijau.blend`
- `../blender-assets/peta/puncak-hijau/puncak-hijau-overview.png`
- `../blender-assets/peta/puncak-hijau/puncak-hijau-bukit.png`
- `../blender-assets/peta/puncak-hijau/puncak-hijau-gudang.png`
- `Logs/Pathfinding/puncak-summary.json`
- `Logs/Pathfinding/puncak-buildings-spec.json`
- `Logs/Pathfinding/puncak-buildings-report.json`
- `Logs/Pathfinding/puncak-buildings.bytes`
- `Logs/Pathfinding/puncak-blender.txt`
- `Logs/Pathfinding/puncak-konsistensi.txt`
- `Logs/Pathfinding/puncak-path-audit.json`
- `Logs/Pathfinding/puncak-path-audit.log`
- `Logs/Pathfinding/puncak-ai-report.json`
- `Logs/Pathfinding/puncak-ai-capture.txt`
- `Logs/Pathfinding/puncak-verifikasi.txt`
- `Logs/Pathfinding/puncak-reg-lt-unity.json`
- `Logs/Pathfinding/puncak-reg-lt-switch.json`
- `Logs/Pathfinding/puncak-reg-rigs.txt`
- `Logs/Pathfinding/puncak-reg-produksi.txt`
- `Logs/Pathfinding/puncak-reg-gerak-unity.json`
- `Logs/Pathfinding/puncak-reg-gerak-switch.json`
- `Logs/RtsUiCheck/puncak-overview.png`
- `Logs/RtsUiCheck/puncak-bukit-tengah.png`
- `Logs/RtsUiCheck/puncak-markas-deposit.png`
- `Logs/RtsUiCheck/puncak-bangunan-dekat.png`
- `Logs/RtsUiCheck/puncak-menara-air.png`
- `Logs/RtsUiCheck/puncak-pertempuran-lereng.png`
- `Logs/RtsUiCheck/puncak-playmode-report.txt`
- `Logs/RtsUiCheck/puncak-playmode-contact-sheet.jpg`
- `Logs/RtsUiCheck/puncak-blender-window.png`
- `Logs/RtsUiCheck/puncak-hijau-overview.jpg`
- `Logs/RtsUiCheck/puncak-hijau-bukit.jpg`
- `Logs/RtsUiCheck/puncak-hijau-gudang.jpg`

## Revisi permukaan dan hutan di Blender

File review `../blender-assets/peta/puncak-hijau/puncak-hijau-hutan.blend` memuat variasi rumput, jalur tanah padat bercampur pasir, batu triplanar di muka tebing, dan serasah di bawah pepohonan. Ada 576 pohon dalam pasangan cermin. Sebarannya menjaga area deposit, markas, bangunan, dan badan jalan tetap terbuka. Empat varian Spruce Norwegia lokal berjumlah 466 instance. Varian B dan C Black Alder berjumlah 110 instance. Batang dan posisi cabang mengikuti USD Fab. Tajuknya dibuat ulang dari titik penempatan ranting karena paket USD lokal tidak memuat tekstur daun dan geometri ranting asli terlalu padat untuk sebaran ini.

| Bahan | Pemakaian | Sumber dan lisensi |
| --- | --- | --- |
| Canyon Dry Mud, Quixel Megascans, Texture Set 2K | Albedo, normal, dan kekasaran di jalur tanah | [Fab](https://www.fab.com/listings/ca63dab0-c9b4-4154-a1f9-ebf872ea179d), [Fab Standard License](https://www.fab.com/eula) |
| Rippled Sand, Quixel Megascans, Texture Set 2K | Campuran tipis pasir di jalur | [Fab](https://www.fab.com/listings/a6bcc789-dd82-4b9a-861f-01bbe3f1a1fe), [Fab Standard License](https://www.fab.com/eula) |
| Black Alder, Quixel Megaplants, USD lokal B dan C | Batang, cabang, dan bentuk sebaran tajuk | [Fab](https://www.fab.com/listings/9257b627-e37a-4112-82c7-4a99c1a8aec6), [Fab Standard License](https://www.fab.com/eula) |
| Grass Ground dan Leafy Grass, 2K | Albedo, normal, dan kekasaran padang rumput | [Grass Ground](https://polyhaven.com/a/grass_ground) · [Leafy Grass](https://polyhaven.com/a/leafy_grass), [CC0](https://polyhaven.com/license) |
| Rock Face 03, 2K | Warna dan relief tebing | [Poly Haven](https://polyhaven.com/a/rock_face_03), [CC0](https://polyhaven.com/license) |
| Spruce Norwegia A, B, C, F | Mayoritas hutan | Model lokal di `../blender-assets/enviroment/spruce-norwegia/unity/` |

Fab meminta persetujuan EULA pada unduhan baru [Mossy Grass](https://www.fab.com/listings/5852414d-455f-4c73-ac58-5c571769fd12) dan [Forest Path](https://www.fab.com/listings/6614ed94-d322-48eb-aa7c-658c2d7db47e). Pratinjau memakai paket Fab yang sudah tersedia di workspace dan tekstur CC0. Revisi ini berada di Blender, sementara aset skirmish Unity masih memakai permukaan sebelumnya.

Untuk mengulang pratinjau, jalankan dari folder `experimental`.

```powershell
& 'C:/Program Files/Blender Foundation/Blender 5.2/blender.exe' -b -t 10 --python-exit-code 1 --python Tools/review_puncak_hutan.py
```

- `Tools/review_puncak_hutan.py`
- `../blender-assets/peta/puncak-hijau/puncak-hijau-hutan.blend`
- `../blender-assets/peta/puncak-hijau/puncak-hijau-hutan-data.json`
- `../blender-assets/peta/puncak-hijau/puncak-hijau-hutan-overview.png`
- `../blender-assets/peta/puncak-hijau/puncak-hijau-hutan-bukit.png`
- `../blender-assets/peta/puncak-hijau/puncak-hijau-hutan-gudang.png`
- `../blender-assets/peta/puncak-hijau/puncak-hijau-hutan-pepohonan.png`
- `../blender-assets/peta/puncak-hijau/sumber-medan/LantaiHutan.png`
- `../blender-assets/peta/puncak-hijau/sumber-medan/grass_ground_diff_2k.jpg`
- `../blender-assets/peta/puncak-hijau/sumber-medan/grass_ground_nor_gl_2k.jpg`
- `../blender-assets/peta/puncak-hijau/sumber-medan/grass_ground_rough_2k.jpg`
- `../blender-assets/peta/puncak-hijau/sumber-medan/leafy_grass_diff_2k.jpg`
- `../blender-assets/peta/puncak-hijau/sumber-medan/leafy_grass_nor_gl_2k.jpg`
- `../blender-assets/peta/puncak-hijau/sumber-medan/leafy_grass_rough_2k.jpg`
