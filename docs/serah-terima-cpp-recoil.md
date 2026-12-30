# Serah terima C++ Recoil (fork engine)

Status per 2026-12-30 (Claude). Source fork engine (WSL `~/recoil`, branch `experimental`) **belum di-commit**.

## Inti

Simulasi headless sekarang memakai **engine Recoil fork** di `../recoil-fork/engine/spring-headless.exe`. Sebagian kerja Lua yang berat dipindah ke C++ di engine itu. Hasil simulasinya **identik** dengan versi Lua: dicek frame demi frame lewat hash posisi regu, posisi unit, dan matriks semua piece.

| Bagian | Dipindah ke C++ | Fungsi Lua baru |
| --- | --- | --- |
| Bridge Unity | `pieces()`, `squadOffsets` | `Spring.ExperimentalUnitPieces`, `ExperimentalSquadOffsets` |
| Gerak prajurit regu | seluruh loop anggota, rintangan, A*, trail, forecast, hitbox `kena_N` | `Spring.ExperimentalSquad*` |
| Arah hadap prajurit | loop `turnTroopers` | `ExperimentalSquadTurn` |
| Animasi track/ban/kaki F1 | badan thread `gerak` di `unit_fraksi1.lua` | `ExperimentalDriveAdd/Step/Reset` |
| Rumah menahan peluru dan pandangan | baru, tidak ada versi Lua-nya | `ExperimentalSolids`, `ExperimentalSolidTop/Ray/Stopped`, `ExperimentalFog` |

Hasil di 4v4 AI (375 unit): simulasi dari x1,0 jadi x1,8. AI (`lawan_skenario.lua`) dan aturan main **tetap Lua**.

## Engine

- Default dipilih otomatis oleh `Tools/test_recoil_paths.py` dan `Assets/Scripts/RecoilMoveSession.cs`, dengan urutan: env `EXPERIMENTAL_RECOIL_ENGINE`, lalu `../recoil-fork/engine/` kalau ada, lalu engine resmi v3.
- Di engine resmi semuanya otomatis balik ke Lua, karena tiap fungsi dicek dulu keberadaannya.
- `../recoil-fork/engine-exp1` … `engine-exp12` adalah build per langkah, untuk perbandingan. Jangan dihapus dulu. `engine` = `engine-exp12` sejak 2026-12-30 malam. Cadangan sebelum artileri menembak lewat atap: `engine-exp11`; sebelum rumah menahan peluru: `engine-exp10`; sebelum aturan jalan: `engine-exp9`.
- C++ regu hanya dipakai kalau `Spring.ExperimentalSquadVersion() == 3` (di `recoil_regu.lua`). Engine yang lebih lama otomatis memakai Lua. Naikkan angkanya di kedua sisi setiap kali aturan gerak berubah.
- Sumber fork: WSL `~/recoil`, branch `experimental`. Salinan file C++ ada di `../recoil-fork/patch/` (`LuaExperimentalSquad.cpp`, `ExperimentalSolids.*`, `LuaExperimentalSolids.*`, `ExperimentalTraffic.inl`, `install_squad.py`, `install_solids.py`, `install_traffic.py`, `strip.sh`).

## Rumah menahan peluru dan pandangan (2026-12-30)

Permintaan user: "Peluru masih menembus rumah. fix ini dan apalagi ya biar musuh gatau ada target kalau visualnya terhalang".
Rumah digambar Unity, jadi engine dulu tidak tahu ada rumah.

