# Ceklis heavy_tank_f2

Ditulis oleh `Tools/ceklis/ceklis.py`. Penjelasannya di [ceklis-aset.md](../ceklis-aset.md).

## A. Siapkan

- [x] **cadangan** Berkas lama yang akan ditimpa sudah dicadangkan, karena model, tekstur, potret, dan suara tidak ada di GitHub. → Logs/Ceklis/cadangan/heavy_tank_f2-ab02f5a (2026-12-27)
- [x] **dasar** Data semua unit sebelum diubah sudah disimpan sebagai pembanding. → sudah ada
- [x] **cetakan** Aset cetakannya sudah dipilih, dan sifat yang beda darinya sudah ditulis: turret, laras yang mundur, jumlah senapan, roda, isi ulang. → light-tank-01 dan recoil_destroyer_f2.lua (track, tanpa turret) + skirmisher-railgun-f2 (railgun). Bedanya: tanpa turret, inti mundur 17,5 cm, satu railgun, daya diisi 1,5 detik, pelurunya menembus, track tidak ikut berayun (2026-12-27)

## B. Bekukan model

- [x] **segitiga** Jumlah segitiganya 600 sampai 17.000. → 16.398
- [x] **strip** Strip warna timnya terbaca dari kamera RTS. → 162 piksel (minimal 40)
- [x] **muat** Ukurannya muat lewat pintu atau poros lift pabriknya. → 2.10 m dari dinding poros pabrik_t2_kendaraan_f2 (samping)
- [x] **final** Render dan film demonya sudah dilihat semua, tidak ada ventilasi berkisi (user 2026-12-29: "ai slop"), dan tidak ada yang mau diubah lagi. → render dan film 474 frame sudah dilihat, bentuknya disetujui user 2026-12-27 (2026-12-27)

## C. Pasang

- [x] **tekstur** Tekstur di Unity sama persis dengan kemasannya, tanpa kompresi, dan mipmap streaming menyala. → sama persis, 4096/2048
- [x] **kotak** Kotak tembaknya sebatas badan, tidak ikut ke ujung laras. → mins dan maxs ditulis
- [x] **rig** Bagian yang disebut rig dan skripnya memang ada di model, dan `recoil = false` ditulis kalau larasnya tidak mundur. → 19 bagian cocok
- [x] **terdaftar** Unitnya terdaftar di `Faction2Match.cs`. → lengkap
- [x] **nama** Nama unitnya paling panjang 16 huruf, dan nama bangunan muat di panel produksinya. → memakai nama lama
- [x] **suara** Suara tembakan, mesin, dan hancurnya ada, dan setelan impornya benar. → 2 senjata, 24 klip
- [x] **potret** Potret kartunya dibuat dari tekstur yang terakhir. → heavy-tank-f2.png
- [x] **lambang** Lambangnya di lapangan (`docs/ui-lapangan.md`) digambar dari model yang terakhir. → Badges.png
- [x] **kredit** Baris di halaman Credits tidak patah, dan pembuat gambar acuannya tercantum. Layarnya sudah penuh sejak 2026-12-26: tombol Back tinggal 8 piksel dari tepi bawah. Unit berikutnya mengisi baris yang masih pendek, atau kartunya dibuat bisa digulir dulu. → baris terpanjang 497 dari 514 px

## D. Simulasi, tanpa Unity

- [x] **data** Dari seluruh daftar unit dan senjata, yang berubah cuma yang dimaksud. → 4 dari 229 entri berubah, semuanya disengaja (2026-12-27)
- [ ] **keluar** Semua unit keluar dari pabriknya tanpa menyangkut. → ulang, skrip berubah sejak 2026-12-27
- [ ] **tembakan** Menembak ke segala arah dan jarak, sambil diam dan sambil jalan. → ulang, skrip berubah sejak 2026-12-27
- [x] **rumah** Tembakannya tidak menembus rumah, dan unitnya memutar sampai garis tembaknya bebas. Senjata yang lintasannya dihitung skrip sendiri harus bertanya ke `ExperimentalSolidRay` (contoh: `recoil_tembus.lua`). → 16 tempat, 0 peluru menembus tembok, 0 kena lewat tembok, 16 dari 16 memutar sampai kena (2026-12-30)
- [ ] **duel** Kekuatannya setara unit lama di harga yang sama, ±80 duel per lawan. → ulang, skrip berubah sejak 2026-12-27
- [ ] **ai** Laga AI lawan AI jalan tanpa error, unitnya dibuat, dan pasukan AI tetap sebesar sebelumnya. → ulang, skrip berubah sejak 2026-12-27

## E. Unity, sekali buka untuk semuanya

- [x] **tampil** Model, warna tim lawan, dan kartu unitnya benar. → 16.398 segitiga, 5,59 x 9,47 x 7,75 m, tekstur tanpa kompresi, strip merah lawan benar, kartu terbaca lengkap (tankberatf2, dua putaran) (2026-12-27)
- [x] **gerak** Gerakannya sama dengan demo Blender, dan kaki atau rodanya tidak selip. Kaki robot waktu membidik dicek di dalam laga (`WalkerAims`), bukan cuma di luar laga. → 4,00 m/s, 100 dari 100 gambar track maju, sabuk 0,1-0,3 cm dari tanah dan tidak ikut miring waktu badannya berayun (2026-12-27)
- [ ] **tempur** Tembakan, kilat, benturan, dan suaranya keluar dari tempat yang benar. → ulang, skrip berubah sejak 2026-12-27
- [x] **mati** Waktu hancur efeknya benar, dan tidak ada model yang tertinggal. → meledak dan tidak ada model yang tertinggal (tankberatf2, putaran 1) (2026-12-27)
- [x] **gerbang** Unitnya keluar dari gerbang pabrik tanpa menembus dinding. → naik lift Vehicle Factory T2 tanpa error, 2,10 m dari dinding poros (vehiclet2:lift:heavy_tank_f2) (2026-12-27)

