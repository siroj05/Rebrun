# Ceklis robot_elit_t2_f2

Ditulis oleh `Tools/ceklis/ceklis.py`. Penjelasannya di [ceklis-aset.md](../ceklis-aset.md).

## A. Siapkan

- [x] **cadangan** Berkas lama yang akan ditimpa sudah dicadangkan, karena model, tekstur, potret, dan suara tidak ada di GitHub. → Logs/Ceklis/cadangan/robot_elit_t2_f2-ab02f5a (2026-12-29)
- [x] **dasar** Data semua unit sebelum diubah sudah disimpan sebagai pembanding. → sudah ada
- [x] **cetakan** Aset cetakannya sudah dipilih, dan sifat yang beda darinya sudah ditulis: turret, laras yang mundur, jumlah senapan, roda, isi ulang. → Cetakannya regu-infanteri-f2. Bedanya: empat orang setinggi 2,6 m, senapan satu tangan dengan dua laras bergantian (moncong, moncong_2), tangan kanan capit yang bebas, keluar lewat lift, warna biru abu (2026-12-29)

## B. Bekukan model

- [x] **segitiga** Jumlah segitiganya 600 sampai 17.000. → 14.924
- [x] **strip** Strip warna timnya terbaca dari kamera RTS. → 29 piksel (minimal 14)
- [x] **final** Render dan film demonya sudah dilihat semua, tidak ada ventilasi berkisi (user 2026-12-29: "ai slop"), dan tidak ada yang mau diubah lagi. → Empat render akhir dan dua film demo dengan punggung tanpa kisi dilihat 2026-12-29 (2026-12-29)

## C. Pasang

- [x] **tekstur** Tekstur di Unity sama persis dengan kemasannya, tanpa kompresi, dan mipmap streaming menyala. → sama persis, 4096/2048
- [x] **rig** Bagian yang disebut rig dan skripnya memang ada di model, dan `recoil = false` ditulis kalau larasnya tidak mundur. → 0 bagian cocok
- [x] **klip** Klip jalannya cukup rapat, dan klip regu memuat pohon sendinya. → 1 berkas dengan parents
- [x] **terdaftar** Unitnya terdaftar di `Faction2Match.cs`. → lengkap
- [x] **nama** Nama unitnya paling panjang 16 huruf, dan nama bangunan muat di panel produksinya. → Elite Squad (11 huruf)
- [x] **senapan** Senapan regu ada di `SMALL_ARMS`, supaya lemah ke kendaraan. → Twin Battle Rifle
- [x] **suara** Suara tembakan, mesin, dan hancurnya ada, dan setelan impornya benar. → 1 senjata, 10 klip
- [x] **potret** Potret kartunya dibuat dari tekstur yang terakhir. → robot-elit-t2-f2.png
- [x] **lambang** Lambangnya di lapangan (`docs/ui-lapangan.md`) digambar dari model yang terakhir. → Badges.png
- [x] **kredit** Baris di halaman Credits tidak patah, dan pembuat gambar acuannya tercantum. Layarnya sudah penuh sejak 2026-12-26: tombol Back tinggal 8 piksel dari tepi bawah. Unit berikutnya mengisi baris yang masih pendek, atau kartunya dibuat bisa digulir dulu. → baris terpanjang 497 dari 514 px

## D. Simulasi, tanpa Unity

- [x] **data** Dari seluruh daftar unit dan senjata, yang berubah cuma yang dimaksud. → 9 dari 233 entri berubah, semuanya disengaja (2026-12-29)
- [ ] **keluar** Semua unit keluar dari pabriknya tanpa menyangkut. → ulang, skrip berubah sejak 2026-12-29
- [ ] **tembakan** Menembak ke segala arah dan jarak, sambil diam dan sambil jalan. → ulang, skrip berubah sejak 2026-12-29
- [x] **rumah** Tembakannya tidak menembus rumah, dan unitnya memutar sampai garis tembaknya bebas. Senjata yang lintasannya dihitung skrip sendiri harus bertanya ke `ExperimentalSolidRay` (contoh: `recoil_tembus.lua`). → 16 tempat, 0 peluru menembus tembok, 0 kena lewat tembok, 16 dari 16 memutar sampai kena (2026-12-30)
- [ ] **duel** Kekuatannya setara unit lama di harga yang sama, ±80 duel per lawan. → ulang, skrip berubah sejak 2026-12-29
- [ ] **ai** Laga AI lawan AI jalan tanpa error, unitnya dibuat, dan pasukan AI tetap sebesar sebelumnya. → ulang, skrip berubah sejak 2026-12-29

