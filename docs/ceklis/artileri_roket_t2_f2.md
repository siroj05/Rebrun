# Ceklis artileri_roket_t2_f2

Ditulis oleh `Tools/ceklis/ceklis.py`. Penjelasannya di [ceklis-aset.md](../ceklis-aset.md).

## A. Siapkan

- [x] **cadangan** Berkas lama yang akan ditimpa sudah dicadangkan, karena model, tekstur, potret, dan suara tidak ada di GitHub. → Logs/Ceklis/cadangan/artileri_roket_t2_f2-ab02f5a (2026-12-30)
- [x] **dasar** Data semua unit sebelum diubah sudah disimpan sebagai pembanding. → sudah ada
- [x] **cetakan** Aset cetakannya sudah dipilih, dan sifat yang beda darinya sudah ditulis: turret, laras yang mundur, jumlah senapan, roda, isi ulang. → raider-28 (roda, kemudi) dan heavy-tank-400; bedanya: kotak yang terangkat, memutar, dan membuka pintu, truknya tidak memutar, tidak ada laras yang mundur (2026-12-30)

## B. Bekukan model

- [x] **segitiga** Jumlah segitiganya 600 sampai 17.000. → 16.494
- [x] **strip** Strip warna timnya terbaca dari kamera RTS. → 160 piksel (minimal 40)
- [x] **muat** Ukurannya muat lewat pintu atau poros lift pabriknya. → 2.29 m dari dinding poros pabrik_t2_kendaraan_f2 (belakang)
- [x] **final** Render dan film demonya sudah dilihat semua, tidak ada ventilasi berkisi (user 2026-12-29: "ai slop"), dan tidak ada yang mau diubah lagi. → render, film 15,8 detik bersuara, uji_257.py lolos; tanpa ventilasi berkisi (2026-12-30)

## C. Pasang

- [x] **tekstur** Tekstur di Unity sama persis dengan kemasannya, tanpa kompresi, dan mipmap streaming menyala. → sama persis, 4096/2048
- [x] **kotak** Kotak tembaknya sebatas badan, tidak ikut ke ujung laras. → mins dan maxs ditulis
- [x] **rig** Bagian yang disebut rig dan skripnya memang ada di model, dan `recoil = false` ditulis kalau larasnya tidak mundur. → 37 bagian cocok
- [x] **terdaftar** Unitnya terdaftar di `Faction2Match.cs`. → lengkap
- [x] **nama** Nama unitnya paling panjang 16 huruf, dan nama bangunan muat di panel produksinya. → memakai nama lama
- [x] **suara** Suara tembakan, mesin, dan hancurnya ada, dan setelan impornya benar. → 1 senjata, 17 klip
- [x] **potret** Potret kartunya dibuat dari tekstur yang terakhir. → artileri-roket-t2-f2.png
- [x] **lambang** Lambangnya di lapangan (`docs/ui-lapangan.md`) digambar dari model yang terakhir. → Badges.png
- [x] **kredit** Baris di halaman Credits tidak patah, dan pembuat gambar acuannya tercantum. Layarnya sudah penuh sejak 2026-12-26: tombol Back tinggal 8 piksel dari tepi bawah. Unit berikutnya mengisi baris yang masih pendek, atau kartunya dibuat bisa digulir dulu. → baris terpanjang 497 dari 514 px

## D. Simulasi, tanpa Unity

