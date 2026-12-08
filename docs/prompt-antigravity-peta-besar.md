# Tugas: Peta skirmish baru yang lebih besar (bukit hijau, mineral acak, bangunan)

Proyek: `D:\code\GAME DEV\experimental` (Unity 6000.6.7f1, URP Forward+, **bukan repo git**). Recoil menjalankan simulasi (jalur, AI, tembakan). Unity menampilkan semuanya. Keduanya membaca tinggi tanah dari sumber yang sama.

## Tujuan

Buat peta skirmish 1v1 baru untuk Faction II. Peta ini harus **lebih besar** dari peta uji sekarang, yaitu Galangan Runtuh (384 × 320 m), dan berisi:

1. **Ukuran 1024 × 1024 m.** Ukuran harus kelipatan 64 m, syarat dari Recoil.
2. **Bukit strategis**, bukan perbukitan acak:
   - satu bukit atau dataran tinggi di tengah yang layak direbut, dengan 2–3 jalan naik yang jelas;
   - 1–2 punggung bukit samping yang membelah jalur, sehingga ada rute tengah, utara, dan selatan;
   - lereng yang bisa didaki kendaraan maksimal ±15°, dan tebing (>30°) hanya di tempat yang memang sengaja dijadikan penghalang;
   - elevasi total ±0–25 m.
3. **Rumput hijau tua** sebagai permukaan utama (nuansa siang yang bersih dan segar, cocok dengan pencahayaan `RtsGraphics.cs`). Tambahkan variasi tanah atau jalan tanah di jalur yang sering dilewati, dan batu di tebing. Warna harus tetap terbaca dari kamera RTS. Hindari hijau neon atau hijau terlalu gelap sampai unit tim biru/merah tenggelam.
4. **Sebaran mineral (deposit besi) acak berbasis seed:**
   - generator menerima `--seed`, dan seed yang sama selalu menghasilkan peta yang sama;
   - **adil untuk 1v1:** setiap deposit punya pasangan cermin rotasi 180° terhadap pusat peta;
   - 3 deposit aman dekat tiap markas, sisanya tersebar di tengah, di bukit, dan di dekat bangunan;
   - jarak minimum antar deposit ±24 m, tidak boleh di lereng >10°, di dalam bangunan, atau di jalur sempit;
   - total 16–24 deposit;
   - catat seed yang dipakai di laporan.
5. **Beberapa bangunan** sebagai penanda dan pelindung (gudang, pos, menara air, pagar beton, reruntuhan, atau sejenisnya, bebas tapi orisinal):
   - 6–10 bangunan, tersebar simetris rotasi 180°;
   - setiap bangunan juga menjadi **blocker** di Recoil, sama seperti `blockers` Galangan;
   - letakkan di posisi taktis: pelindung di kaki bukit, penanda persimpangan jalur;
   - bangunan duduk rata di tanah (pondasi boleh sedikit terkubur di lereng) dan tidak boleh menghalangi jalan naik ke bukit tengah.

## Pelajari dulu

- `Tools/make_pasir.py`: contoh generator peta lengkap tanpa Blender. Menulis `Map.json`, `Terrain.bytes`, `Ground.jpg`, `SurfaceMask.png`, shader, pratinjau menu, dan entri `Assets/Resources/RtsUi/Maps.json`.
- `Tools/make_desert.py` dan `Tools/build_pasir_blender.py`: contoh peta dengan permukaan scan dan Blender.
- `Tools/export_galangan.py` dan `Logs/Pathfinding/map-source.json`: format `iron`, `blockers`, `trees`, dan `starts` pada peta yang punya bangunan.
- `Tools/prepare_recoil_live.py` dan `Tools/test_recoil_paths.py` (`compile_map`, `package_map`, `raster_mask`): cara peta dikompilasi ke Recoil.
- `Assets/Scripts/GalanganPathTest.cs` (`HeightAt`, `ReadMeshes`, `AddIronDeposit`) dan `Assets/Scripts/Faction2Match.cs`: cara Unity memuat peta dan unit.
- Peta v3 `D:\code\GAME DEV\rts-pc-v3\game\RTSPC.sdd\gamedata\skenario\*.lua` (baca saja): format `awal` (posisi markas, insinyur, kamera).

## Faction II harus bisa dimainkan di peta ini

