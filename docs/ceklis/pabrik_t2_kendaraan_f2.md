# Ceklis pabrik_t2_kendaraan_f2

Ditulis oleh `Tools/ceklis/ceklis.py`. Penjelasannya di [ceklis-aset.md](../ceklis-aset.md).

## A. Siapkan

- [x] **cadangan** Berkas lama yang akan ditimpa sudah dicadangkan, karena model, tekstur, potret, dan suara tidak ada di GitHub. → Logs/Ceklis/cadangan/pabrik_t2_kendaraan_f2-3e8e78c (2026-12-26)
- [x] **dasar** Data semua unit sebelum diubah sudah disimpan sebagai pembanding. → sudah ada
- [x] **cetakan** Aset cetakannya sudah dipilih, dan sifat yang beda darinya sudah ditulis: turret, laras yang mundur, jumlah senapan, roda, isi ulang. → Barracks T2 F2; bedanya lubang persegi 10 x 16,4 m, dua daun zigzag, tanpa kipas dan lampu sorot, tiga macam kendaraan (2026-12-26)

## B. Bekukan model

- [x] **segitiga** Jumlah segitiganya 600 sampai 17.000. → 12.800
- [x] **strip** Strip warna timnya terbaca dari kamera RTS. → 2661 piksel (minimal 400)
- [x] **final** Render dan film demonya sudah dilihat semua, tidak ada ventilasi berkisi (user 2026-12-29: "ai slop"), dan tidak ada yang mau diubah lagi. → render dan film GPT dilihat (gpt.jpg, demo.jpg), uji_final.py GPT lulus semua; dari game: model, film lift, warna tim (2026-12-26)

## C. Pasang

- [x] **tekstur** Tekstur di Unity sama persis dengan kemasannya, tanpa kompresi, dan mipmap streaming menyala. → sama persis, 4096/2048
- [x] **kotak** Kotak tembaknya sebatas badan, tidak ikut ke ujung laras. → mins dan maxs ditulis
- [x] **rig** Bagian yang disebut rig dan skripnya memang ada di model, dan `recoil = false` ditulis kalau larasnya tidak mundur. → 6 bagian cocok
- [x] **terdaftar** Unitnya terdaftar di `Faction2Match.cs`. → lengkap
- [x] **nama** Nama unitnya paling panjang 16 huruf, dan nama bangunan muat di panel produksinya. → Vehicle Factory T2 (153 dari 168 piksel)
- [x] **suara** Suara tembakan, mesin, dan hancurnya ada, dan setelan impornya benar. → 0 senjata, 7 klip
- [x] **potret** Potret kartunya dibuat dari tekstur yang terakhir. → pabrik-t2-kendaraan-f2.png
- [x] **lambang** Lambangnya di lapangan (`docs/ui-lapangan.md`) digambar dari model yang terakhir. → Badges.png
- [x] **kredit** Baris di halaman Credits tidak patah, dan pembuat gambar acuannya tercantum. Layarnya sudah penuh sejak 2026-12-26: tombol Back tinggal 8 piksel dari tepi bawah. Unit berikutnya mengisi baris yang masih pendek, atau kartunya dibuat bisa digulir dulu. → baris terpanjang 497 dari 514 px

## D. Simulasi, tanpa Unity

- [x] **data** Dari seluruh daftar unit dan senjata, yang berubah cuma yang dimaksud. Tank dan robot baru otomatis melihat 35 m seperti infanteri; scout, raider, dan sniper didaftarkan di `KEEP_SIGHT`. → 3 dari 225 entri berubah, semuanya disengaja (2026-12-26)
- [ ] **keluar** Semua unit keluar dari pabriknya tanpa menyangkut. → ulang, skrip berubah sejak 2026-12-26
- [x] **lift** Pintunya cuma membuka untuk unit yang sudah jadi, unitnya diserahkan rata tanah, regunya berangkat dari tempatnya berdiri tanpa meloncat, dan pintunya tertutup lagi: diparkiri mobil, dibantu 6 dan 20 engineer, kehabisan besi, dan dibatalkan. → pintu cuma membuka untuk unit yang sudah jadi, 11 unit dari 5 pabrik diserahkan rata tanah (2026-12-30)
- [ ] **ai** Laga AI lawan AI jalan tanpa error, unitnya dibuat, dan pasukan AI tetap sebesar sebelumnya. → ulang, skrip berubah sejak 2026-12-26

## E. Unity, sekali buka untuk semuanya

- [x] **tampil** Model, warna tim lawan, dan kartu unitnya benar. → vehiclet2 2026-12-26: 12.800 segitiga, 4096 RGBA32 + 2048 RGB24 tanpa kompresi, nama Vehicle Factory T2 muat, biru dan merah terbaca, potret kanan-buka (2026-12-26)
- [x] **gerak** Gerakannya sama dengan demo Blender, dan kaki atau rodanya tidak selip. Kaki robot waktu membidik dicek di dalam laga (`WalkerAims`), bukan cuma di luar laga. → vehiclet2 lift: pintu 57 dari 60 frame, lift 76 dari 80 (sisanya terlalu kecil untuk dilihat), kendaraan 0,0 cm dari lift, 0 titik bekas track di atas lubang (2026-12-26)
- [x] **mati** Waktu hancur efeknya benar, dan tidak ada model yang tertinggal. → vehiclet2 tembakbuka dan tembak: hancur waktu lift naik dan waktu tertutup, 0 kendaraan, 0 petak tanah terbuka, dan 0 model tertinggal (2026-12-26)
- [x] **gerbang** Unitnya keluar dari gerbang pabrik tanpa menembus dinding. → vehiclet2 lift: MBT 1,15 m, Heavy Tank 2,08 m, Rocket Artillery 2,51 m dari dinding poros; sim lift dan keluar: semua keluar (2026-12-26)