- [x] **data** Dari seluruh daftar unit dan senjata, yang berubah cuma yang dimaksud. Tank dan robot baru otomatis melihat 35 m seperti infanteri; scout, raider, dan sniper didaftarkan di `KEEP_SIGHT`. → cuma unit dan senjatanya sendiri; perubahan lain dari pandangan 35 m dan regu elit (belum di-commit), dan solids_lob di enam senjata artileri (2026-12-30)
- [x] **keluar** Semua unit keluar dari pabriknya tanpa menyangkut. → 12 dari 12 unit keluar (2026-12-30)
- [x] **tembakan** Menembak ke segala arah dan jarak, sambil diam dan sambil jalan. → tidak berlaku: sasarannya lebih dekat dari jarak minimum 30 m; diganti uji_roket.lua, 14 dari 14 lolos (2026-12-30)
- [x] **rumah** Tembakannya tidak menembus rumah, dan unitnya memutar sampai garis tembaknya bebas. Senjata yang lintasannya dihitung skrip sendiri harus bertanya ke `ExperimentalSolidRay` (contoh: `recoil_tembus.lua`). → 16 dari 16 menembak lewat atap dari tempatnya, 21 dari 384 peluru berhenti di bangunan (2026-12-30)
- [x] **duel** Kekuatannya setara unit lama di harga yang sama, ±80 duel per lawan. → menang 1% rata-rata, unit lama 3% (2026-12-30)
- [x] **ai** Laga AI lawan AI jalan tanpa error, unitnya dibuat, dan pasukan AI tetap sebesar sebelumnya. → uji_ai_t2.lua di dua peta: 16 truk, 1.515 roket, damage 22.591, 3 hancur; dibuat sendiri mulai menit 7 (2026-12-30)

## E. Unity, sekali buka untuk semuanya

- [x] **tampil** Model, warna tim lawan, dan kartu unitnya benar. → roketf2: 16.494 segitiga, 4096 tanpa kompresi, strip merah di tim lawan, kartu benar (2026-12-30)
- [x] **gerak** Gerakannya sama dengan demo Blender, dan kaki atau rodanya tidak selip. Kaki robot waktu membidik dicek di dalam laga (`WalkerAims`), bukan cuma di luar laga. → kotak selisih paling besar 2,1 derajat dari demo, ban 0-1 cm dari tanah (2026-12-30)
- [x] **tempur** Tembakan, kilat, benturan, dan suaranya keluar dari tempat yang benar. → 2 salvo 12 roket, jeda 0,2 dtk, 20 dtk antar salvo, api di belakang kotak, suara terdengar 24 kali (2026-12-30)
- [x] **mati** Waktu hancur efeknya benar, dan tidak ada model yang tertinggal. → meledak, roda dan kotaknya terlempar, 0 model tertinggal (2026-12-30)
- [x] **gerbang** Unitnya keluar dari gerbang pabrik tanpa menembus dinding. → vehiclet2: rata lift, 2,29 m dari dinding poros (2026-12-30)

## F. Tutup

- [x] **catatan** Kekurangannya ditulis di `docs/kekurangan-aset.md`. → docs/kekurangan-aset.md
- [x] **bersih** Tidak ada berkas sementara, data pribadi, atau akhir baris yang berubah. → tidak berlaku: yang ditandai: geometri.json memang berkas baru dari model baru, dan Instances.bytes/Scenery.bytes milik peta Cinder Reach (2026-12-30)
- [x] **lapor** User sudah dapat laporan: hasil, usulan angka, kekurangan, dan pertanyaan commit. → laporan 2026-12-30: hasil, angka usulan, kekurangan, perbaikan artileri, dan pertanyaan commit (2026-12-30)