1. `Tools/map_solids.py` mengukur model rumah, reruntuhan, bangkai, dan hutan di peta, lalu menulis `mapdata/solids.bin` ke arsip peta (disimpan di `Logs/Pathfinding/solids`, dibuat ulang kalau petanya berubah). Rilis ikut memuatnya.
2. `Tools/recoil_penghalang.lua` menyerahkannya ke engine sebelum unit pertama ada. Di log: `PENGHALANG|on|jumlah byte`.
3. `ExperimentalSolids.cpp` di engine: peluru berhenti di tembok, senjata tidak menembak kalau garisnya terhalang, dan yang ada di balik rumah atau hutan lebat tidak kelihatan. Radar terhalang rumah, tidak terhalang pohon.
4. Unit yang disuruh menyerang terus berjalan sampai garis tembaknya bebas. Kalau dia sudah 4 detik siap menembak di dekat rumah tapi tidak menembak juga, dia maju lagi 2 detik.
5. Artileri menembak melewati atap. Lengkung pelurunya dibuat Lua (`lintasan_meriam.lua`), jauh lebih tinggi dari hitungan engine (13 m, bukan 3 m, di jarak 100 m). Sudutnya diberikan ke engine lewat customparam `solids_lob` (`artillery_arc_fixes` di `prepare_recoil_live.py`). Tanpa itu 33 dari 42 artileri maju sampai 80 m mendekati musuhnya. Kalau `lontar.sudut` diubah, `solids_lob` harus ikut. Ujinya: `Tools/ceklis/uji_lewat_atap.lua`.
6. Yang memakai aturan ini di Lua: `recoil_regu.lua` (tiap prajurit), `recoil_roket_pasif.lua`, `recoil_tembus.lua`, `recoil_unity_faction2.lua` (kabut per 4 m), `recoil_unity_faction2_fx.lua` (kena tembok).

Pasang dan build: `wsl -e bash -lc 'cd ~/recoil && python3 "/mnt/d/code/GAME DEV/recoil-fork/patch/install_solids.py"'`, lalu build seperti di `README-experimental.md`. Docker Desktop harus menyala.
`EXPERIMENTAL_PENGHALANG=0` menjalankan pertandingan tanpa rumah, untuk membandingkan. Ujinya: `Tools/ceklis/uji_penghalang.lua` dan tahap Unity `rumah` (`docs/uji.md`).

## Env untuk A/B

| Env | Efek |
| --- | --- |
| `EXPERIMENTAL_REGU_NATIVE=0` | regu pakai Lua (modoption `regu_native=0`) |
| `EXPERIMENTAL_DRIVE_NATIVE=0` | animasi drive F1 pakai thread Lua (`drive_native=0`) |
| `EXPERIMENTAL_RECOIL_FX=1` | partikel efek Recoil tetap jalan (default dimatikan di headless karena digambar Unity) |
| `EXPERIMENTAL_DIAG_PROFIL=1` | log DIAGSUM / DIAGREGU2 / DIAGPIECE / DIAGCPP / DIAGGAD |
| `EXPERIMENTAL_DIAG_REGU=1` | timer per bagian regu, AI, dan skrip unit (angka jadi kegembungan, khusus analisis) |

## File yang diubah Claude