Sekarang Faction II terkunci di Galangan. Lepaskan kuncinya **tanpa merusak Galangan**:

- `Faction2Match.cs`: `World()` dan klik `BUILD` memakai angka tetap `192f` / `160f`. Ganti dengan setengah ukuran peta aktif.
- `GalanganPathTest.cs`: batas kamera `±188` / `±156` (ada di 4 tempat, termasuk zoom). Ganti dengan batas dari ukuran peta. Batas zoom out juga sebaiknya mengikuti ukuran peta.
- `LightTankMotionCapture.cs` juga memakai `192f` / `160f`.
- `prepare_recoil_live.py`:
  - `--faction2` sekarang ditolak untuk peta selain `galangan`;
  - posisi awal insinyur di `skenario.lua` (`{145,-85}`) masih khusus Galangan;
  - deposit diambil dari `config["iron"]`.
- `RtsInterface.cs`: tombol Faction II Skirmish dan Watch AI vs AI muncul hanya untuk `galangan`. Tambahkan untuk peta baru. Production Test dan Light Tank Fire Test boleh tetap khusus Galangan.

## Batasan

- **Jangan menimpa atau mengubah** isi peta yang sudah ada (`galangan`, `wadi`, `pasir`) maupun model, tekstur, dan gameplay unit.
- **Jangan menyentuh `D:\code\GAME DEV\rts-pc-v3`.** Membaca boleh.
- **Blender:** user sedang memakai Blender. Kalau butuh Blender, jalankan instance baru di background (`blender -b --python ...`). Jangan memakai MCP Blender dan jangan mengganggu jendela yang sedang terbuka.
- **Aset orisinal:**
  - bangunan dimodel sendiri;
  - tekstur rumput, tanah, dan batu harus prosedural atau CC0 (ambientCG / Poly Haven), dengan sumber dan lisensi dicatat di laporan;
  - jangan mengambil aset dari game lain (SupCom, BAR, Sanctuary, dan lain-lain).
- **Anggaran segitiga:**
  - setiap bangunan 600–17.000 segitiga;
  - mesh terrain Unity boleh dipecah menjadi beberapa potongan, masing-masing ≤17.000 segitiga;
  - grid tinggi untuk gameplay tetap 2 m, karena Recoil dan `HeightAt` membaca `heights` di `Map.json`.
- **Tinggi harus konsisten:** bangunan, deposit, dan unit harus menapak di permukaan yang sama di Recoil dan Unity. Unit Faction II sekarang diletakkan ulang ke tanah Unity (`Faction2Match.Seat`), jadi selisih tinggi akan langsung terlihat.
- C# harus ter-compile tanpa error. Regresi yang sudah ada harus tetap lulus: `Tools/test_faction2_rigs.py`, `Tools/test_faction2.py`, `Tools/test_light_tank_motion.py` (di Galangan).

## Bukti yang harus dilaporkan

1. **Uji jalur otomatis** di peta baru, mengikuti `test_recoil_paths.py` / `test_desert_live.py`:
   - kendaraan dari kedua markas bisa mencapai puncak bukit tengah, semua deposit, dan markas lawan lewat ketiga rute;
   - catat waktu tempuh;
   - laporkan juga jika ada unit yang tersangkut di bangunan atau tebing.
2. **Data peta:** ukuran, rentang tinggi, kemiringan maksimum di jalur, seed, jumlah deposit per sisi, daftar bangunan (nama, posisi, ukuran blocker, segitiga), dan jumlah segitiga terrain.
3. **Screenshot Play Mode 960×540** dari kamera RTS:
   - overview seluruh peta;
   - bukit tengah;
   - satu markas dengan deposit terdekat;
   - satu bangunan dari dekat;
   - pertempuran AI vs AI di lereng.
4. **Performa:** fps di Play Mode 1920×1080 saat overview dan saat pertempuran, dengan grafis tuned (tombol G).
5. **Dokumentasi:** bagian baru di `docs/uji.md` dengan format yang sama seperti bagian lain.
6. **`docs/serah-terima-peta-besar.md`** berisi:
   - daftar **semua file yang dibuat atau diubah**, satu baris per file;
   - cara membuat ulang peta dengan seed lain;
   - hal yang masih ragu.

   Claude akan mereview dari daftar itu.
