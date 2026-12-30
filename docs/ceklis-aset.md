# Ceklis memasukkan aset ke game

Dipakai setiap kali unit, regu, atau bangunan baru masuk ke game. Tujuannya dua: tidak ada langkah yang kelewat, dan yang sudah lolos tidak diulang.

## Cara pakai

```
python -X utf8 Tools/ceklis/ceklis.py robot_skirmisher_f2
```

Perintah itu menjalankan semua cek otomatis dan menulis hasilnya ke `docs/ceklis/robot_skirmisher_f2.md`. Cek yang dilihat dengan mata atau di Unity dicentang begini:

```
python -X utf8 Tools/ceklis/ceklis.py robot_skirmisher_f2 ok gerak "selisih 1,9 mm, telapak tidak selip"
```

Centang gugur sendiri kalau berkas yang diperiksanya berubah. Jadi yang perlu diulang selalu kelihatan, dan sisanya dibiarkan.

Cek yang tidak berlaku untuk aset itu dilewati dengan alasannya: `ceklis.py KEY lewati ITEM "alasan"`.

## Aturan

1. Kerjakan urut dari A sampai F. Unity baru dibuka kalau A sampai D sudah lolos.
2. Yang sudah dicentang tidak diulang, termasuk waktu cek terakhir sebelum laporan.
3. Satu putaran Unity menjalankan semua bagian. Kumpulkan dulu semua temuannya, benahi sekaligus, lalu ulang bagian yang gagal saja. Targetnya dua putaran per aset.
4. Model, cat, dan strip tidak disentuh lagi setelah B. Angka tempur tidak disentuh lagi setelah D.
5. Sebelum menulis alat uji baru, lihat dulu `Tools/ceklis` dan tabel cetakan di bawah.
6. Tidak ada tes yang jalan waktu user sedang main (2026-12-26: dua tes duel di belakang membuat permainannya berhenti sampai 12 detik). `sim.py` berhenti sendiri dan mengulang setelah game-nya ditutup, `unity.py` menolak jalan. Render Blender dicek sendiri dulu: `tasklist | grep -i "^experimental\.exe\|^unity\.exe"`.

## Daftar

### A. Siapkan

- [ ] **cadangan** Berkas lama yang akan ditimpa sudah dicadangkan, karena model, tekstur, potret, dan suara tidak ada di GitHub. *(otomatis)*
- [ ] **dasar** Data semua unit sebelum diubah sudah disimpan sebagai pembanding. *(otomatis)*
- [ ] **cetakan** Aset cetakannya sudah dipilih, dan sifat yang beda darinya sudah ditulis: turret, laras yang mundur, jumlah senapan, roda, isi ulang. *(mata)*

### B. Bekukan model

- [ ] **segitiga** Jumlah segitiganya 600 sampai 17.000. *(otomatis)*
- [ ] **strip** Strip warna timnya terbaca dari kamera RTS. *(otomatis)*
- [ ] **muat** Ukurannya muat lewat pintu atau poros lift pabriknya. *(otomatis, khusus kendaraan dan robot)*
- [ ] **final** Render dan film demonya sudah dilihat semua, tidak ada ventilasi berkisi (user 2026-12-29: "ai slop"), dan tidak ada yang mau diubah lagi. *(mata; ulang kalau model atau tekstur berubah)*

### C. Pasang

- [ ] **tekstur** Tekstur di Unity sama persis dengan kemasannya, tanpa kompresi, dan mipmap streaming menyala. *(otomatis)*
- [ ] **kotak** Kotak tembaknya sebatas badan, tidak ikut ke ujung laras. *(otomatis, khusus kendaraan, robot, dan bangunan)*
- [ ] **rig** Bagian yang disebut rig dan skripnya memang ada di model, dan `recoil = false` ditulis kalau larasnya tidak mundur. *(otomatis)*
- [ ] **klip** Klip jalannya cukup rapat, dan klip regu memuat pohon sendinya. *(otomatis, khusus robot dan regu)*
- [ ] **terdaftar** Unitnya terdaftar di `Faction2Match.cs`. *(otomatis)*
- [ ] **nama** Nama unitnya paling panjang 16 huruf, dan nama bangunan muat di panel produksinya. *(otomatis)*
- [ ] **senapan** Senapan regu ada di `SMALL_ARMS`, supaya lemah ke kendaraan. *(otomatis, khusus regu)*
- [ ] **suara** Suara tembakan, mesin, dan hancurnya ada, dan setelan impornya benar. *(otomatis)*
- [ ] **potret** Potret kartunya dibuat dari tekstur yang terakhir. *(otomatis)*
- [ ] **lambang** Lambangnya di lapangan (`docs/ui-lapangan.md`) digambar dari model yang terakhir. *(otomatis)*
- [ ] **kredit** Baris di halaman Credits tidak patah, dan pembuat gambar acuannya tercantum. Layarnya sudah penuh sejak 2026-12-26: tombol Back tinggal 8 piksel dari tepi bawah. Unit berikutnya mengisi baris yang masih pendek, atau kartunya dibuat bisa digulir dulu. *(otomatis)*

