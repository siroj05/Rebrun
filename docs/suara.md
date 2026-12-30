# Suara tempur dan suasana

Gaya acuan: film perang dan RTS regu (dentum pendek yang tegas, ekor rendah yang meluruh, medan perang di kejauhan). Tidak ada berkas dari Company of Heroes, BAR, atau game lain. Semua dibuat ulang dari rekaman bebas. Musik belum ada.

## Alur

| Bagian | Isi |
|---|---|
| `Tools/suara/resep_*.py` | Resep tiap klip: rekaman apa, dilapis bagaimana |
| `Tools/suara/campuran.py` | Keras, jarak, jumlah serentak, dan senjata/unit/peta mana memakai suara apa |
| `Tools/suara/bangun_suara.py` | Membuat klip ke `Assets/Resources/Audio/` dan `bank.json` |
| `Assets/Scripts/SoundBank.cs` | Membaca `bank.json` |
| `Assets/Scripts/BattleAudio.cs` | Pencampur: 58 suara, jarak dari titik kamera, loop, suasana |
| `Assets/Scripts/Faction2MatchSound.cs` | Kejadian game → suara |
| `Assets/Scripts/GameAudio.cs` | Pendengar tunggal, pembatas puncak, bunyi antarmuka |
| `Assets/Editor/AudioImport.cs` | Aturan impor (ADPCM, PCM untuk loop, streaming untuk suasana) |

Klip `.wav` tidak masuk git, sama seperti aset gambar. `bank.json` dan resepnya masuk.

## Mengubah suara

- **Terlalu keras, pelan, atau jangkauannya salah:** ubah angkanya di `campuran.py`, lalu jalankan `bangun_suara.py --bank`. Selesai kurang dari satu detik.
- **Bunyinya kurang pas:** ubah resepnya, lalu bangun satu berkas resep:

```bash
"../sound-bahan/_alat/venv/Scripts/python.exe" -I Tools/suara/bangun_suara.py "D:/code/GAME DEV/sound-bahan" --modul=resep_ledakan
```

- **Unit atau senjata baru:** tambahkan barisnya di `SENJATA` dan `UNIT`. Kalau lupa, game memilih suara dari ukuran dan daya rusaknya, lalu mencatatnya di `BattleAudio.Missing`.

Membangun semuanya butuh sekitar 1,5 menit dengan 7 proses.

## Cara kerja di game

- Tiap suara punya versi dekat dan versi jauh. Versi jauh dipakai setelah sepertiga jangkauannya. Meriam dan ledakan jauh memakai rekaman yang memang direkam dari jauh.
- Volume mengikuti jarak dari titik yang dilihat kamera dan tinggi zoom. Saat zoom jauh, senjata ringan hilang dan yang tersisa meriam, ledakan, serta angin.
- Senjata otomatis memutar satu loop selama pelurunya masih keluar, lalu ditutup ekornya.
- Meriam dan ledakan dari dalam kabut perang tetap terdengar samar. Suara lain dari kabut tidak diputar, jadi posisi musuh tidak bocor.
- Pertempuran di luar jangkauan dengar menaikkan `gemuruh_perang`.
- Peluru artileri dan roket berat bersiul sekitar satu detik sebelum jatuh.
- Paling banyak 4 mesin, 3 bangunan, dan 2 pengelas berbunyi bersamaan, yaitu yang paling dekat dengan titik kamera.

## Keputusan user (2026-12-22)