## F. Tutup

- [x] **catatan** Kekurangannya ditulis di `docs/kekurangan-aset.md`. → docs/kekurangan-aset.md
- [x] **bersih** Tidak ada berkas sementara, data pribadi, atau akhir baris yang berubah. → 64 berkas berubah
- [x] **lapor** User sudah dapat laporan: hasil, usulan angka, kekurangan, dan pertanyaan commit. → dilaporkan 2026-12-26: hasil, usulan nama dan laju kerja, kekurangan; commit, push, dan .exe ditanyakan (2026-12-26)

<!-- status {"_otomatis": {"bersih": [true, "64 berkas berubah"], "catatan": [true, "docs/kekurangan-aset.md"], "dasar": [true, "sudah ada"], "kotak": [true, "mins dan maxs ditulis"], "kredit": [true, "baris terpanjang 497 dari 514 px"], "lambang": [true, "Badges.png"], "nama": [true, "Vehicle Factory T2 (153 dari 168 piksel)"], "potret": [true, "pabrik-t2-kendaraan-f2.png"], "rig": [true, "6 bagian cocok"], "segitiga": [true, "12.800"], "strip": [true, "2661 piksel (minimal 400)"], "suara": [true, "0 senjata, 7 klip"], "tekstur": [true, "sama persis, 4096/2048"], "terdaftar": [true, "lengkap"]}, "ai": {"bukti": "3 dibuat 3 tim AI, pertama di detik 605, damage 0, gugur 1; besi pasukan 63910 (dulu 39260)", "jejak": {"data": "ca0e0b7e8f", "skrip": "44104b1438"}, "tanggal": "2026-12-26"}, "cadangan": {"bukti": "Logs/Ceklis/cadangan/pabrik_t2_kendaraan_f2-3e8e78c", "jejak": {}, "tanggal": "2026-12-26"}, "cetakan": {"bukti": "Barracks T2 F2; bedanya lubang persegi 10 x 16,4 m, dua daun zigzag, tanpa kipas dan lampu sorot, tiga macam kendaraan", "jejak": {}, "tanggal": "2026-12-26"}, "data": {"bukti": "3 dari 225 entri berubah, semuanya disengaja", "jejak": {"data": "ca0e0b7e8f"}, "tanggal": "2026-12-26"}, "final": {"bukti": "render dan film GPT dilihat (gpt.jpg, demo.jpg), uji_final.py GPT lulus semua; dari game: model, film lift, warna tim", "jejak": {"model": "0c90498af7", "tekstur": "b7ff72be89"}, "tanggal": "2026-12-26"}, "gerak": {"bukti": "vehiclet2 lift: pintu 57 dari 60 frame, lift 76 dari 80 (sisanya terlalu kecil untuk dilihat), kendaraan 0,0 cm dari lift, 0 titik bekas track di atas lubang", "jejak": {"klip": "da39a3ee5e", "model": "0c90498af7", "rig": "da39a3ee5e"}, "tanggal": "2026-12-26"}, "gerbang": {"bukti": "vehiclet2 lift: MBT 1,15 m, Heavy Tank 2,08 m, Rocket Artillery 2,51 m dari dinding poros; sim lift dan keluar: semua keluar", "jejak": {"model": "0c90498af7"}, "tanggal": "2026-12-26"}, "keluar": {"bukti": "12 dari 12 unit keluar", "jejak": {"data": "ca0e0b7e8f", "model": "0c90498af7", "skrip": "44104b1438"}, "tanggal": "2026-12-26"}, "lapor": {"bukti": "dilaporkan 2026-12-26: hasil, usulan nama dan laju kerja, kekurangan; commit, push, dan .exe ditanyakan", "jejak": {}, "tanggal": "2026-12-26"}, "lift": {"bukti": "pintu cuma membuka untuk unit yang sudah jadi, 11 unit dari 5 pabrik diserahkan rata tanah", "jejak": {"data": "ca0e0b7e8f", "model": "0c90498af7", "skrip": "43648d4244"}, "tanggal": "2026-12-30"}, "mati": {"bukti": "vehiclet2 tembakbuka dan tembak: hancur waktu lift naik dan waktu tertutup, 0 kendaraan, 0 petak tanah terbuka, dan 0 model tertinggal", "jejak": {"model": "0c90498af7"}, "tanggal": "2026-12-26"}, "tampil": {"bukti": "vehiclet2 2026-12-26: 12.800 segitiga, 4096 RGBA32 + 2048 RGB24 tanpa kompresi, nama Vehicle Factory T2 muat, biru dan merah terbaca, potret kanan-buka", "jejak": {"model": "0c90498af7", "potret": "6bdbabd563", "tekstur": "b7ff72be89"}, "tanggal": "2026-12-26"}} -->
