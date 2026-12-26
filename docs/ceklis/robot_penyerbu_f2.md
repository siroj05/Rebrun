# Ceklis robot_penyerbu_f2

Ditulis oleh `Tools/ceklis/ceklis.py`. Penjelasannya di [ceklis-aset.md](../ceklis-aset.md).

## A. Siapkan

- [x] **cadangan** Berkas lama yang akan ditimpa sudah dicadangkan, karena model, tekstur, potret, dan suara tidak ada di GitHub. → Logs/Ceklis/cadangan/robot_penyerbu_f2-6fd97a3 (2026-12-26)
- [x] **dasar** Data semua unit sebelum diubah sudah disimpan sebagai pembanding. → sudah ada
- [x] **cetakan** Aset cetakannya sudah dipilih, dan sifat yang beda darinya sudah ditulis: turret, laras yang mundur, jumlah senapan, roda, isi ulang. → Cetakan: skirmisher-railgun-f2 dan anti-swarm-228. Bedanya: dua lengan yang membidik sendiri-sendiri, tiga senjata, roket dari tabung tetap di punggung, dan dia maju sampai shotgun-nya sampai. (2026-12-26)

## B. Bekukan model

- [x] **segitiga** Jumlah segitiganya 600 sampai 17.000. → 11.116
- [x] **strip** Strip warna timnya terbaca dari kamera RTS. → 78 piksel (minimal 40)
- [x] **muat** Ukurannya muat lewat pintu atau poros lift pabriknya. → 4.61 x 4.96 m, bukaan pabrik_robot_f2 5.3 m x 5.15 m
- [x] **final** Render dan film demonya sudah dilihat semua, dan tidak ada yang mau diubah lagi. → uji_64.py lolos: 11.116 segitiga, 14 bagian kaku, tekstur 4096/2048/4096, muat di pintu Barracks, telapak diam 0 mm waktu menapak (2026-12-26)

## C. Pasang

- [x] **tekstur** Tekstur di Unity sama persis dengan kemasannya, tanpa kompresi, dan mipmap streaming menyala. → sama persis, 4096/2048
- [x] **kotak** Kotak tembaknya sebatas badan, tidak ikut ke ujung laras. → mins dan maxs ditulis
- [x] **rig** Bagian yang disebut rig dan skripnya memang ada di model, dan `recoil = false` ditulis kalau larasnya tidak mundur. → 4 bagian cocok
- [x] **klip** Klip jalannya cukup rapat, dan klip regu memuat pohon sendinya. → 144 sampel per langkah (minimal 120)
- [x] **terdaftar** Unitnya terdaftar di `Faction2Match.cs`. → lengkap
- [x] **nama** Nama unitnya paling panjang 16 huruf, dan nama bangunan muat di panel produksinya. → Heavy Robot (11 huruf)
- [x] **suara** Suara tembakan, mesin, dan hancurnya ada, dan setelan impornya benar. → 3 senjata, 29 klip
- [x] **potret** Potret kartunya dibuat dari tekstur yang terakhir. → robot-penyerbu-f2.png
- [x] **lambang** Lambangnya di lapangan (`docs/ui-lapangan.md`) digambar dari model yang terakhir. → Badges.png
- [x] **kredit** Baris di halaman Credits tidak patah, dan pembuat gambar acuannya tercantum. Layarnya sudah penuh sejak 2026-12-26: tombol Back tinggal 8 piksel dari tepi bawah. Unit berikutnya mengisi baris yang masih pendek, atau kartunya dibuat bisa digulir dulu. → baris terpanjang 497 dari 514 px

## D. Simulasi, tanpa Unity