- **Mesin sangat pelan dan bersih.** Hanya dengung rendahnya yang dipakai. Tidak ada decit rantai, desis pita, atau raungan. Kerasnya diatur di `LOOP` (`mesin_*`).
- **Tidak ada suara langkah**, baik robot maupun regu. Regu berjalan tanpa suara.
- **Ledakan hanya ledakannya.** Satu letupan yang langsung meluruh. Tidak ada serpihan, tanah atau besi jatuh, runtuhan, dentang baja, atau ledakan susulan. Ini berlaku untuk benturan peluru, unit dan bangunan hancur, dan tembakan meriam, termasuk versi jauhnya. Beda tanah, baja, dan bangunan cuma di warna nadanya.
- **Robot anti-kerumunan faksi 2 bersuara MG34, dan hanya tembakannya (2026-12-25).** Tidak ada dengung motor laras, selongsong, atau bunyi besi. Rekaman MG34 asli yang lisensinya jelas tidak ditemukan, jadi klipnya dirakit: letusan dari rentetan senapan mesin asli (USC R12-18, 850 per menit) dipotong satu per satu dan ditaruh di laju MG34, 900 per menit, lalu diberi retak senapan militer (`rangkai` di `resep_senjata.py`). Rekaman MG42 di Freesound jangan dipakai: yang satu dari game, yang satu dari video YouTube orang.
- **Railgun robot skirmisher faksi 2 dibuat dari rekaman railgun asli (2026-12-25, permintaan user: "suara senjatanya khas rail gun").** Tembakannya (`railgun`) satu letusan dari uji tembak Angkatan Laut AS, ditambah cambukan listrik pendek dan pukulan rendah. Sebelum menembak terdengar kapasitornya mengisi daya 0,9 detik (`railgun_isi`): dengung asli yang nadanya naik. Game memutarnya saat celah larasnya mulai membara. Jangan menambah nada yang jatuh di letusannya, karena langsung terdengar seperti pistol laser mainan. Resepnya `resep_rel.py`.
- **Railgun Heavy Tank faksi 2 (`railgun_berat`, 2026-12-27)** memakai rekaman railgun yang sama dengan robot skirmisher, nadanya seperlima lebih rendah dan pukulan rendahnya lebih panjang (`tembak_berat` di `resep_rel.py`). Kapasitornya mengisi 1,5 detik (`railgun_berat_isi`). Klip pertama dan kedua sama persis dengan suara di film demonya. Tiap kendaraan yang ditembus pelurunya berbunyi kena baja, tiap prajurit setengah kerasnya (`SoundPierce`).
- **Senapan mesin regu faksi 2 (`mg_regu`, 2026-12-26): 10 letusan per detik, hanya tembakannya.** Letusannya dari senapan mesin besar asli (USC R12-01, 411 per menit) yang dipotong satu per satu, ditambah gigitan senapan militer yang nadanya diturunkan (`resep_regu_mg.py`). Rentetannya 14 peluru. Tepat di peluru terakhir loopnya berhenti dan ekornya mulai (`LastOfBurst` di `Faction2MatchSound.cs`, `EndAutomatic` di `BattleAudio.cs`), dan ekor itu sudah berisi letusan terakhir. Tanpa itu terdengar satu atau dua tembakan lebih banyak dari kilatnya. Goyangan nadanya juga kecil (kolom ketujuh di `OTOMATIS`), supaya letusannya tidak bergeser dari kilat.
- **Senapan laras kembar regu elite faksi 2 (`senapan_elit`, 2026-12-28): empat orang, masing-masing 5 letusan per detik, hanya tembakannya.** Letusannya dari senapan militer kaliber besar (Mosin, Arisaka, M1917, SKS) yang nadanya diturunkan sedikit, jadi lebih berat dari senapan regu infanteri (`resep_elit.py`). Film demonya memakai letusan yang sama satu per satu.
- **Senapan gentel Heavy Robot faksi 2 (`gentel`, 2026-12-26): satu letusan berat, tanpa bunyi pompa atau selongsong.** Sumbernya rekaman Mossberg, Benelli Nova, dan Winchester Model 12 yang nadanya diturunkan (`resep_gentel.py`). Rekaman dekatnya memantul 95-110 ms sesudah letusan dan terdengar seperti dua tembakan, jadi pantulannya dibuang (`satu_letupan`). Senapan mesinnya memakai `mg_regu`, roketnya `roket_kecil`.
- **Anti-Armour Mech faksi 2 memakai klip yang sudah ada:** `bazooka` untuk tiap roket, `roket` waktu kena. Mengunci sasarannya tidak berbunyi.
- **Burung bersih.** Tiap kicau dicabut dari rekamannya (`kicau` di `olah.py`), jadi di antara kicau benar-benar sunyi. Alas suasana hanya angin rendah.
- Desis diukur dengan `sound-bahan/_alat/cek_derau.py`: loop mesin harus turun minimal 45 dB di atas 1,2 kHz. Penebak suara otomatis tidak bisa dipakai untuk ini, karena loop yang berdesis tetap dianggapnya "mesin tank".
- Bunyi susulan diukur dengan `sound-bahan/_alat/cek_susulan.py`: `letupan baru/klip` harus 0 untuk `kena_*`, `mati_*`, dan `meriam_*`. Yang membuangnya adalah `satu_letupan` di `olah.py`.
- Loop senjata otomatis diukur dengan `sound-bahan/_alat/cek_rentetan.py`: beda keras antara letusan dan celahnya. Rekaman asli 6-13 dB di nada tengah; `mg34` 17 supaya tegas. Di atas 25 terdengar kering seperti mesin jahit.
- Klip sekali putar harus mulai dari nol (awalan halus 1 ms). Pemutarnya membaca sampel pertama lagi di ujung klip, jadi kalau tidak nol ada bunyi "tik". Cek rekaman dari game dengan `sound-bahan/_alat/cek_klik.py`.
- Loop senjata baru: pastikan namanya dikenali `Assets/Editor/AudioImport.cs`, supaya diimpor tanpa kompresi dan sambungannya tidak putus.

