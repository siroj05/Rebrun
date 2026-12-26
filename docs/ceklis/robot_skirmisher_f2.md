# Ceklis robot_skirmisher_f2

Ditulis oleh `Tools/ceklis/ceklis.py`. Penjelasannya di [ceklis-aset.md](../ceklis-aset.md).

## A. Siapkan

- [x] **cadangan** Berkas lama yang akan ditimpa sudah dicadangkan, karena model, tekstur, potret, dan suara tidak ada di GitHub. → Logs/Ceklis/cadangan/robot_skirmisher_f2-6fd97a3 (2026-12-25)
- [x] **dasar** Data semua unit sebelum diubah sudah disimpan sebagai pembanding. → sudah ada
- [x] **cetakan** Aset cetakannya sudah dipilih, dan sifat yang beda darinya sudah ditulis: turret, laras yang mundur, jumlah senapan, roda, isi ulang. → robot 228 dan 370; bedanya satu railgun di bahu tanpa laras mundur, dan garis tembak langsung kena (2026-12-25)

## B. Bekukan model

- [x] **segitiga** Jumlah segitiganya 600 sampai 17.000. → 14.097
- [x] **strip** Strip warna timnya terbaca dari kamera RTS. → 54 piksel (minimal 40)
- [x] **muat** Ukurannya muat lewat pintu pabriknya. → 3.04 x 4.27 m, bukaan pabrik_robot_f2 5.3 m x 5.15 m
- [x] **final** Render dan film demonya sudah dilihat semua, dan tidak ada yang mau diubah lagi. → render 13 sudut dan film demo sudah dilihat dan dilaporkan ke user (2026-12-25)

## C. Pasang

- [x] **tekstur** Tekstur di Unity sama persis dengan kemasannya, tanpa kompresi, dan mipmap streaming menyala. → sama persis, 4096/2048
- [x] **kotak** Kotak tembaknya sebatas badan, tidak ikut ke ujung laras. → mins dan maxs ditulis
- [x] **rig** Bagian yang disebut rig dan skripnya memang ada di model, dan `recoil = false` ditulis kalau larasnya tidak mundur. → 9 bagian cocok
- [x] **klip** Klip jalannya cukup rapat, dan klip regu memuat pohon sendinya. → 144 sampel per langkah (minimal 120)
- [x] **terdaftar** Unitnya terdaftar di `Faction2Match.cs`. → lengkap
- [x] **nama** Nama unitnya paling panjang 16 huruf. → Rail Skirmisher (15 huruf)
- [x] **suara** Suara tembakan, mesin, dan hancurnya ada, dan setelan impornya benar. → 1 senjata, 17 klip
- [x] **potret** Potret kartunya dibuat dari tekstur yang terakhir. → robot-skirmisher-f2.png
- [x] **kredit** Baris di halaman Credits tidak patah, dan pembuat gambar acuannya tercantum. → baris terpanjang 497 dari 514 px

## D. Simulasi, tanpa Unity

- [x] **data** Dari seluruh daftar unit dan senjata, yang berubah cuma yang dimaksud. → 0 dari 224 entri berubah, semuanya disengaja (2026-12-25)
- [x] **keluar** Semua unit keluar dari pabriknya tanpa menyangkut. → 32 dari 32 unit keluar (2026-12-25)
- [x] **tembakan** Menembak ke segala arah dan jarak, sambil diam dan sambil jalan. → 13 dari 13 arah kena (2026-12-25)
- [x] **duel** Kekuatannya setara unit lama di harga yang sama, ±80 duel per lawan. → menang 70% rata-rata, unit lama 70% (2026-12-25)
- [x] **ai** Laga AI lawan AI jalan tanpa error, unitnya dibuat, dan pasukan AI tetap sebesar sebelumnya. → 9 dibuat 3 tim AI, pertama di detik 473, damage 3612, gugur 1; besi pasukan 19970 (dulu 19970) (2026-12-25)

## E. Unity, sekali buka untuk semuanya

- [x] **tampil** Model, warna tim lawan, dan kartu unitnya benar. → model, strip tim, dan kartunya dilihat di tahap railf2 (2026-12-25)
- [x] **gerak** Gerakannya sama dengan demo Blender, dan kaki atau rodanya tidak selip. → selisih paling besar 1,9 mm dari demo, telapak bergeser 0,3 cm per detik (2026-12-25)
- [x] **tempur** Tembakan, kilat, benturan, dan suaranya keluar dari tempat yang benar. → 6 dari 6 tembakan kena, garisnya mulai tepat di moncong; tanah, tank, regu, dan bangunan dicoba (2026-12-25)
- [x] **mati** Waktu hancur efeknya benar, dan tidak ada model yang tertinggal. → meledak berkeping, tidak ada bangkai, difilmkan (2026-12-25)
- [x] **gerbang** Unitnya keluar dari gerbang pabrik tanpa menembus dinding. → paling jauh 1,56 m dari tengah (kusen 2,65 m), tinggi 4,50 m (kusen 5,15 m) (2026-12-25)