<!-- status {"_otomatis": {"bersih": [false, "Tools/recoil_units/artileri_roket_t2_f2/geometri.json berubah semua barisnya (akhir baris?); Assets/Resources/PathTest/cinderreach/Instances.bytes berkas biner; Assets/Resources/PathTest/cinderreach/Scenery.bytes berkas biner"], "catatan": [true, "docs/kekurangan-aset.md"], "dasar": [true, "sudah ada"], "kotak": [true, "mins dan maxs ditulis"], "kredit": [true, "baris terpanjang 497 dari 514 px"], "lambang": [true, "Badges.png"], "muat": [true, "2.29 m dari dinding poros pabrik_t2_kendaraan_f2 (belakang)"], "nama": [null, "memakai nama lama"], "potret": [true, "artileri-roket-t2-f2.png"], "rig": [true, "37 bagian cocok"], "segitiga": [true, "16.494"], "strip": [true, "160 piksel (minimal 40)"], "suara": [true, "1 senjata, 17 klip"], "tekstur": [true, "sama persis, 4096/2048"], "terdaftar": [true, "lengkap"]}, "ai": {"bukti": "uji_ai_t2.lua di dua peta: 16 truk, 1.515 roket, damage 22.591, 3 hancur; dibuat sendiri mulai menit 7", "jejak": {"data": "500d0b6a31", "skrip": "a25a912edd"}, "tanggal": "2026-12-30"}, "bersih": {"bukti": "yang ditandai: geometri.json memang berkas baru dari model baru, dan Instances.bytes/Scenery.bytes milik peta Cinder Reach", "lewati": true, "tanggal": "2026-12-30"}, "cadangan": {"bukti": "Logs/Ceklis/cadangan/artileri_roket_t2_f2-ab02f5a", "jejak": {}, "tanggal": "2026-12-30"}, "cetakan": {"bukti": "raider-28 (roda, kemudi) dan heavy-tank-400; bedanya: kotak yang terangkat, memutar, dan membuka pintu, truknya tidak memutar, tidak ada laras yang mundur", "jejak": {}, "tanggal": "2026-12-30"}, "data": {"bukti": "cuma unit dan senjatanya sendiri; perubahan lain dari pandangan 35 m dan regu elit (belum di-commit), dan solids_lob di enam senjata artileri", "jejak": {"data": "500d0b6a31"}, "tanggal": "2026-12-30"}, "duel": {"bukti": "menang 1% rata-rata, unit lama 3%", "jejak": {"data": "500d0b6a31", "skrip": "a25a912edd"}, "tanggal": "2026-12-30"}, "final": {"bukti": "render, film 15,8 detik bersuara, uji_257.py lolos; tanpa ventilasi berkisi", "jejak": {"model": "6743933751", "tekstur": "5003f3e30c"}, "tanggal": "2026-12-30"}, "gerak": {"bukti": "kotak selisih paling besar 2,1 derajat dari demo, ban 0-1 cm dari tanah", "jejak": {"klip": "da39a3ee5e", "model": "6743933751", "rig": "ed984c5f88"}, "tanggal": "2026-12-30"}, "gerbang": {"bukti": "vehiclet2: rata lift, 2,29 m dari dinding poros", "jejak": {"model": "6743933751"}, "tanggal": "2026-12-30"}, "keluar": {"bukti": "12 dari 12 unit keluar", "jejak": {"data": "500d0b6a31", "model": "6743933751", "skrip": "a25a912edd"}, "tanggal": "2026-12-30"}, "lapor": {"bukti": "laporan 2026-12-30: hasil, angka usulan, kekurangan, perbaikan artileri, dan pertanyaan commit", "jejak": {}, "tanggal": "2026-12-30"}, "mati": {"bukti": "meledak, roda dan kotaknya terlempar, 0 model tertinggal", "jejak": {"model": "6743933751"}, "tanggal": "2026-12-30"}, "rumah": {"bukti": "16 dari 16 menembak lewat atap dari tempatnya, 21 dari 384 peluru berhenti di bangunan", "jejak": {"data": "500d0b6a31", "rig": "ed984c5f88", "skrip": "a25a912edd"}, "tanggal": "2026-12-30"}, "tampil": {"bukti": "roketf2: 16.494 segitiga, 4096 tanpa kompresi, strip merah di tim lawan, kartu benar", "jejak": {"model": "6743933751", "potret": "e2f41adcf3", "tekstur": "5003f3e30c"}, "tanggal": "2026-12-30"}, "tembakan": {"bukti": "sasarannya lebih dekat dari jarak minimum 30 m; diganti uji_roket.lua, 14 dari 14 lolos", "lewati": true, "tanggal": "2026-12-30"}, "tempur": {"bukti": "2 salvo 12 roket, jeda 0,2 dtk, 20 dtk antar salvo, api di belakang kotak, suara terdengar 24 kali", "jejak": {"rig": "ed984c5f88", "skrip": "a25a912edd", "suara": "b3502c4c68"}, "tanggal": "2026-12-30"}} -->