## Sumber

| Sumber | Lisensi | Dipakai untuk |
|---|---|---|
| [USC Gold, Red, Sunset Editorial](https://archive.org/details/sound-effect-libraries-red-gold-sunset-editorial) | CC0 1.0 | Meriam, ledakan, siulan peluru, senapan mesin MG34 dan senapan mesin regu, mesin besar, burung |
| [Free Firearm Sound Effects Library](https://archive.org/details/the-free-firearm-sound-effects-library-by-still-north-media) | CC0 1.0 | Senapan, SMG, senapan mesin |
| [FSD50K](https://zenodo.org/records/4060432), klip CC0 saja | CC0 1.0 | Meriam Abrams, howitzer, granat, roket, logam, mesin kecil dan sedang, burung |
| [National Park Service, Rocky Mountain](https://www.nps.gov/romo/learn/photosmultimedia/soundlibrary.htm) | Domain publik | Angin, gagak |
| [Office of Naval Research, DVIDS 144231](https://www.dvidshub.net/video/144231/bae-railgun-distro) | Domain publik (karya pemerintah AS) | Railgun: letusan |
| Freesound [162260](https://freesound.org/s/162260) (qubodup), [410559](https://freesound.org/s/410559) (MichelleGrobler), [396240](https://freesound.org/s/396240) (weaveofkev) | CC0 1.0 | Railgun: letusan kedua, dengung kapasitor, percik listrik |

Rekaman mentah ada di `D:/code/GAME DEV/sound-bahan` (di luar git). Folder `_cache` di dalamnya berisi potongan letupan yang sudah dipisah. Isinya boleh dihapus karena akan dibuat lagi. Jangan memakai bunyi yang gampang dikenali dari film di pustaka USC, misalnya Wilhelm scream, Castle Thunder, dan Star Trek.

## Uji

Tulis `{"stage":"suara","quit":true}` ke `Logs/RtsUiCheck/editor-check-request.json`, lalu buka Unity. Hasil campurannya direkam ke `Logs/RtsUiCheck/suara-*.wav`, dan laporannya menyebut suara yang belum pernah muncul.

| Tahap | Isi |
|---|---|
| `suara1` | Semua unit bersenjata diadu, suasana peta, unit jalan, pangkalan, jeda, bunyi tombol |
| `suara2` | Baku tembak jarak dekat, pengepungan bangunan, semua jenis kematian, bangunan selesai, pabrik produksi, markas jatuh |
| `suara` | Keduanya |
| `ai4v4` | Laga AI penuh; laporannya juga memuat biaya CPU suara (`RTS.Sound` dan `RTS.SoundMix` di baris COST) |