## F. Tutup

- [x] **catatan** Kekurangannya ditulis di `docs/kekurangan-aset.md`. → docs/kekurangan-aset.md
- [ ] **bersih** Tidak ada berkas sementara, data pribadi, atau akhir baris yang berubah. → Assets/Resources/PathTest/cinderreach/Instances.bytes berkas biner
- [x] **lapor** User sudah dapat laporan: hasil, usulan angka, kekurangan, dan pertanyaan commit. → laporan 2026-12-27: hasil, angka usulan, kekurangan, dan pertanyaan commit (2026-12-27)

<!-- status {"_otomatis": {"bersih": [false, "Assets/Resources/PathTest/cinderreach/Instances.bytes berkas biner"], "catatan": [true, "docs/kekurangan-aset.md"], "dasar": [true, "sudah ada"], "kotak": [true, "mins dan maxs ditulis"], "kredit": [true, "baris terpanjang 497 dari 514 px"], "lambang": [true, "Badges.png"], "muat": [true, "2.10 m dari dinding poros pabrik_t2_kendaraan_f2 (samping)"], "nama": [null, "memakai nama lama"], "potret": [true, "heavy-tank-f2.png"], "rig": [true, "19 bagian cocok"], "segitiga": [true, "16.398"], "strip": [true, "162 piksel (minimal 40)"], "suara": [true, "2 senjata, 24 klip"], "tekstur": [true, "sama persis, 4096/2048"], "terdaftar": [true, "lengkap"]}, "ai": {"bukti": "5 dibuat 3 tim AI, pertama di detik 785, damage 28629, gugur 2; besi pasukan 64750 (dulu 45220)", "jejak": {"data": "4c39107f40", "skrip": "6f7dc86036"}, "tanggal": "2026-12-27"}, "cadangan": {"bukti": "Logs/Ceklis/cadangan/heavy_tank_f2-ab02f5a", "jejak": {}, "tanggal": "2026-12-27"}, "cetakan": {"bukti": "light-tank-01 dan recoil_destroyer_f2.lua (track, tanpa turret) + skirmisher-railgun-f2 (railgun). Bedanya: tanpa turret, inti mundur 17,5 cm, satu railgun, daya diisi 1,5 detik, pelurunya menembus, track tidak ikut berayun", "jejak": {}, "tanggal": "2026-12-27"}, "data": {"bukti": "4 dari 229 entri berubah, semuanya disengaja", "jejak": {"data": "4c39107f40"}, "tanggal": "2026-12-27"}, "duel": {"bukti": "menang 78% rata-rata, unit lama 71%", "jejak": {"data": "4c39107f40", "skrip": "6f7dc86036"}, "tanggal": "2026-12-27"}, "final": {"bukti": "render dan film 474 frame sudah dilihat, bentuknya disetujui user 2026-12-27", "jejak": {"model": "e60542d4f6", "tekstur": "8dfd04bc56"}, "tanggal": "2026-12-27"}, "gerak": {"bukti": "4,00 m/s, 100 dari 100 gambar track maju, sabuk 0,1-0,3 cm dari tanah dan tidak ikut miring waktu badannya berayun", "jejak": {"klip": "da39a3ee5e", "model": "e60542d4f6", "rig": "fa2ca94645"}, "tanggal": "2026-12-27"}, "gerbang": {"bukti": "naik lift Vehicle Factory T2 tanpa error, 2,10 m dari dinding poros (vehiclet2:lift:heavy_tank_f2)", "jejak": {"model": "e60542d4f6"}, "tanggal": "2026-12-27"}, "keluar": {"bukti": "12 dari 12 unit keluar", "jejak": {"data": "4c39107f40", "model": "e60542d4f6", "skrip": "6f7dc86036"}, "tanggal": "2026-12-27"}, "lapor": {"bukti": "laporan 2026-12-27: hasil, angka usulan, kekurangan, dan pertanyaan commit", "jejak": {}, "tanggal": "2026-12-27"}, "mati": {"bukti": "meledak dan tidak ada model yang tertinggal (tankberatf2, putaran 1)", "jejak": {"model": "e60542d4f6"}, "tanggal": "2026-12-27"}, "rumah": {"bukti": "16 tempat, 0 peluru menembus tembok, 0 kena lewat tembok, 16 dari 16 memutar sampai kena", "jejak": {"data": "4c39107f40", "rig": "fa2ca94645", "skrip": "3056c2c400"}, "tanggal": "2026-12-30"}, "tampil": {"bukti": "16.398 segitiga, 5,59 x 9,47 x 7,75 m, tekstur tanpa kompresi, strip merah lawan benar, kartu terbaca lengkap (tankberatf2, dua putaran)", "jejak": {"model": "e60542d4f6", "potret": "45fc0154cd", "tekstur": "8dfd04bc56"}, "tanggal": "2026-12-27"}, "tembakan": {"bukti": "13 dari 13 arah kena", "jejak": {"data": "4c39107f40", "rig": "fa2ca94645", "skrip": "6f7dc86036"}, "tanggal": "2026-12-27"}, "tempur": {"bukti": "isi daya 1,61 dtk, hentakan 17,5 cm, 149-150 frame per tembakan, garis paling jauh 1,2 derajat dari laras, suara tembakan dan isi dayanya keluar", "jejak": {"rig": "fa2ca94645", "skrip": "6f7dc86036", "suara": "4c7521cea6"}, "tanggal": "2026-12-27"}} -->
