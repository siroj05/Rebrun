# Ceklis robot_anti_armor_t2_f2

Ditulis oleh `Tools/ceklis/ceklis.py`. Penjelasannya di [ceklis-aset.md](../ceklis-aset.md).

## A. Siapkan

- [x] **cadangan** Berkas lama yang akan ditimpa sudah dicadangkan, karena model, tekstur, potret, dan suara tidak ada di GitHub. → Logs/Ceklis/cadangan/robot_anti_armor_t2_f2-3e8e78c (2026-12-26)
- [x] **dasar** Data semua unit sebelum diubah sudah disimpan sebagai pembanding. → sudah ada
- [x] **cetakan** Aset cetakannya sudah dipilih, dan sifat yang beda darinya sudah ditulis: turret, laras yang mundur, jumlah senapan, roda, isi ulang. → Cetakan: heavy-robot-64 (peluncur roket, jalan) dan regu-bazooka-f2 (semburan belakang). Bedanya: tanpa MG dan gentel, delapan roket dari dua peluncur, lensa dada mengunci 1,5 detik dulu, tutup tabung hilang dan kembali, badan naik 20 cm waktu menoleh, unit tambahan di Barracks T2 (tidak menggantikan apa pun) (2026-12-26)

## B. Bekukan model

- [x] **segitiga** Jumlah segitiganya 600 sampai 17.000. → 13.116
- [x] **strip** Strip warna timnya terbaca dari kamera RTS. → 106 piksel (minimal 40)
- [x] **muat** Ukurannya muat lewat pintu atau poros lift pabriknya. → 1.92 m dari dinding poros pabrik_t2_robot_f2 (serong belakang)
- [x] **final** Render dan film demonya sudah dilihat semua, dan tidak ada yang mau diubah lagi. → uji_140.py lolos: 13.116 segitiga, 22 mesh, 4096/2048/4096, 5,03 x 3,69 x 5,23 m; film 540 frame tanpa frame hitam, sudah bersuara; bentuknya disetujui user 2026-12-26 (2026-12-26)

## C. Pasang

- [x] **tekstur** Tekstur di Unity sama persis dengan kemasannya, tanpa kompresi, dan mipmap streaming menyala. → sama persis, 4096/2048
- [x] **kotak** Kotak tembaknya sebatas badan, tidak ikut ke ujung laras. → mins dan maxs ditulis
- [x] **rig** Bagian yang disebut rig dan skripnya memang ada di model, dan `recoil = false` ditulis kalau larasnya tidak mundur. → 6 bagian cocok
- [x] **klip** Klip jalannya cukup rapat, dan klip regu memuat pohon sendinya. → 144 sampel per langkah (minimal 120)
- [x] **terdaftar** Unitnya terdaftar di `Faction2Match.cs`. → lengkap
- [x] **nama** Nama unitnya paling panjang 16 huruf, dan nama bangunan muat di panel produksinya. → Anti-Armour Mech (16 huruf)
- [x] **suara** Suara tembakan, mesin, dan hancurnya ada, dan setelan impornya benar. → 1 senjata, 16 klip
- [x] **potret** Potret kartunya dibuat dari tekstur yang terakhir. → robot-anti-armor-t2-f2.png
- [x] **lambang** Lambangnya di lapangan (`docs/ui-lapangan.md`) digambar dari model yang terakhir. → Badges.png
- [x] **kredit** Baris di halaman Credits tidak patah, dan pembuat gambar acuannya tercantum. Layarnya sudah penuh sejak 2026-12-26: tombol Back tinggal 8 piksel dari tepi bawah. Unit berikutnya mengisi baris yang masih pendek, atau kartunya dibuat bisa digulir dulu. → baris terpanjang 497 dari 514 px

## D. Simulasi, tanpa Unity

