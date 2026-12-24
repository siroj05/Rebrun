# Editor peta (alat dev)

Editor peta di Unity untuk bikin peta skirmish sendiri. Bahannya (lapisan permukaan, pohon, batu) disiapkan di Blender sebagai **kit**, lalu dipakai bersama oleh editor dan game.

## Alur singkat

1. **Kit di Blender** (sekali, atau setiap kali bahan diubah):
   - `python Tools/kit_peta.py build` membuat `blender-assets/peta/kit/kit-peta.blend` dan render pratinjau `kit-peta-preview.png`.
   - Ubah bahan di Blender, lalu simpan.
   - `python Tools/kit_peta.py export` menulis `Assets/Resources/MapKit/`: `Layers.json`, tekstur lapisan, `FloraKit.bytes`, tekstur flora, dan `MapTerrain.shader`.
2. **Editor di Unity:** tekan Play, lalu di menu klik **Map Editor**.
3. **Main:** klik **Simpan & main di peta ini**. Menu terbuka dengan peta itu terpilih. Pilih Faction II 1v1/2v2 atau Watch AI.

## Isi kit (`kit-peta.blend`)

### Koleksi "Kit Lapisan"

Ada 8 material `L0`–`L7`. Masing-masing punya node gambar **Warna** (foto) dan **Normal** (normal map OpenGL), plus properti custom:

| Properti | Arti |
|---|---|
| `kit_target` | Warna rata-rata yang diinginkan di game (RGB linear). Tint = target / rata-rata foto, dihitung saat export. |
| `kit_size`, `kit_angle` | Ukuran ubin (m) dan putaran ubin (°). |
| `kit_rough`, `kit_normal` | Kekasaran dan kekuatan normal. |
| `kit_triplanar` | 1 = proyeksi kotak, untuk tebing. |
| `kit_contrast` | Kontras foto di sekitar `kit_target`. 1 = foto apa adanya; rumput 1,5–1,6 supaya rumpunnya terbaca dari jauh. |

| # | Lapisan | Catatan |
|---|---|---|
| 0 | Rumput hijau 1 | Dasar peta baru. Hijau pekat (2026-12-09, menggantikan Rumput hijau 0). |
| 1 | Rumput lembap | |
| 2 | Rumput kering | |
| 3 | Tanah jalan | Flora otomatis menjauh dari lapisan ini. |
| 4 | Pasir 1 | Krem pucat (2026-12-09, menggantikan Pasir 0). |
| 5 | Kerikil | |
| 6 | Batu tebing | Muncul sendiri di lereng lebih dari ±21°. |
| 7 | Lantai hutan | |

Versi lama lapisan disimpan di `kit-peta.blend`, koleksi `Kit Lapisan | arsip` (material `Arsip L<i> <nama> 0`, tanpa `kit_index` sehingga tidak ikut export). Untuk kembali ke versi lama, salin target-nya ke material `L<i>` lalu jalankan export. Studi warna: `blender-assets/peta/kit/studi-warna-bar.blend`.

Target warna sudah dikalibrasi ke cahaya default game, yaitu `Daylight.Sanctuary` di `RtsGraphics.cs` (2026-12-08), bukan ke AgX Blender. Karena itu pratinjau Blender tidak akan sama persis dengan game. Rumput (lapisan 0–2) diberi belang terang/gelap selebar beberapa sampai puluhan meter langsung di shader.

### Koleksi "Kit Flora"

Satu koleksi anak per jenis (`Flora | Spruce A`, dst.). Objeknya diletakkan di origin, pivot di pangkal. Properti custom:

| Properti | Arti |
|---|---|
| `kit_kind` | `tree` atau `rock`. |
| `kit_block` | Radius penghalang Recoil (m). 0 = bisa dilewati. |
| `kit_scale_min/max` | Rentang skala acak. |
| `kit_sink` | Seberapa dalam benda dibenamkan ke tanah (m). |
| `kit_spacing` | Jarak minimal antar-tetangga. |

Isi saat ini (sama dengan Puncak Hijau):