- [x] **data** Dari seluruh daftar unit dan senjata, yang berubah cuma yang dimaksud. → 14 dari 225 entri berubah, semuanya disengaja (2026-12-26)
- [x] **keluar** Semua unit keluar dari pabriknya tanpa menyangkut. → 32 dari 32 unit keluar (2026-12-26)
- [x] **tembakan** Menembak ke segala arah dan jarak, sambil diam dan sambil jalan. → 13 dari 13 arah kena (2026-12-26)
- [x] **duel** Kekuatannya setara unit lama di harga yang sama, ±80 duel per lawan. → menang 65% rata-rata, unit lama 62% (2026-12-26)
- [x] **ai** Laga AI lawan AI jalan tanpa error, unitnya dibuat, dan pasukan AI tetap sebesar sebelumnya. → 3 dibuat 3 tim AI, pertama di detik 188, damage 954, gugur 1; besi pasukan 22050 (dulu 19970) (2026-12-26)

## E. Unity, sekali buka untuk semuanya

- [x] **tampil** Model, warna tim lawan, dan kartu unitnya benar. → Unity heavyf2 11:49: empat sisi, rts32/60, versi musuh berstrip merah, kartu Heavy Robot 1,700 HP Range 40 m, deskripsi pendek muat (2026-12-26)
- [x] **gerak** Gerakannya sama dengan demo Blender, dan kaki atau rodanya tidak selip. Kaki robot waktu membidik dicek di dalam laga (`WalkerAims`), bukan cuma di luar laga. → jalan beda <= 1,3 mm / 0,00 derajat dari demo, telapak selip 0,3 cm/s, bidik diam 6,0 mm / 1,20 derajat, laju 2,5 m/s (2026-12-26)
- [x] **tempur** Tembakan, kilat, benturan, dan suaranya keluar dari tempat yang benar. → MG 8x10, gentel 8x8, roket 4x6; kilat <= 10 cm dari moncong; 8 letusan untuk 8 tembakan, 24 luncuran untuk 24 roket; badan 1,06x terang waktu roket keluar (dulu 1,32x); perang menang 20,5 dtk, maju 17,2 dan 20,6 m (2026-12-26)
- [x] **mati** Waktu hancur efeknya benar, dan tidak ada model yang tertinggal. → meledak, pecahan jelaga, model tertinggal 0 (2026-12-26)
- [x] **gerbang** Unitnya keluar dari gerbang pabrik tanpa menembus dinding. → barracksf2: paling jauh 2,51 m dari tengah (kusen 2,65 m), puncak 5,00 m (kusen 5,15 m), pintu terbuka 2,11 dtk (2026-12-26)

## F. Tutup

- [x] **catatan** Kekurangannya ditulis di `docs/kekurangan-aset.md`. → docs/kekurangan-aset.md
- [x] **bersih** Tidak ada berkas sementara, data pribadi, atau akhir baris yang berubah. → 64 berkas berubah
- [x] **lapor** User sudah dapat laporan: hasil, usulan angka, kekurangan, dan pertanyaan commit. → laporan akhir 2026-12-26: hasil, usulan angka, kekurangan, pertanyaan commit (2026-12-26)

