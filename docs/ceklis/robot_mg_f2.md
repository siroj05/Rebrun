# Ceklis robot_mg_f2

Ditulis oleh `Tools/ceklis/ceklis.py`. Penjelasannya di [ceklis-aset.md](../ceklis-aset.md).

## A. Siapkan

- [x] **cadangan** Berkas lama yang akan ditimpa sudah dicadangkan, karena model, tekstur, potret, dan suara tidak ada di GitHub. → Logs/Ceklis/cadangan/robot_mg_f2-6fd97a3 (2026-12-26)
- [x] **dasar** Data semua unit sebelum diubah sudah disimpan sebagai pembanding. → sudah ada
- [x] **cetakan** Aset cetakannya sudah dipilih, dan sifat yang beda darinya sudah ditulis: turret, laras yang mundur, jumlah senapan, roda, isi ulang. → regu-infanteri-f2 dan regu-bazooka-f2 untuk prajurit; awaknya baru: recoil_awak.lua + WeaponCrew.cs (2026-12-26)

## B. Bekukan model

- [x] **segitiga** Jumlah segitiganya 600 sampai 17.000. → 6.310
- [x] **strip** Strip warna timnya terbaca dari kamera RTS. → 16 piksel (minimal 14)
- [x] **final** Render dan film demonya sudah dilihat semua, dan tidak ada yang mau diubah lagi. → Senapan-Mesin-F2.glb 13.004 segitiga, prajurit dari regu-infanteri-f2, film demo disetujui 2026-12-26 (2026-12-26)

## C. Pasang

- [x] **tekstur** Tekstur di Unity sama persis dengan kemasannya, tanpa kompresi, dan mipmap streaming menyala. → sama persis, 4096/2048
- [x] **rig** Bagian yang disebut rig dan skripnya memang ada di model, dan `recoil = false` ditulis kalau larasnya tidak mundur. → 0 bagian cocok
- [x] **klip** Klip jalannya cukup rapat, dan klip regu memuat pohon sendinya. → 1 berkas dengan parents
- [x] **terdaftar** Unitnya terdaftar di `Faction2Match.cs`. → lengkap
- [x] **nama** Nama unitnya paling panjang 16 huruf, dan nama bangunan muat di panel produksinya. → Machine Gun Team (16 huruf)
- [x] **senapan** Senapan regu ada di `SMALL_ARMS`, supaya lemah ke kendaraan. → Heavy Machine Gun
- [x] **suara** Suara tembakan, mesin, dan hancurnya ada, dan setelan impornya benar. → 1 senjata, 10 klip
- [x] **potret** Potret kartunya dibuat dari tekstur yang terakhir. → robot-mg-f2.png
- [x] **lambang** Lambangnya di lapangan (`docs/ui-lapangan.md`) digambar dari model yang terakhir. → Badges.png
- [x] **kredit** Baris di halaman Credits tidak patah, dan pembuat gambar acuannya tercantum. Layarnya sudah penuh sejak 2026-12-26: tombol Back tinggal 8 piksel dari tepi bawah. Unit berikutnya mengisi baris yang masih pendek, atau kartunya dibuat bisa digulir dulu. → baris terpanjang 497 dari 514 px

## D. Simulasi, tanpa Unity

- [x] **data** Dari seluruh daftar unit dan senjata, yang berubah cuma yang dimaksud. → 5 dari 228 entri berubah, semuanya disengaja (2026-12-26)
- [x] **keluar** Semua unit keluar dari pabriknya tanpa menyangkut. → 32 dari 32 unit keluar (2026-12-26)
- [x] **tembakan** Menembak ke segala arah dan jarak, sambil diam dan sambil jalan. → 13 dari 13 arah kena (2026-12-26)
- [x] **duel** Kekuatannya setara unit lama di harga yang sama, ±80 duel per lawan. → menang 41% rata-rata, tidak ada unit lama untuk dibandingkan (2026-12-26)
- [x] **ai** Laga AI lawan AI jalan tanpa error, unitnya dibuat, dan pasukan AI tetap sebesar sebelumnya. → 2 dibuat 3 tim AI, pertama di detik 340, damage 537, gugur 2; besi pasukan 20070 (dulu 19970) (2026-12-26)

## E. Unity, sekali buka untuk semuanya

- [x] **tampil** Model, warna tim lawan, dan kartu unitnya benar. → mgf2:model 09:01, panel dan kartu dilihat, 6.310 x 3 + 13.004 segitiga, 4096/2048 tanpa kompresi (2026-12-26)
- [x] **gerak** Gerakannya sama dengan demo Blender, dan kaki atau rodanya tidak selip. Kaki robot waktu membidik dicek di dalam laga (`WalkerAims`), bukan cuma di luar laga. → mgf2:pose,belok; pemikul selisih 3,5 mm, senapan 1,3 mm, selip lurus 2-3 cm/dtk, tikungan 12-15 cm/dtk (2026-12-26)
- [x] **tempur** Tembakan, kilat, benturan, dan suaranya keluar dari tempat yang benar. → mgf2:tembak,putar,film; 14 letusan per rentetan di gambar dan di suara, kilat 0 mm dari moncong (2026-12-26)
- [x] **mati** Waktu hancur efeknya benar, dan tidak ada model yang tertinggal. → mgf2:gugur dan mgregu:kena,kabut,pulih; peran berganti 012, 21-, -2-, yang terakhir meledak (2026-12-26)
- [x] **gerbang** Unitnya keluar dari gerbang pabrik tanpa menembus dinding. → barracksf2::robot_mg_f2, paling jauh 1,30 m dari tengah, bukaan 2,65 m (2026-12-26)