- [x] **data** Dari seluruh daftar unit dan senjata, yang berubah cuma yang dimaksud. → 7 dari 229 entri berubah, semuanya disengaja (2026-12-26)
- [x] **keluar** Semua unit keluar dari pabriknya tanpa menyangkut. → 8 dari 8 unit keluar (2026-12-26)
- [x] **tembakan** Menembak ke segala arah dan jarak, sambil diam dan sambil jalan. → 13 dari 13 arah kena (2026-12-26)
- [x] **duel** Kekuatannya setara unit lama di harga yang sama, ±80 duel per lawan. → menang 38% rata-rata, tidak ada unit lama untuk dibandingkan (2026-12-26)
- [x] **ai** Laga AI lawan AI jalan tanpa error, unitnya dibuat, dan pasukan AI tetap sebesar sebelumnya. → 3 dibuat 3 tim AI, pertama di detik 933, damage 9392, gugur 0; besi pasukan 45220 (dulu 39260) (2026-12-26)

## E. Unity, sekali buka untuk semuanya

- [x] **tampil** Model, warna tim lawan, dan kartu unitnya benar. → mechf2: 13.116 segitiga, 22 mesh, 4096/2048 tanpa kompresi; nama 16 huruf muat di kartu, 1.800 HP, Range 60 m; strip biru terbaca dari kamera RTS; versi musuh dan potret benar (2026-12-26)
- [x] **gerak** Gerakannya sama dengan demo Blender, dan kaki atau rodanya tidak selip. Kaki robot waktu membidik dicek di dalam laga (`WalkerAims`), bukan cuma di luar laga. → mechf2: jalan beda paling jauh 0,6 mm dan 0,00 derajat dari demo, telapak 0,3 cm/dtk; membidik di dalam laga 7,3 mm dan 0,64 derajat, pinggul turun 2,4 cm (2026-12-26)
- [x] **tempur** Tembakan, kilat, benturan, dan suaranya keluar dari tempat yang benar. → mechf2: mengunci 1,49 dtk, 3 salvo x 8, 5 frame antar roket, 360 dan 358 frame antar salvo, paling jauh 0,3 derajat dan 4 cm dari tabungnya; tanah, tank, dan regu kena; suaranya terdengar (2026-12-26)
- [x] **mati** Waktu hancur efeknya benar, dan tidak ada model yang tertinggal. → mechf2: ledakan kelas besar, 0 model tertinggal; dua mech dan Medium Tank menang lawan heavy dan medium tank dalam 16,1 dtk (2026-12-26)
- [x] **gerbang** Unitnya keluar dari gerbang pabrik tanpa menembus dinding. → barrackst2:lift:robot_anti_armor_t2_f2: 0,0 cm dari liftnya, 1,89 m dari dinding poros, pintu membuka setelah robotnya jadi, 0 klik hilang (2026-12-26)

## F. Tutup

- [x] **catatan** Kekurangannya ditulis di `docs/kekurangan-aset.md`. → docs/kekurangan-aset.md
- [x] **bersih** Tidak ada berkas sementara, data pribadi, atau akhir baris yang berubah. → 64 berkas berubah
- [x] **lapor** User sudah dapat laporan: hasil, usulan angka, kekurangan, dan pertanyaan commit. → laporan ke user 2026-12-26: cara bertarung, angka 130 jadi 150, usulan lain, kekurangan, pertanyaan commit (2026-12-26)