| Jenis | Segitiga per jenis |
|---|---|
| Spruce A/B/C/F | 268–328 |
| Alder B/C | 3,6k–3,9k |
| Batu 0–4 | 80 |

## Format peta (`Assets/Resources/PathTest/<kunci>/`)

| File | Isi |
|---|---|
| `Map.json` | Tinggi (grid 2 m), `starts` (urut tim: genap = barat/aliansi 0), `awal`, `iron`, `trees` (penghalang Recoil, dihitung dari flora + `kit_block`), `editor: true`, `splatPerMeter`. |
| `Splat1.png` / `Splat2.png` | Bobot lapisan 0–3 / 4–7 (RGBA, linear). Baris atas gambar = tepi utara. |
| `Instances.bytes` | Flora: jenis, x, z, lift, rotasi, skala xyz. |
| `Ground.jpg` | Komposit warna untuk kompiler peta Recoil. |

Editor juga menulis gambar menu `RtsUi/Maps/<kunci>.jpg` dan entri di `RtsUi/Maps.json`.

## Kontrol editor

### Kamera
- WASD: geser.
- Klik kanan + seret: geser.
- Klik tengah + seret: putar.
- Scroll: zoom.
- Q/E: putar.
- T: tampak atas.
- F: lihat seluruh peta.

### Kuas
- Ukuran: Ctrl/Alt + scroll atau `[` `]`.
- Alat: 1 Tinggi, 2 Cat, 3 Flora, 4 Start, 5 Deposit.
- Shift + klik: hapus flora/deposit.
- Ctrl+Z: undo (40 langkah).
- Ctrl+S: simpan.

### Simetri
Pilih Putar 180° (bawaan), Cermin X, atau Cermin Z. Goresan, flora, start (1↔2, 3↔4), dan deposit langsung dicerminkan.

## Cek dan tes

- **Cek peta** memeriksa:
  - start: wajib ada, berpasangan, tidak dekat tepi, tidak curam, tidak ada pohon dalam 36 m, minimal 3 deposit dalam 160 m;
  - deposit: lereng maksimal 8°, jarak antar-deposit minimal 24 m, tidak tertutup pohon, punya pasangan simetris.

  Klik baris masalah untuk melompat ke lokasinya.
- **Overlay lereng:** merah di atas 28° (batas `maxslope` kendaraan Recoil), kuning di dekat batas itu.
- **Tes jalur Recoil** menjalankan `python Tools/test_map.py <kunci>`:
  - TestBuildOrder ekstraktor di tiap deposit;
  - path dari tiap start ke tiap deposit;
  - tank dari tiap start ke start musuh;
  - insinyur ke tiap deposit.

  Hasilnya ada di `Logs/Pathfinding/map-test-<kunci>.json`.

## Puncak Hijau versi editor

`python Tools/convert_puncak_editor.py` menyalin Puncak Hijau ke peta **`puncakedit`** ("Green Peak"). Sejak 2026-12-08 ini satu-satunya peta di menu game; peta lain (Galangan, Wadi, Pasir, Puncak asli, dll.) dikeluarkan dari `Maps.json`, tapi foldernya masih ada di `PathTest/`. Peta `puncak` asli dan shader `PuncakTerrain` tidak disentuh.

- Mask 25 cm diubah jadi splat dengan urutan lapisan yang sama. Jejak roda tidak dibawa.
- 7.687 flora dibawa, 4.074 di antaranya pohon penghalang.
- Hasil tes (2026-12-08): 38/38 perjalanan sampai, 30/30 deposit bisa dibangun dan terjangkau dari keempat start, base ke base 100–124 s.

## Tanah di bawah bangunan

Sejak 2026-12-24 tanah di game mengikuti bangunan. Recoil membolehkan bangunan berdiri di tanah yang tingginya beda sampai 0,70 m dari rata-rata tepi tapaknya, dan tanahnya tidak diubah. Dulu Unity menaruh bangunan di titik terendah tapaknya, jadi sisi yang lebih tinggi menimbun bangunan (terukur sampai 1,2 m).