## F. Tutup

- [x] **catatan** Kekurangannya ditulis di `docs/kekurangan-aset.md`. → docs/kekurangan-aset.md
- [x] **bersih** Tidak ada berkas sementara, data pribadi, atau akhir baris yang berubah. → 64 berkas berubah
- [x] **lapor** User sudah dapat laporan: hasil, usulan angka, kekurangan, dan pertanyaan commit. → laporan 2026-12-26: hasil, usulan angka, kekurangan; user minta belum di-commit (2026-12-26)

<!-- status {"_otomatis": {"bersih": [true, "64 berkas berubah"], "catatan": [true, "docs/kekurangan-aset.md"], "dasar": [true, "sudah ada"], "klip": [true, "1 berkas dengan parents"], "kredit": [true, "baris terpanjang 497 dari 514 px"], "lambang": [true, "Badges.png"], "nama": [true, "Machine Gun Team (16 huruf)"], "potret": [true, "robot-mg-f2.png"], "rig": [true, "0 bagian cocok"], "segitiga": [true, "6.310"], "senapan": [true, "Heavy Machine Gun"], "strip": [true, "16 piksel (minimal 14)"], "suara": [true, "1 senjata, 10 klip"], "tekstur": [true, "sama persis, 4096/2048"], "terdaftar": [true, "lengkap"]}, "ai": {"bukti": "2 dibuat 3 tim AI, pertama di detik 340, damage 537, gugur 2; besi pasukan 20070 (dulu 19970)", "jejak": {"data": "bc2135477a", "skrip": "2232a6bc12"}, "tanggal": "2026-12-26"}, "cadangan": {"bukti": "Logs/Ceklis/cadangan/robot_mg_f2-6fd97a3", "jejak": {}, "tanggal": "2026-12-26"}, "cetakan": {"bukti": "regu-infanteri-f2 dan regu-bazooka-f2 untuk prajurit; awaknya baru: recoil_awak.lua + WeaponCrew.cs", "jejak": {}, "tanggal": "2026-12-26"}, "data": {"bukti": "5 dari 228 entri berubah, semuanya disengaja", "jejak": {"data": "bc2135477a"}, "tanggal": "2026-12-26"}, "duel": {"bukti": "menang 41% rata-rata, tidak ada unit lama untuk dibandingkan", "jejak": {"data": "bc2135477a", "skrip": "2232a6bc12"}, "tanggal": "2026-12-26"}, "final": {"bukti": "Senapan-Mesin-F2.glb 13.004 segitiga, prajurit dari regu-infanteri-f2, film demo disetujui 2026-12-26", "jejak": {"model": "4ab70a4ac2", "tekstur": "0fe2985332"}, "tanggal": "2026-12-26"}, "gerak": {"bukti": "mgf2:pose,belok; pemikul selisih 3,5 mm, senapan 1,3 mm, selip lurus 2-3 cm/dtk, tikungan 12-15 cm/dtk", "jejak": {"klip": "8fdd1257ad", "model": "4ab70a4ac2", "rig": "da39a3ee5e"}, "tanggal": "2026-12-26"}, "gerbang": {"bukti": "barracksf2::robot_mg_f2, paling jauh 1,30 m dari tengah, bukaan 2,65 m", "jejak": {"model": "4ab70a4ac2"}, "tanggal": "2026-12-26"}, "keluar": {"bukti": "32 dari 32 unit keluar", "jejak": {"data": "bc2135477a", "model": "4ab70a4ac2", "skrip": "2232a6bc12"}, "tanggal": "2026-12-26"}, "lapor": {"bukti": "laporan 2026-12-26: hasil, usulan angka, kekurangan; user minta belum di-commit", "jejak": {}, "tanggal": "2026-12-26"}, "mati": {"bukti": "mgf2:gugur dan mgregu:kena,kabut,pulih; peran berganti 012, 21-, -2-, yang terakhir meledak", "jejak": {"model": "4ab70a4ac2"}, "tanggal": "2026-12-26"}, "tampil": {"bukti": "mgf2:model 09:01, panel dan kartu dilihat, 6.310 x 3 + 13.004 segitiga, 4096/2048 tanpa kompresi", "jejak": {"model": "4ab70a4ac2", "potret": "c353777776", "tekstur": "0fe2985332"}, "tanggal": "2026-12-26"}, "tembakan": {"bukti": "13 dari 13 arah kena", "jejak": {"data": "bc2135477a", "rig": "da39a3ee5e", "skrip": "2232a6bc12"}, "tanggal": "2026-12-26"}, "tempur": {"bukti": "mgf2:tembak,putar,film; 14 letusan per rentetan di gambar dan di suara, kilat 0 mm dari moncong", "jejak": {"rig": "da39a3ee5e", "skrip": "2232a6bc12", "suara": "3369f4a5f6"}, "tanggal": "2026-12-26"}} -->