- `Tools/prepare_recoil_live.py` (CRLF): `native_drive()`, `DRIVE_CONFIG`, `DRIVE_STEP`, efek headless, env di atas, timer diagnostik (`REGU_SECTION_TIMING`, `FORMATION_TIMING`, `LUS_TIMING`, `AI_TIMING`).
- `Tools/recoil_regu.lua`, `Tools/recoil_formation.lua`, `Tools/recoil_unity_faction2.lua`, `Tools/recoil_diag_profil.lua` (CRLF tanpa BOM).
- `Tools/test_recoil_paths.py`, `Tools/package_recoil_release.py`, `Assets/Scripts/RecoilMoveSession.cs`.
- Cadangan sebelum edit: `%TEMP%\backup-regu4\`.

**Untuk GPT:** jangan menimpa file-file ini secara utuh, jangan me-revert, dan jangan commit. Kalau perlu mengubah `prepare_recoil_live.py` (misalnya ukuran peta), edit bagian peta saja. Pertahankan CRLF: jangan pakai `sed -i` atau `Set-Content`, edit lewat Python dalam mode bytes.

## Cara cek identik

1. Jalankan 4v4 spectator AI dua kali dengan engine yang sama: sekali dengan env `..._NATIVE=0` (referensi Lua), sekali tanpa.
2. Bandingkan baris `DIAGREGU2`, `DIAGSUM`, dan `DIAGPIECE` di `Logs/RtsUiCheck/<nama>.log`. Yang boleh beda cuma frame setelah run yang lebih pendek berhenti.
3. Log referensi lama (`regulua3`, `drivelua11`) hanya berlaku untuk **peta sekarang**. Setelah peta diubah, buat referensi baru.

## Setengah jalan

- Sedang memprofil AI `lawan_skenario` (±1,2 s per 900 frame, bagian terbesar setelah regu). Run `ai13` memakai `AI_TIMING`. Belum diputuskan apakah cukup dibenahi di Lua atau perlu C++.
- Sisa regu: optimasi mikro C++ (baca tabel Lua 0,4 s, teks `regu_pos` 0,3 s), perkiraan hemat ±0,5 s.

## Menunggu user

- **GPL (keputusan user: pilihan A).** Rilis memakai engine fork, jadi source fork harus publik. User akan membuat repo GitHub publik kosong. Setelah itu: commit fork memakai email noreply GitHub (**tanya user dulu sebelum commit dan push**), isi `FORK_SOURCE_URL` di `Tools/package_recoil_release.py`, lalu build ulang rilis. Paket rilis menolak dibuat selama URL itu masih kosong. Untuk dimainkan sendiri di PC ini, pakai `package_recoil_release.py lokal` (sejak 2026-12-26): paketnya diberi tanda `LOCAL-BUILD-DO-NOT-SHARE.txt`, dan `Tools/installer.iss` menolak membuat installer dari situ.

## Optimasi Unity saat ramai (2026-12-22)

Tes `ai4v4` (Sundering Pass 2000 m, 4v4, sekitar 620-690 unit, kecepatan 1x, di Editor): kamera jauh 10,7 -> 16,4 fps,
kamera dekat 23 -> 33 fps. Sebelum ini yang berat adalah CPU skrip dan render, bukan GPU.

- `V3Material.shader` punya pass ShadowCaster/DepthOnly sendiri supaya cocok dengan SRP Batcher. Jangan kembalikan ke `UsePass`.
- Warna tim = satu material per tim (`Faction2Match.TeamMaterial`). Jangan pasang MaterialPropertyBlock permanen di unit.
- `SquadTroopers.InView`: pose bagian tubuh dan efek konstruksi dilewati kalau lebih dari 45 m di luar kamera.
- `Faction2Match.RepeatedUnit`: baris UNIT yang sama persis tidak diurai ulang.
- `TrackMarks`: mesh jejak ditulis job Burst.
- Log regu (Unity dan Recoil) mati saat main; `EXPERIMENTAL_REGU_LOG=1` menyalakannya. MapEditorCheck menyalakannya sendiri.
- Tes `ai4v4` sekarang melaporkan baris `COST` (biaya frame per bagian, penanda `RTS.*`).
- `Faction2Match.UpdateCovered` (permintaan user): model yang muat di balik ikonnya disembunyikan (`forceRenderingOff`) saat ikon tampil penuh.
  Diukur di pertempuran yang sama: kamera jauh 17,4 -> 24,2 fps. Sisa draw call di sana (sekitar 15 ribu) bukan dari unit.
- Di ukuran ini Recoil sendiri mencapai 24-28 dari 30 frame per detik.
- Roda, track, kaki, turret di luar layar (atau tertutup ikon) tidak ditempatkan; hitungan jarak, fase langkah, dan tapak kaki tetap jalan.
  Butuh pose unit di luar layar? Panggil `Faction2Match.PoseNow`, jangan `ApplyPoses` saja. Hasil: jauh 22 -> 33 fps, dekat 32 -> 37 fps.

## Batas unit menghitung prajurit (2026-12-22)

Permintaan user: "1 regu itu dihitung jumlah prajuritnya". `Tools/recoil_batas_unit.lua` menggantikan `batas_unit.lua` v3.

- Regu memakai slot sebanyak ukuran penuhnya, unit lain dan bangunan 1. Prajurit yang gugur tetap memegang slot selama regunya hidup.
- Penuh: pabrik menunggu dengan antrean utuh, engineer membatalkan perintah. AI ikut aturan yang sama.
- Slot dipesan sejak pabrik mendapat izin, karena unitnya baru muncul belakangan. Tanpa ini batas 60 sempat tembus 69.
- Tes: `EXPERIMENTAL_MAX_UNITS=60`, lihat baris `DIAGCAP`. Run `cap26`: tidak ada sampel di atas 60.
- Rules param tim `unit_cap_used` = slot terpakai; rules param game `unit_cap` = batasnya. Tampil di HUD kanan atas ("Units 5 / 500", merah kalau penuh), field terakhir pesan `HUD`. Dihitung ulang hanya saat unit dibuat, hilang, atau pindah tim.
- Tes singkat: `EXPERIMENTAL_AI_MINUTES=2` dengan `EXPERIMENTAL_MAX_UNITS=30` di stage `ai4v4` (tanpa ukur fps).

## Belum terpecahkan: Unity beku sesaat

Run `cap26` menit ke-3: satu frame 36 detik, Recoil tetap jalan, tidak ada pesan di log. Mirip kejadian di run `fps19`. Penyebab belum diketahui.

## Simulasi berhenti beberapa detik: konsol tersembunyi (2026-12-26)

Laporan user (.exe): unit dan peluru berhenti 6 sampai 12 detik, sedangkan kamera dan menu tetap jalan.

- **Penyebab:** engine mencetak setiap baris log ke konsol tersembunyinya huruf demi huruf (`fprintf` MinGW ke stdout yang tidak ditampung), dan setiap huruf menunggu giliran program konsol Windows. Kalau prosesor penuh oleh program lain, satu huruf makan ±15 ms. Laporan AI tiap 60 detik panjangnya ±500 huruf per tim, jadi simulasinya berhenti ±7 detik per tim. Waktu itu ada dua tes duel yang jalan di belakang.
- **Bukti:** dua simulasi yang sama berdampingan dengan prosesor penuh. Yang memakai konsol rata-rata 7,2 detik per baris (terlama 21,7), yang konsolnya ditutup 0,0 ms. Memori yang hampir habis bukan penyebabnya.
- **Perbaikan:** `RecoilMoveSession.cs` mengarahkan stdout engine ke pipa lalu menutup ujungnya. `infolog.txt` tetap lengkap. Di Unity dengan prosesor penuh: 73 baris log, rata-rata 3,8 ms, terlama 0,03 detik.
- **Cara membacanya di log:** `[t=…]` maju jauh lebih cepat daripada `[f=…]` dibagi 30, dan selisihnya muncul tepat sesudah baris yang panjang.
- Macet 0,7 detik karena log regu (2026-12-16) penyebabnya sama.

## Artileri menembak lurus / tidak sesuai laras (2026-12-22)

Laporan user: di 4v4 peluru artileri tidak melengkung. Penyebab dan perbaikan ada di `artillery_arc_fixes` (`Tools/prepare_recoil_live.py`):

1. **Teman di garis tembak.** Recoil mengecek teman di jalur datarnya sendiri, bukan di lengkungan. Satu unit teman di garis itu membuat artileri
   tidak menembak, maju ke sasaran, lalu menembak hampir lurus dari dekat. Senjata `lintasan_artileri` sekarang `avoidfriendly = false`
   (peluru memang menembus teman: `collidefriendly = false`).
2. **Sasaran hilang tepat saat menembak.** Peluru ikut jalur datar engine. Sekarang memakai titik bidik terakhir (`GG.LontarTerakhir`).
3. **Laras di lereng.** Sudut laras dan putaran turret sekarang memperhitungkan kemiringan badan. Pod roket T2 juga.

`gamedata/lontar.lua` juga di-include LuaUI (jembatan Unity), di sana `GG` tidak ada.
Tes: stage `arc` di MapEditorCheck (`"map":"sunderingpass"` atau `"puncakedit"`), mencatat puncak dan jalur peluru yang digambar Unity.

## Regu jalan longgar ala Company of Heroes (2026-12-22)

Permintaan user: "polanya jangan rapih banget ketika jalan, offset nya juga dinamis, samain kaya squad di game company of heroes".
Aturannya ada di `Tools/recoil_formation.lua` (bagian "Loose walking"), dipakai bersama oleh jalur Lua dan C++.

- Tiap prajurit punya titik sendiri di sekitar regu (`s.loose[i]`, dalam meter). Titik itu berkeliling pelan ke titik acak baru tiap 1,2-3,9 detik, dan menghindari baris, banjar, serta titik temannya.
- Mulai jalan satu per satu: yang paling depan dulu, sisanya menyusul dalam 0,6 detik. Percepatan dan kecepatan tiap orang sedikit beda.
- Belok tajam (lebih dari 55 derajat): tidak ada yang berputar mengelilingi pusat. Yang kebetulan paling dekat ke arah baru jadi depan, dalam jenis senjata yang sama, jadi Bazooka dan HMG tetap di belakang.
- Berhenti: semua tinggal di tempatnya, kurang lebih satu langkah. Regu berdiri longgar.
- `lined()`: titik baru menghindari garis lurus bertiga dengan jarak rata, karena mata cepat menangkapnya sebagai barisan.
- `FAR`: batas jarak dari pusat regu (5,9 m untuk isi 6, 5,1 m untuk isi 5). Jangan dilonggarkan tanpa cek dua hal: ring seleksi Unity (`SquadTroopers.Footprint`), dan tes kena peluru Recoil yang hanya mencari dalam radius unit ditambah satu frame gerak peluru. Roket lambat bisa melewati prajurit yang berdiri lebih jauh.
- Celah sempit (terhalang di dua sisi dalam 3,7 m): merapat dan memanjang, tapi tidak pernah satu banjar.
- Saat bertempur, langkah pendek untuk masuk jarak tembak tidak mengubah susunan (`s.walked`).
- Angka acak memakai `math.random` versi synced, jadi tetap deterministik.
- Tidak berubah: kecepatan regu, statistik, hitbox, jangkauan, dan ring seleksi. Regu Elite melebar sekitar 15%.
- Unity: klik mengenai badan prajurit dulu, baru kotak regu (`SquadTroopers.Raycast`, `Faction2Match.HitUnit`). Tiap prajurit mulai lari dari langkah yang berbeda. Arah badan dihaluskan selama tidak menembak.
- Unity: di Recoil dua prajurit boleh berpapasan sedekat 1,25 m, padahal bahu prajurit F2 yang baru 1,75 m. Jadi gambarnya saling memberi jalan (`Loosen` di `SquadTroopers.cs`): paling jauh 0,45 m, 35 cm per detik supaya sol sepatunya tidak meluncur. Posisi, jalur, dan hitbox di Recoil tidak berubah. Hanya berlaku untuk model yang lebarnya lebih dari 1,4 m dan berkas klipnya memuat `parents`.
- Unity: regu yang unitnya hilang dari kiriman Recoil belum tentu mati. Musuh yang masuk kabut perang dan regu yang dihapus di sandbox juga hilang. Penentunya event `v2_death` (`departedSquads` di `Faction2Match.cs`): ada event berarti sisanya jatuh atau meledak, tidak ada dalam 12 frame berarti mereka menghilang tanpa bekas (`Leave` di `SquadTroopers.cs`).

Tes headless ada di scratchpad sesi Claude (tidak ikut proyek). Tes tampilan: stage `regujalan` di MapEditorCheck, hasilnya `Logs/RtsUiCheck/jalan-0-diam.png` sampai `jalan-5-tiba.png`.

Hasil ukur:

| | Dulu | Sekarang |
| --- | --- | --- |
| Infantry F1 (isi 6) jalan dalam baris rapi | 38-68% waktu | 3-9% |
| Regu isi 5 jalan dalam dua banjar | 64-100% waktu | 0-6% |
| Hentakan arah mendadak Infantry F1, per prajurit per menit | 12,0 (Sundering Pass), 16,4 (Green Peak) | 0,0 dan 1,1 |
| Tiga orang berdiri lurus berjarak rata, Infantry F1 | 48% | 16% |
| Beban gadget regu, 50 regu jalan terus | sekitar 1,1 ms per frame simulasi | tambah sekitar 4% |

C++ dan Lua identik di aturan final ini (termasuk `lined` dan `FAR`): 602 titik cek di 4v4 AI sepuluh menit, 0 beda, 0 error Lua.
Di Unity: 4v4 AI sampai menit 13,6 waktu game (549 unit, 855 slot kalau prajurit dihitung satu-satu) selesai tanpa error, 31-36 fps. Stage `regujalan`: 21 dari 21 klik ke badan prajurit memilih regunya.

`prepare_recoil_live.py`: file `terrain.sha1` sekarang hanya ditulis kalau berubah. Sebelumnya beberapa sesi yang jalan bersamaan bisa memicu compile ulang peta (5 menit).

## Aturan jalan dan kecepatan regu AI (2026-12-22)

Permintaan user: unit AI "melambat karna ngikutin unit paling lambat", sesama unit "ngadu membentuk / \ sambil jalan", dan "infantry menghindari tank, tidak maksa sampai menggeser tank".

| Bagian | Tempat | Isi |
| --- | --- | --- |
| Aturan jalan | engine, `../recoil-fork/patch/ExperimentalTraffic.inl`, modrule `movement.experimentalTraffic` | jalur sendiri saat berdampingan, bergabung seperti ritsleting, menyalip, mengalah di persimpangan, unit parkir tidak tergeser. Hanya antar-teman. |
| Pasang ke game | `road_rules` di `Tools/prepare_recoil_live.py` | menyalakan modrule, massa infanteri 2, belok sambil jalan sampai 45 derajat |
| Kecepatan regu AI | `Tools/recoil_gerak_regu.lua` (Lua), pengganti `o.kompak` di `gerak_regu.lua` v3 | tiap unit jalan dengan kecepatannya sendiri selama tidak ada ancaman, merapat hanya di dekat musuh |

- **Kenapa dulu lambat.** AI v3 menyamakan kecepatan seluruh regu dengan anggota paling lambat, juga jauh dari musuh. Ditambah satu hal lagi: regu infanteri yang menembak sambil jalan turun ke 2 m/s, dan angka itu dipakai untuk seluruh regu.
- **Unit parkir** hanya bergeser kalau badannya saling menindih, atau kalau kendaraan lain tidak menemukan jalan memutar selama 1,5 detik. Dalam keadaan buntu, infanteri lewat celah dan tidak mendorong.
- **Massa** dulu sama dengan harga besinya: regu 240, tank ringan 120. Sekarang semua infanteri 2. `crushresistance` ditulis terpisah supaya aturan lindas tidak berubah. Ledakan tidak mendorong unit (impuls semua senjata 0), jadi massa kecil tidak membuat prajurit terlempar.
- **Engine lama atau engine resmi:** modrule diabaikan, gadget `recoil_mengalah.lua` tetap jalan. Di engine baru gadget itu mencabut dirinya sendiri (`Spring.ExperimentalTraffic()`).
- `install_traffic.py` memasang kaitannya ke file Recoil. Perubahan di header butuh build penuh (6-9 menit), perubahan di `.inl` saja sekitar 20 detik.
- Aturan jalan dihitung di bagian multi-thread. Yang boleh dibaca dari unit lain hanya nilai yang ditulis di bagian satu thread (`PublishRoad`). Kalau dilanggar, hasil simulasi bisa berbeda antar-komputer.

Hasil ukur 4v4 AI, Sundering Pass, 10 menit waktu game:

| | Dulu | Sekarang |
| --- | --- | --- |
| Kecepatan kendaraan saat menuju tujuan, dari kecepatan maksimalnya | 73% | 92% |
| Robot / infanteri | 91% / 94% | 95% / 96% |
| Kendaraan berdampingan yang moncongnya saling mendekat | 72% | 27% |
| Kendaraan diam yang tergeser teman | 12 kali, total 28,6 m | 5 kali, total 7,1 m, semuanya oleh kendaraan |
| Beban simulasi per frame | 3,14 ms | 3,14 ms |

- Uji parkir (sendiri, di celah sempit, sembilan tank rapat): infanteri dan tank yang lewat menggeser 0,00 m, dulu 2,0-9,2 m. Truk insinyur di tengah tank parkir masih bisa menggeser sekitar 1,3 m.
- AI baru lawan AI lama, 6 laga dua arah: 3 menang, 3 kalah, nilai tentara 68 ribu lawan 69 ribu. Kekuatannya sama.
- C++ dan Lua identik di aturan ini: 608 titik cek di 4v4 sepuluh menit, 0 beda, 0 error Lua. Recoil dengan satu thread dan dengan enam thread juga identik (610 titik cek).
- Di Unity (stage `rombongan`, engine default): dua regu melewati enam tank parkir dalam 13,5 detik, tank bergeser 0,00 m. Rombongan 8 tank tiba dalam 33 detik, di lapangan terbuka maupun lewat celah di antara dua pabrik.
- Sudah dicoba dan tidak dipasang: melepas kunci thread Recoil dari inti CPU (`ThreadPinPolicy`). Empat run 4v4 di Unity, bedanya tidak lebih besar dari variasi antar-run.