- Yang berubah hanya tanah yang digambar Unity (`Assets/Scripts/BuildingGround.cs`). Tanah Recoil tetap, jadi jalur, pandangan, dan kena-tidaknya tembakan sama seperti sebelumnya.
- Tapak bangunan jadi rata setinggi rata-rata tepinya. Itu juga tinggi bangunan di Recoil. Perubahannya habis di tanggul selebar 6 m di sekelilingnya, atau sampai 16 m kalau bedanya besar.
- Kalau bangunannya dibangun di depan kamera, tanahnya bergeser halus selama sekitar 0,7 detik. Selain itu langsung berubah.
- Pohon dan batu di tapaknya hilang. Yang berdiri di tanggul ikut naik-turun, begitu juga deposit besi dan jejak roda.
- Tanahnya tetap rata setelah bangunannya hancur.
- Peta lama yang bukan dari editor (`galangan`, `puncak`, `wadi`, `pasir`) tidak ikut, karena mesh tanahnya sudah jadi.

Untuk kode yang menaruh sesuatu di tanah:

| Fungsi | Isi |
|---|---|
| `SurfaceHeight` | Tanah yang digambar. Dipakai untuk menaruh model dan efek. |
| `NaturalHeight` | Tanah Recoil. Dipakai untuk membandingkan dengan tinggi yang dikirim Recoil. |
| `Struck` | Titik kena dari Recoil, digeser ke tanah yang digambar. |
| `OnDrawn` | Titik di unit (mis. ujung laras) dari Recoil, dipindah ke unit yang digambar. |

Tes di Unity:

- `tanah`: bangunan di lahan paling miring yang masih boleh dibangun. `map` memilih bagiannya (`lereng, rapat, besi, bangun, tembak`), `unit` memilih peta lain.
- `tanahlaga`: laga AI 4v4, semua bangunan diperiksa tiap 30 detik.

Hasil 2026-12-24: di kedua peta tidak ada lagi bangunan yang tenggelam. Di laga AI, 218 bangunan rata semua (0 yang meleset lebih dari 5 cm) dengan beban rata-rata di bawah 0,1 ms per frame; frame terberat 4 ms, waktu bangunan baru muncul. Bangunan yang tapaknya saling menempel di lereng masih bisa beda sampai 0,16 m di tepi bersamanya, karena grid tanahnya 2 m.

## Batasan

- Hanya untuk Unity Editor. Simpan memakai `AssetDatabase.Refresh`, dan file ditulis langsung ke `Assets/`.
- Splat di editor tidak punya mipmap, jadi bisa sedikit berkilau saat zoom jauh. Di game teksturnya di-import dengan mipmap.
- Ukuran peta baru: 512, 768, atau 1024 m persegi. Kelipatan 64 m adalah syarat Recoil.
- Tinggi dibatasi 0,5–200 m. Di bawah 0 dianggap air oleh Recoil.
- Rumput 3D dari Blender tidak ikut. Rumput hanya berupa lapisan tekstur.

## Cek otomatis di Unity (untuk Claude/GPT)

Unity harus tertutup dulu karena project terkunci saat editor terbuka.

1. Tulis `Logs/RtsUiCheck/editor-check-request.json`, misalnya `{"stage":"all","quit":true}`. Pilihan stage:
   - `look`: bandingkan preset cahaya;
   - `diag`: Puncak asli vs `puncakedit`, dengan bayangan nyala/mati;
   - `game`, `editor`, atau `all`.
2. Jalankan `Unity.exe -projectPath "D:/code/GAME DEV/experimental" -logFile ...` tanpa `-batchmode`, supaya Game view dan IMGUI ikut dirender.

`MapEditorCheck` masuk Play Mode sendiri, mengambil screenshot ke `Logs/RtsUiCheck/`, menulis `editor-check-report.txt`, lalu menutup Unity.

Tahap editor menyimpan peta uji `ujieditor`. Hapus peta itu sesudahnya: folder `PathTest/ujieditor`, gambar `RtsUi/Maps/ujieditor.jpg`, dan entrinya di `Maps.json`.