## E. Unity, sekali buka untuk semuanya

- [x] **tampil** Model, warna tim lawan, dan kartu unitnya benar. → Tahap elitf2 dilihat 2026-12-29: 4 x 14.924 segitiga, tekstur 4096 tanpa kompresi, kartu, cincin pilihan, lambang, strip tim biru dan merah (2026-12-29)
- [x] **gerak** Gerakannya sama dengan demo Blender, dan kaki atau rodanya tidak selip. Kaki robot waktu membidik dicek di dalam laga (`WalkerAims`), bukan cuma di luar laga. → Tujuh klip paling jauh 2,1 mm dari Blender; telapak yang menapak bergeser 25,6 cm per detik waktu lari 4,5 m/s (regu lain 23-38) (2026-12-29)
- [ ] **tempur** Tembakan, kilat, benturan, dan suaranya keluar dari tempat yang benar. → ulang, skrip berubah sejak 2026-12-29
- [x] **mati** Waktu hancur efeknya benar, dan tidak ada model yang tertinggal. → Prajurit yang gugur meledak dan meninggalkan bekas; 15 detik sesudah regunya habis tidak ada yang tertinggal (2026-12-29)
- [x] **gerbang** Unitnya keluar dari gerbang pabrik tanpa menembus dinding. → Barracks T2: paling dekat 0,17 m dari dinding poros, tidak ada bekas kaki di atas lubang, berangkat dari tempat berdirinya tanpa meloncat (film dan sim.py lift) (2026-12-29)

## F. Tutup

- [x] **catatan** Kekurangannya ditulis di `docs/kekurangan-aset.md`. → docs/kekurangan-aset.md
- [x] **bersih** Tidak ada berkas sementara, data pribadi, atau akhir baris yang berubah. → tidak berlaku: Yang ditandai cuma Instances.bytes milik peta Cinder Reach, bukan dari pekerjaan regu ini. Berkas regu elit sendiri bersih (2026-12-29) (2026-12-29)
- [x] **lapor** User sudah dapat laporan: hasil, usulan angka, kekurangan, dan pertanyaan commit. → Dilaporkan 2026-12-29: hasil, angka usulan, kekurangan, dan pertanyaan commit (2026-12-29)