### D. Simulasi, tanpa Unity

- [ ] **data** Dari seluruh daftar unit dan senjata, yang berubah cuma yang dimaksud. Tank dan robot baru otomatis melihat 35 m seperti infanteri; scout, raider, dan sniper didaftarkan di `KEEP_SIGHT`. *(simulasi; ulang kalau data berubah)*
- [ ] **keluar** Semua unit keluar dari pabriknya tanpa menyangkut. *(simulasi; ulang kalau model, data, atau skrip berubah)*
- [ ] **lift** Pintunya cuma membuka untuk unit yang sudah jadi, unitnya diserahkan rata tanah, regunya berangkat dari tempatnya berdiri tanpa meloncat, dan pintunya tertutup lagi: diparkiri mobil, dibantu 6 dan 20 engineer, kehabisan besi, dan dibatalkan. *(simulasi, khusus lift; ulang kalau model, data, atau skrip berubah)*
- [ ] **tembakan** Menembak ke segala arah dan jarak, sambil diam dan sambil jalan. *(simulasi, khusus kendaraan, robot, dan regu; ulang kalau data, skrip, atau rig berubah)*
- [ ] **rumah** Tembakannya tidak menembus rumah, dan unitnya memutar sampai garis tembaknya bebas. Senjata yang lintasannya dihitung skrip sendiri harus bertanya ke `ExperimentalSolidRay` (contoh: `recoil_tembus.lua`). *(simulasi, khusus kendaraan, robot, dan regu; ulang kalau data, skrip, atau rig berubah)*
- [ ] **duel** Kekuatannya setara unit lama di harga yang sama, ±80 duel per lawan. *(simulasi, khusus kendaraan, robot, dan regu; ulang kalau data atau skrip berubah)*
- [ ] **ai** Laga AI lawan AI jalan tanpa error, unitnya dibuat, dan pasukan AI tetap sebesar sebelumnya. *(simulasi; ulang kalau data atau skrip berubah)*

### E. Unity, sekali buka untuk semuanya

- [ ] **tampil** Model, warna tim lawan, dan kartu unitnya benar. *(Unity; ulang kalau model, tekstur, atau potret berubah)*
- [ ] **gerak** Gerakannya sama dengan demo Blender, dan kaki atau rodanya tidak selip. Kaki robot waktu membidik dicek di dalam laga (`WalkerAims`), bukan cuma di luar laga. *(Unity; ulang kalau model, rig, atau klip berubah)*
- [ ] **tempur** Tembakan, kilat, benturan, dan suaranya keluar dari tempat yang benar. *(Unity, khusus kendaraan, robot, dan regu; ulang kalau rig, skrip, atau suara berubah)*
- [ ] **mati** Waktu hancur efeknya benar, dan tidak ada model yang tertinggal. *(Unity; ulang kalau model berubah)*
- [ ] **gerbang** Unitnya keluar dari gerbang pabrik tanpa menembus dinding. *(Unity; ulang kalau model berubah)*

### F. Tutup

- [ ] **catatan** Kekurangannya ditulis di `docs/kekurangan-aset.md`. *(otomatis)*
- [ ] **bersih** Tidak ada berkas sementara, data pribadi, atau akhir baris yang berubah. *(otomatis)*
- [ ] **lapor** User sudah dapat laporan: hasil, usulan angka, kekurangan, dan pertanyaan commit. *(mata)*

## Perintah per tahap

