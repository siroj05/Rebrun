# Kekurangan aset

Dicatat 2026-12-24. Keputusan user: kekurangan tiap aset cukup dicatat di sini, dan baru dibenahi kalau user memintanya. Kalau satu hal sudah dibenahi, hapus barisnya. Aset baru menambahkan bagiannya sendiri waktu masuk game.

Kekurangan efek tempur ada di [efek.md](efek.md), bagian "Kekurangan yang ditunda".

## Semua aset F2 baru

- **Normal map dan height map belum ada.** Baut dan garis panel kecil cuma dilukis di tekstur warna, jadi dari dekat tidak menangkap cahaya. Perbaikannya dua langkah: bake petanya, lalu tambahkan pembacanya di shader unit (`Faction2/V3Material`), karena shader itu juga belum memakainya.
- **Camo belum seragam.** 138 dan 139 hampir tanpa tambalan bersudut (139 memakai pita lebar dan panel putih), 140 dan 73 samar, sedangkan 141, 155, 01, 370, dan tiga bangunan jelas. User pernah meminta camo 139 jangan diubah.
- **Strip tim** tidak ada di potret menu, dan dari kamera terjauh tinggal titik warna.
- Unit dan bangunan F2 lainnya masih memakai model dan camo lama.

## Kendaraan dan robot

"Menumpuk" berarti dua permukaan yang menghadap ke arah sama dan berjarak kurang dari 1,2 mm, jadi bisa berkedip. Diukur dari model yang dipakai game. Belum dicek apakah kedipnya kelihatan waktu main.

**Medium Tank "138"** (`medium_tank_f2`)
- 54 segitiga menumpuk, 0,26 m²: piringan radar, badan, dan turret.
- Pengaruh radar jammer ke cara AI menyerang belum pernah diukur.

**Tank Destroyer "139"** (`medium_tank_destroyer_f2`)
- 186 segitiga menumpuk, 1,3 m², terbanyak dari semua aset: sirip track dan bagian depan atap.

**Scout "140"** (`pengintai_f2`)
- 153 segitiga menumpuk, 0,54 m²: hampir semuanya sirip track.
- Nama di game, "Scout Tank", sama dengan scout Fraksi 1.

**Engineer "73"** (`tank_insinyur_f2`)
- 26 segitiga menumpuk, 0,03 m²: badan dan dudukan lengan.
- Video `Konstruksi-73.mp4` masih versi lama, lasernya menghadap belakang. Demo .blend v2 sudah benar.
- Dua lasernya belum diuji khusus waktu memperbaiki unit, baru waktu membangun.

**Medium Artillery "141"** (`medium_artileri_f2`)
- Sisi kiri cerminan sisi kanan, karena tidak kelihatan di foto acuan.
- Track dan roda diambil dari 139, jadi lebih tipis dari miniatur acuannya.
- Cat ausnya lebih halus dari foto, dan celah di balik pipa belakang disederhanakan.
- 8 segitiga menumpuk, 0,08 m²: muka sensor di atap.

**Light Artillery "155"** (`artileri_ringan_f2`)
- Bagian belakang dan sisi kiri rancangan sendiri, karena tidak kelihatan di gambar acuan.
- Lengan meriamnya lebih bersudut dari gambar.
- Strip timnya paling kecil di antara unit F2 baru, karena badannya sempit.
- 41 segitiga menumpuk, 0,09 m²: bagian bawah badan.

**Light Tank "01"** (`tank_ringan_f2`)
- Sisi kanan dan belakang rancangan sendiri. Gambar acuannya cuma punya sketsa kecil untuk sisi itu.

**Riot Robot "370"** (`robot_riot_f2`)
- Dua laser dada dan rak roket masih hiasan. Titiknya sudah ada di model, tinggal senjata dan efeknya.
- Kakinya sedikit lebih pendek dari gambar, karena dulu dibatasi pintu pabrik lama 3,65 m. Bukaan Barracks baru 5,15 m, jadi sekarang bisa dipanjangkan.
- Punggung dan jendela peluru di senapan rancangan sendiri.
- Paha sedikit menembus bagian dalam sendi panggul. Tertutup dari luar.
- Pembuat gambar acuannya belum ada di layar Credits, menunggu namanya dari user.

**Infantry Squad** (`robot_infanteri_f2`)
- Keenam prajurit memakai tekstur yang sama, jadi semuanya bernomor 06.
- Tidak ada gerak kaget waktu kena tembak dan tidak ada gerak jatuh: user memilih percikan api dan ledakan (2026-12-25).
- Potongan yang terlempar bisa menembus prajurit di sebelahnya.
- Waktu keluar Barracks regunya masih rapat: bahu mereka bersinggungan selama ±2 detik.
- 3 segitiga menumpuk, 0,006 m²: tangan kiri di senapan.
- Bukan soal model: satu lawan satu regu ini seimbang dengan Infantry Squad Fraksi 1 sejak jarak tembaknya 25 m (menang 45, kalah 45 dari 96 duel; waktu masih 20 m menang 4 dari 48). Tiga regu lawan tiga regu masih kalah (menang 7 dari 40; waktu 20 m tidak pernah menang). Damage 4,6 menyeimbangkan yang tiga lawan tiga, tapi satu lawan satunya jadi menang 37 lawan 9.

## Bangunan

**HQ, Barracks, dan Vehicle Factory**
- Dari dekat sekali teksturnya lebih lembut dari unit: 76 sampai 105 texel per meter, sedangkan unit 167 ke atas. Satu tekstur 4096 harus menutup bangunan 15 sampai 17 m.
- Gerbang, pintu, dan belahan bergerak tanpa bunyi. Yang terdengar cuma bunyi produksi.
- Waktu runtuh, puingnya potongan beton abu-abu, padahal bangunannya logam hijau.

**HQ** (`inti_komando_f2`)
- Engineer sampai di luar sekitar 1 detik lebih lama dari HQ lama, karena dibuat di dalam garasi.

**Barracks** (`pabrik_robot_f2`)
- Prajurit regu baru digambar setelah selesai dibuat. Selama produksi ruangannya kosong dan lasernya menyorot lantai. Pabrik regu Fraksi 1 juga begitu.
- Unit sampai di luar 0,1 sampai 0,6 detik lebih lama dari pabrik lama.

**Vehicle Factory** (`pabrik_kendaraan_f2`)
- Waktu terbuka, peluru dari depan meledak di mulut celah, bukan di kendaraan di dalamnya. Penyebabnya kotak tembak bangunan cuma satu kotak. Pabrik lama juga begitu.
- Kendaraan berikutnya mulai dicetak begitu tempatnya kosong, jadi hologram laras panjang (141 dan 139) sempat menembus kendaraan yang sedang keluar.

**Pabrik T2 Kendaraan dan Barracks T2**
- Model barunya baru bentuk low-poly, belum dicat. Game masih memakai model lama.

## Fraksi 1

**Gatling Walker dan Sniper Mech**
- Mesh kaki kiri dan kanannya tertukar sisi. Hampir tidak kelihatan karena bentuknya nyaris simetris.