<!-- status {"_otomatis": {"bersih": [false, "Assets/Resources/PathTest/cinderreach/Instances.bytes berkas biner"], "catatan": [true, "docs/kekurangan-aset.md"], "dasar": [true, "sudah ada"], "klip": [true, "1 berkas dengan parents"], "kredit": [true, "baris terpanjang 497 dari 514 px"], "lambang": [true, "Badges.png"], "nama": [true, "Elite Squad (11 huruf)"], "potret": [true, "robot-elit-t2-f2.png"], "rig": [true, "0 bagian cocok"], "segitiga": [true, "14.924"], "senapan": [true, "Twin Battle Rifle"], "strip": [true, "29 piksel (minimal 14)"], "suara": [true, "1 senjata, 10 klip"], "tekstur": [true, "sama persis, 4096/2048"], "terdaftar": [true, "lengkap"]}, "ai": {"bukti": "1 dibuat 3 tim AI, pertama di detik 1112, damage 2033, gugur 1; besi pasukan 61340 (dulu 45220)", "jejak": {"data": "b2a5ebd87e", "skrip": "ef2c8abe24"}, "tanggal": "2026-12-29"}, "bersih": {"bukti": "Yang ditandai cuma Instances.bytes milik peta Cinder Reach, bukan dari pekerjaan regu ini. Berkas regu elit sendiri bersih (2026-12-29)", "lewati": true, "tanggal": "2026-12-29"}, "cadangan": {"bukti": "Logs/Ceklis/cadangan/robot_elit_t2_f2-ab02f5a", "jejak": {}, "tanggal": "2026-12-29"}, "cetakan": {"bukti": "Cetakannya regu-infanteri-f2. Bedanya: empat orang setinggi 2,6 m, senapan satu tangan dengan dua laras bergantian (moncong, moncong_2), tangan kanan capit yang bebas, keluar lewat lift, warna biru abu", "jejak": {}, "tanggal": "2026-12-29"}, "data": {"bukti": "9 dari 233 entri berubah, semuanya disengaja", "jejak": {"data": "b2a5ebd87e"}, "tanggal": "2026-12-29"}, "duel": {"bukti": "Menang rata-rata 77 % dari 880 duel berbiaya sama lawan 11 unit T1 Fraksi 1, kalah telak dari Medium Tank dan Heavy Assault Robot. Sesudah itu cuma skrip lift yang berubah (s.lift), tidak dipakai di duel", "jejak": {"data": "b2a5ebd87e", "skrip": "ef2c8abe24"}, "tanggal": "2026-12-29"}, "final": {"bukti": "Empat render akhir dan dua film demo dengan punggung tanpa kisi dilihat 2026-12-29", "jejak": {"model": "52a00535c6", "tekstur": "09eb9973bd"}, "tanggal": "2026-12-29"}, "gerak": {"bukti": "Tujuh klip paling jauh 2,1 mm dari Blender; telapak yang menapak bergeser 25,6 cm per detik waktu lari 4,5 m/s (regu lain 23-38)", "jejak": {"klip": "6743c7beeb", "model": "52a00535c6", "rig": "da39a3ee5e"}, "tanggal": "2026-12-29"}, "gerbang": {"bukti": "Barracks T2: paling dekat 0,17 m dari dinding poros, tidak ada bekas kaki di atas lubang, berangkat dari tempat berdirinya tanpa meloncat (film dan sim.py lift)", "jejak": {"model": "52a00535c6"}, "tanggal": "2026-12-29"}, "keluar": {"bukti": "12 dari 12 unit keluar", "jejak": {"data": "b2a5ebd87e", "model": "52a00535c6", "skrip": "ef2c8abe24"}, "tanggal": "2026-12-29"}, "lapor": {"bukti": "Dilaporkan 2026-12-29: hasil, angka usulan, kekurangan, dan pertanyaan commit", "jejak": {}, "tanggal": "2026-12-29"}, "mati": {"bukti": "Prajurit yang gugur meledak dan meninggalkan bekas; 15 detik sesudah regunya habis tidak ada yang tertinggal", "jejak": {"model": "52a00535c6"}, "tanggal": "2026-12-29"}, "rumah": {"bukti": "16 tempat, 0 peluru menembus tembok, 0 kena lewat tembok, 16 dari 16 memutar sampai kena", "jejak": {"data": "b2a5ebd87e", "rig": "da39a3ee5e", "skrip": "511667a09c"}, "tanggal": "2026-12-30"}, "tampil": {"bukti": "Tahap elitf2 dilihat 2026-12-29: 4 x 14.924 segitiga, tekstur 4096 tanpa kompresi, kartu, cincin pilihan, lambang, strip tim biru dan merah", "jejak": {"model": "52a00535c6", "potret": "dbf39e627a", "tekstur": "09eb9973bd"}, "tanggal": "2026-12-29"}, "tembakan": {"bukti": "13 dari 13 arah kena", "jejak": {"data": "b2a5ebd87e", "rig": "da39a3ee5e", "skrip": "ef2c8abe24"}, "tanggal": "2026-12-29"}, "tempur": {"bukti": "Tracer putih neon dan kilat keluar dari kedua laras, terlihat dari dekat dan dari kamera RTS; suara senapan_elit ada di filmnya", "jejak": {"rig": "da39a3ee5e", "skrip": "ef2c8abe24", "suara": "9ee01ab4ed"}, "tanggal": "2026-12-29"}} -->