## F. Tutup

- [x] **catatan** Kekurangannya ditulis di `docs/kekurangan-aset.md`. → docs/kekurangan-aset.md
- [x] **bersih** Tidak ada berkas sementara, data pribadi, atau akhir baris yang berubah. → 5 berkas berubah
- [x] **lapor** User sudah dapat laporan: hasil, usulan angka, kekurangan, dan pertanyaan commit. → dilaporkan 2026-12-25, di-commit dan di-push (6fd97a3) (2026-12-25)

<!-- status {"_otomatis": {"bersih": [true, "5 berkas berubah"], "catatan": [true, "docs/kekurangan-aset.md"], "dasar": [true, "sudah ada"], "klip": [true, "144 sampel per langkah (minimal 120)"], "kotak": [true, "mins dan maxs ditulis"], "kredit": [true, "baris terpanjang 497 dari 514 px"], "muat": [true, "3.04 x 4.27 m, bukaan pabrik_robot_f2 5.3 m x 5.15 m"], "nama": [true, "Rail Skirmisher (15 huruf)"], "potret": [true, "robot-skirmisher-f2.png"], "rig": [true, "9 bagian cocok"], "segitiga": [true, "14.097"], "strip": [true, "54 piksel (minimal 40)"], "suara": [true, "1 senjata, 17 klip"], "tekstur": [true, "sama persis, 4096/2048"], "terdaftar": [true, "lengkap"]}, "ai": {"bukti": "9 dibuat 3 tim AI, pertama di detik 473, damage 3612, gugur 1; besi pasukan 19970 (dulu 19970)", "jejak": {"data": "d8f5eb9a81", "skrip": "3f4a867a5c"}, "tanggal": "2026-12-25"}, "cadangan": {"bukti": "Logs/Ceklis/cadangan/robot_skirmisher_f2-6fd97a3", "jejak": {}, "tanggal": "2026-12-25"}, "cetakan": {"bukti": "robot 228 dan 370; bedanya satu railgun di bahu tanpa laras mundur, dan garis tembak langsung kena", "jejak": {}, "tanggal": "2026-12-25"}, "data": {"bukti": "0 dari 224 entri berubah, semuanya disengaja", "jejak": {"data": "d8f5eb9a81"}, "tanggal": "2026-12-25"}, "duel": {"bukti": "menang 70% rata-rata, unit lama 70%", "jejak": {"data": "d8f5eb9a81", "skrip": "3f4a867a5c"}, "tanggal": "2026-12-25"}, "final": {"bukti": "render 13 sudut dan film demo sudah dilihat dan dilaporkan ke user", "jejak": {"model": "0359753be3", "tekstur": "1aa74952ea"}, "tanggal": "2026-12-25"}, "gerak": {"bukti": "selisih paling besar 1,9 mm dari demo, telapak bergeser 0,3 cm per detik", "jejak": {"klip": "e236606821", "model": "0359753be3", "rig": "808710b5b2"}, "tanggal": "2026-12-25"}, "gerbang": {"bukti": "paling jauh 1,56 m dari tengah (kusen 2,65 m), tinggi 4,50 m (kusen 5,15 m)", "jejak": {"model": "0359753be3"}, "tanggal": "2026-12-25"}, "keluar": {"bukti": "32 dari 32 unit keluar", "jejak": {"data": "d8f5eb9a81", "model": "0359753be3", "skrip": "3f4a867a5c"}, "tanggal": "2026-12-25"}, "lapor": {"bukti": "dilaporkan 2026-12-25, di-commit dan di-push (6fd97a3)", "jejak": {}, "tanggal": "2026-12-25"}, "mati": {"bukti": "meledak berkeping, tidak ada bangkai, difilmkan", "jejak": {"model": "0359753be3"}, "tanggal": "2026-12-25"}, "tampil": {"bukti": "model, strip tim, dan kartunya dilihat di tahap railf2", "jejak": {"model": "0359753be3", "potret": "d8833bdc54", "tekstur": "1aa74952ea"}, "tanggal": "2026-12-25"}, "tembakan": {"bukti": "13 dari 13 arah kena", "jejak": {"data": "d8f5eb9a81", "rig": "808710b5b2", "skrip": "3f4a867a5c"}, "tanggal": "2026-12-25"}, "tempur": {"bukti": "6 dari 6 tembakan kena, garisnya mulai tepat di moncong; tanah, tank, regu, dan bangunan dicoba", "jejak": {"rig": "808710b5b2", "skrip": "3f4a867a5c", "suara": "47fe7f9f16"}, "tanggal": "2026-12-25"}} -->
