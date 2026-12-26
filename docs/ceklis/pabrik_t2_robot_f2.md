# Ceklis pabrik_t2_robot_f2

Ditulis oleh `Tools/ceklis/ceklis.py`. Penjelasannya di [ceklis-aset.md](../ceklis-aset.md).

## A. Siapkan

- [x] **cadangan** Berkas lama yang akan ditimpa sudah dicadangkan, karena model, tekstur, potret, dan suara tidak ada di GitHub. → Logs/Ceklis/cadangan/pabrik_t2_robot_f2-6fd97a3 (2026-12-26)
- [x] **dasar** Data semua unit sebelum diubah sudah disimpan sebagai pembanding. → sudah ada
- [x] **cetakan** Aset cetakannya sudah dipilih, dan sifat yang beda darinya sudah ditulis: turret, laras yang mundur, jumlah senapan, roda, isi ulang. → barracks-f2 + low-poly barracks-t2-f2. Beda: pintu berayun 115 derajat, lift naik 8,05 m dari dalam tanah, tanah Unity dilubangi, robot digambar di ketinggian lift (2026-12-26)

## B. Bekukan model

- [x] **segitiga** Jumlah segitiganya 600 sampai 17.000. → 7.672
- [x] **strip** Strip warna timnya terbaca dari kamera RTS. → 1439 piksel (minimal 400)
- [x] **final** Render dan film demonya sudah dilihat semua, dan tidak ada yang mau diubah lagi. → 6 render akhir, tertutup, terbuka, dan lift naik, 3 warna tim; model dibekukan (2026-12-26)

## C. Pasang

- [x] **tekstur** Tekstur di Unity sama persis dengan kemasannya, tanpa kompresi, dan mipmap streaming menyala. → sama persis, 4096/2048
- [x] **kotak** Kotak tembaknya sebatas badan, tidak ikut ke ujung laras. → mins dan maxs ditulis
- [x] **rig** Bagian yang disebut rig dan skripnya memang ada di model, dan `recoil = false` ditulis kalau larasnya tidak mundur. → 8 bagian cocok
- [x] **terdaftar** Unitnya terdaftar di `Faction2Match.cs`. → lengkap
- [x] **nama** Nama unitnya paling panjang 16 huruf, dan nama bangunan muat di panel produksinya. → Barracks T2 (100 dari 168 piksel)
- [x] **suara** Suara tembakan, mesin, dan hancurnya ada, dan setelan impornya benar. → 0 senjata, 7 klip
- [x] **potret** Potret kartunya dibuat dari tekstur yang terakhir. → pabrik-t2-robot-f2.png
- [x] **lambang** Lambangnya di lapangan (`docs/ui-lapangan.md`) digambar dari model yang terakhir. → Badges.png
- [x] **kredit** Baris di halaman Credits tidak patah, dan pembuat gambar acuannya tercantum. Layarnya sudah penuh sejak 2026-12-26: tombol Back tinggal 8 piksel dari tepi bawah. Unit berikutnya mengisi baris yang masih pendek, atau kartunya dibuat bisa digulir dulu. → baris terpanjang 497 dari 514 px

## D. Simulasi, tanpa Unity

- [x] **data** Dari seluruh daftar unit dan senjata, yang berubah cuma yang dimaksud. → 3 dari 225 entri berubah, semuanya disengaja (2026-12-26)
- [x] **keluar** Semua unit keluar dari pabriknya tanpa menyangkut. → 4 dari 4 unit keluar (2026-12-26)
- [x] **lift** Pintunya cuma membuka untuk unit yang sudah jadi, unitnya diserahkan rata tanah, dan pintunya tertutup lagi: diparkiri mobil, dibantu 6 dan 20 engineer, kehabisan besi, dan dibatalkan. → pintu cuma membuka untuk unit yang sudah jadi, 10 unit dari 5 pabrik diserahkan rata tanah (2026-12-26)
- [x] **ai** Laga AI lawan AI jalan tanpa error, unitnya dibuat, dan pasukan AI tetap sebesar sebelumnya. → 3 dibuat 3 tim AI, pertama di detik 810, damage 0, gugur 1; besi pasukan 63910 (dulu 39260) (2026-12-26)

## E. Unity, sekali buka untuk semuanya

- [x] **tampil** Model, warna tim lawan, dan kartu unitnya benar. → barrackst2 2026-12-26: 7.672 segitiga, 4096 RGBA32 + 2048 RGB24 tanpa kompresi, nama Barracks T2, tim biru dan merah terbaca dari kamera RTS dekat dan jauh, klik kena pelatnya saja (2026-12-26)
- [x] **gerak** Gerakannya sama dengan demo Blender, dan kaki atau rodanya tidak selip. Kaki robot waktu membidik dicek di dalam laga (`WalkerAims`), bukan cuma di luar laga. → barrackst2: pintu 56 dari 60 frame, lift 76 dari 80 (sisanya terlalu kecil untuk dilihat), robot 0,0 cm dari lantai lift; pintu mulai membuka 4 frame setelah robotnya 99,9 % jadi, robot setengah jadi terlihat di 0 dari 12.119 gambar (2026-12-26)
- [x] **mati** Waktu hancur efeknya benar, dan tidak ada model yang tertinggal. → barrackst2 tembakbuka dan tembak: hancur waktu lift naik dan waktu tertutup, 0 robot, 0 petak tanah terbuka, 0 model tertinggal; filmnya dilihat (2026-12-26)
- [x] **gerbang** Unitnya keluar dari gerbang pabrik tanpa menembus dinding. → barrackst2 lift: kotak robot 2,67 m dari tengah poros (dinding 5,00 m), jalan keluar lewat depan, pintu tertutup 238 frame setelah robot dilepas; tanah lereng dan engineerf2 lolos (2026-12-26)