| Tahap | Perintah |
|---|---|
| A | `sim.py dasar`, lalu `ceklis.py KEY` (cadangannya dibuat waktu pertama kali dijalankan) |
| C | `ceklis.py KEY` setiap selesai memasang sesuatu, hasilnya keluar dalam beberapa detik. Berkas modelnya di Unity dibuat dari kemasannya dengan `import_faction2.model(GLB, FOLDER_UNITTEXTURES)`: `.bytes` itu bukan salinan .glb, dan yang disalin begitu saja tidak bisa dibuka |
| D | `sim.py semua KEY`, maksimal dua laga sekaligus |
| E | `kompilasi.py` dulu (6 detik, tanpa membuka Unity), lalu `unity.py railf2 barracksf2::KEY`, semua tahap dalam sekali buka. Kalau Credits berubah, tambahkan `mainmenu` |

Semuanya ada di `Tools/ceklis` dan dijalankan dengan `python -X utf8` dari folder `experimental`. Hasilnya tersimpan di `Logs/Ceklis` dan `Logs/RtsUiCheck`. Simulasi lengkapnya ±3 menit. `ceklis.py semua` menjalankan cek otomatis di semua aset F2 yang sudah masuk, dipakai setelah alatnya diubah.

Lawan di `duel` selalu unit tahap awal fraksi sebelah. Hasil versi lamanya disimpan per skrip uji, jadi kalau skripnya berubah versi lamanya diukur ulang sendiri. Senjata yang menembus badan (customparam `tembus`) punya uji tambahan: `sim.py Tools/ceklis/uji_tembus.lua KEY 150`. Peluncur roket yang membidik dengan kotaknya juga: `sim.py Tools/ceklis/uji_roket.lua KEY 150` (arah, jarak, isi salvo, salvo yang diputus, melipat sambil jalan). Uji itu menggantikan `tembakan`, karena sasaran di `tembakan` lebih dekat dari jarak minimumnya. Buat artileri, `rumah` juga menjalankan `uji_lewat_atap.lua`: musuhnya di balik rumah, dan dia harus menembak lewat atap dari tempatnya berdiri. `sim.py Tools/ceklis/uji_lewat_atap.lua semua 80 peta=cinderreach` menguji semua artileri sekaligus (36 detik).

`lift` diberi key pabriknya, bukan key unitnya: `sim.py lift pabrik_t2_kendaraan_f2`.

Unit Tech 2 bisa dibuat 0 atau 1 kali dalam 24 menit cuma karena kebetulan, jadi `ai` tidak bisa menilainya. Pakai `sim.py Tools/ceklis/uji_ai_t2.lua KEY 420 ai`: tiap tim AI langsung diberi pabriknya dan besi yang cukup, lalu dihitung berapa yang dibuat, tembakannya, dan damage-nya. Per unit juga dicatat apa yang dia lakukan selama ada musuh yang terlihat dalam jangkauannya: diam atau jalan, punya sasaran atau tidak, dan sedang menjalankan perintah apa. Unit yang harus berhenti untuk menembak gampang ketahuan di situ.

Unit yang tidak menggantikan unit lama harus didaftarkan sendiri di daftar produksi AI (`riot_robot_ai_patches` di `Tools/prepare_recoil_live.py`). Bobot dasarnya mulai dari 1: dengan 0,4 regu senapan mesin tidak pernah terpilih dalam 12 menit, dengan 1 dibuat 2 regu oleh tiga tim.

## Mengeluarkan unit dari pabrik

1. Cabut namanya dari `buildOptions` pabriknya di `Tools/prepare_recoil_live.py`. AI ikut berhenti memesannya (`bisaDibuat`), dan kartu pabrik di Unity ikut berubah sendiri.
2. Definisi unitnya baru dihapus kalau tidak ada yang menyalinnya. Cari `salin(weapons.rts_NAMA` dan `salin(units.NAMA`.
3. Uji dengan `sim.py data,keluar,ai PABRIK`. Uji juga AI fraksi satunya dengan nama unit fraksi itu; hasilnya harus sama persis dengan sebelumnya.
4. Lihat kartu pabriknya di Unity, misalnya `unity.py barracksf2:pintu:KEY`.

## Menghapus unit dari game

Contoh: Rocket Artillery Robot F2 (2026-12-26).

1. Cari semua pemakainya dengan `git grep`, pakai key (`robot_artileri_f2`) dan nama berkasnya (`robot-artileri-f2`). Yang mudah terlewat: unit lain yang menyalin senjatanya, uji lereng, uji sandbox, teks menu, dan efek yang cuma dipakai unit itu.
2. Cadangkan berkasnya ke `Logs/Ceklis/cadangan`, karena model, tekstur, dan potret tidak ada di GitHub. Berkas sumber di `blender-assets` tidak ikut dihapus.
3. Unit yang menyalin senjatanya diberi nilai yang sama secara langsung. Bandingkan data semua unit sebelum dan sesudahnya: yang hilang harus cuma unit itu, senjatanya, dan kelas geraknya.
4. Cabut dari `Tools/suara/campuran.py`, lalu `bangun_suara.py BAHAN --bank`.
5. Uji dengan `sim.py ai` dan `unity.py sandbox`, ditambah tahap efek kalau kode efeknya ikut dicabut.