<!-- status {"_otomatis": {"bersih": [true, "64 berkas berubah"], "catatan": [true, "docs/kekurangan-aset.md"], "dasar": [true, "sudah ada"], "klip": [true, "144 sampel per langkah (minimal 120)"], "kotak": [true, "mins dan maxs ditulis"], "kredit": [true, "baris terpanjang 497 dari 514 px"], "lambang": [true, "Badges.png"], "muat": [true, "1.92 m dari dinding poros pabrik_t2_robot_f2 (serong belakang)"], "nama": [true, "Anti-Armour Mech (16 huruf)"], "potret": [true, "robot-anti-armor-t2-f2.png"], "rig": [true, "6 bagian cocok"], "segitiga": [true, "13.116"], "strip": [true, "106 piksel (minimal 40)"], "suara": [true, "1 senjata, 16 klip"], "tekstur": [true, "sama persis, 4096/2048"], "terdaftar": [true, "lengkap"]}, "ai": {"bukti": "3 dibuat 3 tim AI, pertama di detik 933, damage 9392, gugur 0; besi pasukan 45220 (dulu 39260)", "jejak": {"data": "6da24a4f34", "skrip": "a7f85c7fd3"}, "tanggal": "2026-12-26"}, "cadangan": {"bukti": "Logs/Ceklis/cadangan/robot_anti_armor_t2_f2-3e8e78c", "jejak": {}, "tanggal": "2026-12-26"}, "cetakan": {"bukti": "Cetakan: heavy-robot-64 (peluncur roket, jalan) dan regu-bazooka-f2 (semburan belakang). Bedanya: tanpa MG dan gentel, delapan roket dari dua peluncur, lensa dada mengunci 1,5 detik dulu, tutup tabung hilang dan kembali, badan naik 20 cm waktu menoleh, unit tambahan di Barracks T2 (tidak menggantikan apa pun)", "jejak": {}, "tanggal": "2026-12-26"}, "data": {"bukti": "7 dari 229 entri berubah, semuanya disengaja", "jejak": {"data": "6da24a4f34"}, "tanggal": "2026-12-26"}, "duel": {"bukti": "menang 38% rata-rata, tidak ada unit lama untuk dibandingkan", "jejak": {"data": "6da24a4f34", "skrip": "a7f85c7fd3"}, "tanggal": "2026-12-26"}, "final": {"bukti": "uji_140.py lolos: 13.116 segitiga, 22 mesh, 4096/2048/4096, 5,03 x 3,69 x 5,23 m; film 540 frame tanpa frame hitam, sudah bersuara; bentuknya disetujui user 2026-12-26", "jejak": {"model": "4b50ac7602", "tekstur": "3f2190ff9a"}, "tanggal": "2026-12-26"}, "gerak": {"bukti": "mechf2: jalan beda paling jauh 0,6 mm dan 0,00 derajat dari demo, telapak 0,3 cm/dtk; membidik di dalam laga 7,3 mm dan 0,64 derajat, pinggul turun 2,4 cm", "jejak": {"klip": "ae1d4010e2", "model": "4b50ac7602", "rig": "b28e5be73a"}, "tanggal": "2026-12-26"}, "gerbang": {"bukti": "barrackst2:lift:robot_anti_armor_t2_f2: 0,0 cm dari liftnya, 1,89 m dari dinding poros, pintu membuka setelah robotnya jadi, 0 klik hilang", "jejak": {"model": "4b50ac7602"}, "tanggal": "2026-12-26"}, "keluar": {"bukti": "8 dari 8 unit keluar", "jejak": {"data": "6da24a4f34", "model": "4b50ac7602", "skrip": "a7f85c7fd3"}, "tanggal": "2026-12-26"}, "lapor": {"bukti": "laporan ke user 2026-12-26: cara bertarung, angka 130 jadi 150, usulan lain, kekurangan, pertanyaan commit", "jejak": {}, "tanggal": "2026-12-26"}, "mati": {"bukti": "mechf2: ledakan kelas besar, 0 model tertinggal; dua mech dan Medium Tank menang lawan heavy dan medium tank dalam 16,1 dtk", "jejak": {"model": "4b50ac7602"}, "tanggal": "2026-12-26"}, "tampil": {"bukti": "mechf2: 13.116 segitiga, 22 mesh, 4096/2048 tanpa kompresi; nama 16 huruf muat di kartu, 1.800 HP, Range 60 m; strip biru terbaca dari kamera RTS; versi musuh dan potret benar", "jejak": {"model": "4b50ac7602", "potret": "f5f08546e8", "tekstur": "3f2190ff9a"}, "tanggal": "2026-12-26"}, "tembakan": {"bukti": "13 dari 13 arah kena", "jejak": {"data": "6da24a4f34", "rig": "b28e5be73a", "skrip": "a7f85c7fd3"}, "tanggal": "2026-12-26"}, "tempur": {"bukti": "mechf2: mengunci 1,49 dtk, 3 salvo x 8, 5 frame antar roket, 360 dan 358 frame antar salvo, paling jauh 0,3 derajat dan 4 cm dari tabungnya; tanah, tank, dan regu kena; suaranya terdengar", "jejak": {"rig": "b28e5be73a", "skrip": "a7f85c7fd3", "suara": "b1cad9738b"}, "tanggal": "2026-12-26"}} -->