## F. Tutup

- [x] **catatan** Kekurangannya ditulis di `docs/kekurangan-aset.md`. → docs/kekurangan-aset.md
- [x] **bersih** Tidak ada berkas sementara, data pribadi, atau akhir baris yang berubah. → 64 berkas berubah
- [x] **lapor** User sudah dapat laporan: hasil, usulan angka, kekurangan, dan pertanyaan commit. → 2026-12-26: hasil, film, pilihan Claude, kekurangan, dan pertanyaan commit/push/.exe dilaporkan (2026-12-26)

<!-- status {"_otomatis": {"bersih": [true, "64 berkas berubah"], "catatan": [true, "docs/kekurangan-aset.md"], "dasar": [true, "sudah ada"], "kotak": [true, "mins dan maxs ditulis"], "kredit": [true, "baris terpanjang 497 dari 514 px"], "lambang": [true, "Badges.png"], "nama": [true, "Barracks T2 (100 dari 168 piksel)"], "potret": [true, "pabrik-t2-robot-f2.png"], "rig": [true, "8 bagian cocok"], "segitiga": [true, "7.672"], "strip": [true, "1439 piksel (minimal 400)"], "suara": [true, "0 senjata, 7 klip"], "tekstur": [true, "sama persis, 4096/2048"], "terdaftar": [true, "lengkap"]}, "ai": {"bukti": "3 dibuat 3 tim AI, pertama di detik 810, damage 0, gugur 1; besi pasukan 63910 (dulu 39260)", "jejak": {"data": "1f3da0fba1", "skrip": "44104b1438"}, "tanggal": "2026-12-26"}, "cadangan": {"bukti": "Logs/Ceklis/cadangan/pabrik_t2_robot_f2-6fd97a3", "jejak": {}, "tanggal": "2026-12-26"}, "cetakan": {"bukti": "barracks-f2 + low-poly barracks-t2-f2. Beda: pintu berayun 115 derajat, lift naik 8,05 m dari dalam tanah, tanah Unity dilubangi, robot digambar di ketinggian lift", "jejak": {}, "tanggal": "2026-12-26"}, "data": {"bukti": "3 dari 225 entri berubah, semuanya disengaja", "jejak": {"data": "1f3da0fba1"}, "tanggal": "2026-12-26"}, "final": {"bukti": "6 render akhir, tertutup, terbuka, dan lift naik, 3 warna tim; model dibekukan", "jejak": {"model": "5d6750d232", "tekstur": "f404012c2f"}, "tanggal": "2026-12-26"}, "gerak": {"bukti": "barrackst2: pintu 56 dari 60 frame, lift 76 dari 80 (sisanya terlalu kecil untuk dilihat), robot 0,0 cm dari lantai lift; pintu mulai membuka 4 frame setelah robotnya 99,9 % jadi, robot setengah jadi terlihat di 0 dari 12.119 gambar", "jejak": {"klip": "da39a3ee5e", "model": "5d6750d232", "rig": "da39a3ee5e"}, "tanggal": "2026-12-26"}, "gerbang": {"bukti": "barrackst2 lift: kotak robot 2,67 m dari tengah poros (dinding 5,00 m), jalan keluar lewat depan, pintu tertutup 238 frame setelah robot dilepas; tanah lereng dan engineerf2 lolos", "jejak": {"model": "5d6750d232"}, "tanggal": "2026-12-26"}, "keluar": {"bukti": "4 dari 4 unit keluar", "jejak": {"data": "1f3da0fba1", "model": "5d6750d232", "skrip": "44104b1438"}, "tanggal": "2026-12-26"}, "lapor": {"bukti": "2026-12-26: hasil, film, pilihan Claude, kekurangan, dan pertanyaan commit/push/.exe dilaporkan", "jejak": {}, "tanggal": "2026-12-26"}, "lift": {"bukti": "pintu cuma membuka untuk unit yang sudah jadi, 10 unit dari 5 pabrik diserahkan rata tanah", "jejak": {"data": "1f3da0fba1", "model": "5d6750d232", "skrip": "44104b1438"}, "tanggal": "2026-12-26"}, "mati": {"bukti": "barrackst2 tembakbuka dan tembak: hancur waktu lift naik dan waktu tertutup, 0 robot, 0 petak tanah terbuka, 0 model tertinggal; filmnya dilihat", "jejak": {"model": "5d6750d232"}, "tanggal": "2026-12-26"}, "tampil": {"bukti": "barrackst2 2026-12-26: 7.672 segitiga, 4096 RGBA32 + 2048 RGB24 tanpa kompresi, nama Barracks T2, tim biru dan merah terbaca dari kamera RTS dekat dan jauh, klik kena pelatnya saja", "jejak": {"model": "5d6750d232", "potret": "d10d10232f", "tekstur": "f404012c2f"}, "tanggal": "2026-12-26"}} -->