<!-- status {"_otomatis": {"bersih": [true, "64 berkas berubah"], "catatan": [true, "docs/kekurangan-aset.md"], "dasar": [true, "sudah ada"], "klip": [true, "144 sampel per langkah (minimal 120)"], "kotak": [true, "mins dan maxs ditulis"], "kredit": [true, "baris terpanjang 497 dari 514 px"], "lambang": [true, "Badges.png"], "muat": [true, "4.61 x 4.96 m, bukaan pabrik_robot_f2 5.3 m x 5.15 m"], "nama": [true, "Heavy Robot (11 huruf)"], "potret": [true, "robot-penyerbu-f2.png"], "rig": [true, "4 bagian cocok"], "segitiga": [true, "11.116"], "strip": [true, "78 piksel (minimal 40)"], "suara": [true, "3 senjata, 29 klip"], "tekstur": [true, "sama persis, 4096/2048"], "terdaftar": [true, "lengkap"]}, "ai": {"bukti": "3 dibuat 3 tim AI, pertama di detik 188, damage 954, gugur 1; besi pasukan 22050 (dulu 19970)", "jejak": {"data": "f5aaf78fd4", "skrip": "70bae4d297"}, "tanggal": "2026-12-26"}, "cadangan": {"bukti": "Logs/Ceklis/cadangan/robot_penyerbu_f2-6fd97a3", "jejak": {}, "tanggal": "2026-12-26"}, "cetakan": {"bukti": "Cetakan: skirmisher-railgun-f2 dan anti-swarm-228. Bedanya: dua lengan yang membidik sendiri-sendiri, tiga senjata, roket dari tabung tetap di punggung, dan dia maju sampai shotgun-nya sampai.", "jejak": {}, "tanggal": "2026-12-26"}, "data": {"bukti": "14 dari 225 entri berubah, semuanya disengaja", "jejak": {"data": "f5aaf78fd4"}, "tanggal": "2026-12-26"}, "duel": {"bukti": "menang 65% rata-rata, unit lama 62%", "jejak": {"data": "f5aaf78fd4", "skrip": "70bae4d297"}, "tanggal": "2026-12-26"}, "final": {"bukti": "uji_64.py lolos: 11.116 segitiga, 14 bagian kaku, tekstur 4096/2048/4096, muat di pintu Barracks, telapak diam 0 mm waktu menapak", "jejak": {"model": "8732220a6c", "tekstur": "6b2fadabae"}, "tanggal": "2026-12-26"}, "gerak": {"bukti": "jalan beda <= 1,3 mm / 0,00 derajat dari demo, telapak selip 0,3 cm/s, bidik diam 6,0 mm / 1,20 derajat, laju 2,5 m/s", "jejak": {"klip": "5cf2980450", "model": "8732220a6c", "rig": "ae21831cfa"}, "tanggal": "2026-12-26"}, "gerbang": {"bukti": "barracksf2: paling jauh 2,51 m dari tengah (kusen 2,65 m), puncak 5,00 m (kusen 5,15 m), pintu terbuka 2,11 dtk", "jejak": {"model": "8732220a6c"}, "tanggal": "2026-12-26"}, "keluar": {"bukti": "32 dari 32 unit keluar", "jejak": {"data": "f5aaf78fd4", "model": "8732220a6c", "skrip": "70bae4d297"}, "tanggal": "2026-12-26"}, "lapor": {"bukti": "laporan akhir 2026-12-26: hasil, usulan angka, kekurangan, pertanyaan commit", "jejak": {}, "tanggal": "2026-12-26"}, "mati": {"bukti": "meledak, pecahan jelaga, model tertinggal 0", "jejak": {"model": "8732220a6c"}, "tanggal": "2026-12-26"}, "tampil": {"bukti": "Unity heavyf2 11:49: empat sisi, rts32/60, versi musuh berstrip merah, kartu Heavy Robot 1,700 HP Range 40 m, deskripsi pendek muat", "jejak": {"model": "8732220a6c", "potret": "89cb8c093c", "tekstur": "6b2fadabae"}, "tanggal": "2026-12-26"}, "tembakan": {"bukti": "13 dari 13 arah kena", "jejak": {"data": "f5aaf78fd4", "rig": "ae21831cfa", "skrip": "70bae4d297"}, "tanggal": "2026-12-26"}, "tempur": {"bukti": "MG 8x10, gentel 8x8, roket 4x6; kilat <= 10 cm dari moncong; 8 letusan untuk 8 tembakan, 24 luncuran untuk 24 roket; badan 1,06x terang waktu roket keluar (dulu 1,32x); perang menang 20,5 dtk, maju 17,2 dan 20,6 m", "jejak": {"rig": "ae21831cfa", "skrip": "70bae4d297", "suara": "2e9e10b126"}, "tanggal": "2026-12-26"}} -->