## Cetakan

Mulai dari aset yang paling mirip, lalu ubah yang beda saja.

| Jenis | Folder di `blender-assets` | Skrip unit di `Tools` | Tahap Unity |
|---|---|---|---|
| Robot berkaki | `heavy-robot-64` (dua lengan, tiga senjata), `anti-armor-140` (mengunci dulu, delapan roket, lutut ke belakang), `skirmisher-railgun-f2`, `anti-swarm-228` | `recoil_robot_heavy_f2.lua`, `recoil_robot_anti_armor_f2.lua`, `recoil_robot_skirmisher_f2.lua` | `heavyf2`, `mechf2`, `railf2`, `swarmf2` |
| Kendaraan beroda | `raider-28`, `rocket-artillery-257` (kotak roket yang terangkat, memutar, dan membuka pintunya; gerak demonya dibaca dari skrip unitnya) | `recoil_raider_f2.lua`, `recoil_artileri_roket_t2_f2.lua` | `raiderf2`, `roketf2` |
| Kendaraan ber-track tanpa turret | `light-tank-01`, `light-artillery-155`, `heavy-tank-400` (badan berayun di atas track yang diam, railgun yang menembus) | `recoil_destroyer_f2.lua`, `recoil_artileri_f2.lua`, `recoil_heavy_tank_f2.lua` | `lightf2`, `artilleryringanf2`, `tankberatf2` |
| Regu | `regu-infanteri-f2`, `regu-bazooka-f2`, `regu-elit-f2` (prajurit 2,6 m, senapan dua laras yang bergantian, naik lift) | `recoil_regu.lua` | `prajuritf2`, `bazookaf2`, `elitf2` |
| Regu dengan satu senjata bersama | `regu-senapan-mesin-f2` | `recoil_awak.lua` | `mgf2`, `mgregu` |
| Bangunan | `barracks-f2`, `pabrik-kendaraan-f2-baru` | `recoil_barracks_f2.lua` | `barracksf2`, `vehiclef2` |
| Bangunan di dalam tanah, unitnya naik lift | `barracks-t2-f2`, `pabrik-t2-kendaraan-f2-baru` | `recoil_pabrik_lift_f2.lua` (ukuran lubangnya di `HOLES`), `recoil_lift_f2.lua` | `barrackst2`, `vehiclet2` |

## Jebakan waktu menulis tahap Unity

Robot berkaki tidak perlu menulis ulang uji model, pose, jalan, kartu, warna lawan, dan matinya. Isi satu `Walker` (contohnya di awal `MapEditorCheckHeavy.cs`), lalu tulis bagian tembaknya saja. Pose demonya dari `cek/benar.py` di folder asetnya.

Semua ini pernah membuat satu putaran terbuang, padahal unitnya tidak salah.

- Hentikan unitnya dan tunggu dua detik sebelum menaruh musuh. Kalau dia masih berjalan, musuhnya bisa keluar dari jarak pandang.
- Musuh ditaruh di dalam jarak pandang unitnya sendiri, bukan di jarak tembaknya.
- Film berjalan direkam selama permainan hidup (`Suspended = false`). Kalau dibekukan, kakinya ikut diam.
- Tempat yang lapang dan datar di peta `puncakedit`: x −348, z −136.
- Kamera uji jangan ditaruh di dalam atau di belakang bangunan.
- Hapus unit uji dari bagian sebelumnya, supaya tidak ikut menembak di bagian berikutnya.
- Ukuran yang wajib benar harus menulis baris `ERROR` kalau meleset. Baris itu dihitung di `DONE` dan diulang di akhir keluaran `unity.py`. Angka yang cuma dicetak gampang terlewat: `walked 0.0 m` pernah lolos begitu saja.
- Unit pemain diuji dengan sikap bawaannya (Hold). Uji yang menyetel sikapnya sendiri tidak melihat aturan yang mematikan unit itu di game.
- Rentetan utuh dihitung waktu menembak kendaraan. Lawan regu memang bolong, karena titik bidiknya pindah prajurit tiap 10 frame.
