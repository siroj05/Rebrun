# Kekurangan aset

Dicatat 2026-12-24. Keputusan user: kekurangan tiap aset cukup dicatat di sini, dan baru dibenahi kalau user memintanya. Kalau satu hal sudah dibenahi, hapus barisnya. Aset baru menambahkan bagiannya sendiri waktu masuk game.

Kekurangan efek tempur ada di [efek.md](efek.md), bagian "Kekurangan yang ditunda".

## Semua aset F2 baru

- **Normal map dan height map belum ada.** Baut dan garis panel kecil cuma dilukis di tekstur warna, jadi dari dekat tidak menangkap cahaya. Perbaikannya dua langkah: bake petanya, lalu tambahkan pembacanya di shader unit (`Faction2/V3Material`), karena shader itu juga belum memakainya.
- **Camo belum seragam.** 138 dan 139 hampir tanpa tambalan bersudut (139 memakai pita lebar dan panel putih), 140 dan 73 samar, sedangkan 141, 155, 01, 370, dan lima bangunan jelas. User pernah meminta camo 139 jangan diubah.
- **Strip tim** tidak ada di potret menu, dan dari kamera terjauh tinggal titik warna.
- Unit dan bangunan F2 lainnya masih memakai model dan camo lama.

## Kendaraan dan robot

"Menumpuk" berarti dua permukaan yang menghadap ke arah sama dan berjarak kurang dari 1,2 mm, jadi bisa berkedip. Diukur dari model yang dipakai game. Belum dicek apakah kedipnya kelihatan waktu main.

Robot yang jalannya memakai klip Blender tidak meninggalkan jejak kaki di tanah. Kendaraan meninggalkan bekas track atau ban.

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

**Elite Squad** (`robot_elit_t2_f2`)
- Punggung dan sisi yang tidak kelihatan di gambarnya rancangan sendiri. Tulisan di dadanya "F2 ELITE", bukan tulisan di gambar.
- Warnanya biru abu seperti gambarnya, jadi beda dari unit Fraksi 2 lain yang hijau.
- Tangan capitnya cuma ikut bergerak, tidak memegang atau mengambil apa pun.
- Waktu lari, telapak yang menapak masih bergeser ±26 cm per detik. Regu lain 23-38 cm per detik, karena tiap prajurit jalannya longgar.
- Dua prajurit bisa berpapasan sedekat 1,3 m, padahal badannya selebar 1,45 m, jadi bahunya bisa bersinggungan sebentar.
- Lawan unit tingkat 1 berbiaya sama menang rata-rata 77 % dari 880 duel, tapi kalah telak dari Medium Tank dan Heavy Assault Robot (0 %). Senapannya cuma 0,4 kali ke kendaraan ringan dan 0,25 kali ke yang berat, seperti senapan regu lain.
- AI jarang membuatnya: tiga tim AI cuma membuat satu regu dalam 24 menit.
- Pembuat gambar acuannya belum ada di layar Credits, menunggu namanya dari user.

**Heavy Tank "400"** (`heavy_tank_f2`)
- Sisi kanan, belakang, dan separuh atapnya rancangan sendiri, karena gambarnya cuma memperlihatkan depan, sisi kiri, dan sebagian atap. Kereta baterai dan selangnya tidak dibuat atas permintaan user, jadi colokan di belakang kiri ditutup.
- Tidak punya senapan mesin. Tembakannya cuma satu tiap 5 detik, jadi dia kalah dari regu bazooka dan regu penembak jitu berbiaya sama (menang 0 % dan 4 % dari 80 duel). Tank lama sama lemahnya (1 % dan 5 %).
- Ujung larasnya 6,7 m di depan titik tengahnya, jadi bisa masuk ke bangunan atau unit yang menempel di depannya.
- Larasnya setinggi 4,8 m dan tidak bisa menunduk lebih dari 12°. Musuh yang dekat (tank di bawah ±11 m, prajurit di bawah ±18 m) ditembak dari pangkal laras, jadi garisnya miring dari arah laras: 3° di jarak 14 m, 11° kalau musuhnya menempel. Di jarak itu pelurunya juga cepat masuk tanah, jadi cuma menembus satu atau dua kendaraan kecil.
- Sambil jalan dia cuma menembak kalau musuhnya kebetulan lurus di depan, karena yang membidik adalah badannya.
- Pelurunya lewat di antara teman dan pohon tanpa meninggalkan bekas. Yang ditembus hanya musuh.
- AI memakainya seperti tank biasa. Dia tidak mencari posisi yang musuhnya sedang berjajar.
- Pembuat gambar acuannya belum ada di layar Credits, menunggu namanya dari user.

**Rocket Artillery "257"** (`artileri_roket_t2_f2`)
- Sisi kiri, belakang, dan atap kotaknya rancangan sendiri, karena gambarnya cuma memperlihatkan depan dan satu sisi. Robot kecil, gerobak roket, dan roket lepasnya tidak dibuat atas permintaan user; roket yang terbang memakai bentuk roket di gambar itu.
- Dua pintu belakang bertuliskan BACKBLAST tetap tertutup, padahal api dan asapnya keluar di sana.
- Roketnya menyebar ke titik jatuh yang acak, jadi tiap roket keluar sampai ±10° di samping arah tabungnya (rata-rata 4,5°). Dari dekat kelihatan, dari kamera RTS tidak.
- Kotak yang terangkat menjulur 5 m ke belakang meja putarnya. Dua truk yang parkir berdempetan bisa saling tembus waktu kotaknya memutar.
- Kotak tembaknya sebesar truk yang tertutup. Kotak yang sedang terangkat (sampai 9,3 m) tidak menambah sasaran.
- Tabung kosong terisi lagi begitu saja: tutupnya maju dari dalam tabung, tidak ada yang mengisinya.
- Salvo yang diputus perintah lain menyisakan roketnya di tabung, tapi isi ulangnya tetap 20 detik penuh.
- Kalau salvonya dilihat dari dekat, tengah asapnya di belakang kotak sempat gelap, karena rekaman ledakannya memang gelap di pangkal api.
- Pembuat gambar acuannya belum ada di layar Credits, menunggu namanya dari user.

**Riot Robot "370"** (`robot_riot_f2`)
- Dua laser dada dan rak roket masih hiasan. Titiknya sudah ada di model, tinggal senjata dan efeknya.
- Kakinya sedikit lebih pendek dari gambar, karena dulu dibatasi pintu pabrik lama 3,65 m. Bukaan Barracks baru 5,15 m, jadi sekarang bisa dipanjangkan.
- Punggung dan jendela peluru di senapan rancangan sendiri.
- Paha sedikit menembus bagian dalam sendi panggul. Tertutup dari luar.
- Pembuat gambar acuannya belum ada di layar Credits, menunggu namanya dari user.
- 12 pelurunya keluar dalam 0,4 detik (30 per detik), di demo 15 per detik. Daya rusaknya sama. Sebabnya `burstrate` .066 dibulatkan engine jadi 1 frame; obatnya .07.

**Anti-Swarm Robot "228"** (`robot_anti_swarm_f2`)
- Badannya 3,6 m, 1,6 kali tinggi prajurit. Di gambar kira-kira 2 kali. Dikecilkan supaya tidak lebih tinggi dari Riot Robot.
- Senapannya sedikit lebih pendek dari gambar, supaya tangan kirinya sampai ke pegangan.
- Atap, belakang, dan sisi kiri rancangan sendiri, karena gambarnya cuma memperlihatkan depan dan sisi kanan.
- Moncongnya 4,1 m di depan badan, jadi bisa masuk ke tembok atau unit yang menempel di depannya. Musuh di bawah 5,5 m ditembak dari titik di dalam badan.
- Waktu menembak ke bawah sambil badan menyerong, senapannya bisa menggores paha sampai 5 cm. Jarang terjadi, dan tidak kelihatan dari kamera RTS.
- Waktu diam di game badannya benar-benar diam. Di demo Blender dia bernapas dan menengok pelan.
- Suara MG34-nya rakitan dari letusan senapan mesin asli lain di laju MG34. Rekaman MG34 asli yang lisensinya jelas belum ada.

**Heavy Robot "064"** (`robot_penyerbu_f2`)
- Sisi kiri, belakang, dan atapnya rancangan sendiri, karena gambarnya cuma memperlihatkan depan dan sisi kanan.
- Kaki dan peluncur tingginya lebih pendek daripada di gambar, supaya muat lewat pintu Barracks.
- Moncong roket di dalam tabungnya dilukis, jadi tetap kelihatan sesudah roketnya ditembakkan.
- Empat tabung belakang menunjuk ke atas. Roketnya naik sampai ±8 m dulu, jadi baru dipakai ke musuh yang jaraknya 14 m ke atas. Di bawah 8 m tidak ada roket yang ditembakkan.
- Musuh yang lebih dekat dari 4,5 m ditembak dari titik di siku, karena ujung larasnya sudah melewati musuhnya.
- Shotgun-nya tidak dipompa atau diisi ulang, cuma menghentak.
- Kira-kira satu dari 70 roketnya tidak keluar: mesin memperbarui perintah serangnya tiap 5,5 detik, dan roket yang jatuh temponya persis saat itu dilewati.
- Waktu diam di game badannya benar-benar diam. Di demo Blender dia bernapas dan menengok pelan.

**Anti-Armour Mech "140"** (`robot_anti_armor_t2_f2`)
- Sisi kiri, belakang, dan atapnya rancangan sendiri, karena gambarnya cuma memperlihatkan depan dan sisi kanan.
- Waktu menembak sambil jalan, badannya bisa menembus pelat paha sampai 7,7 cm di beberapa langkah. Tidak kelihatan dari kamera RTS.
- Lawan regu kadang cuma 3 atau 4 dari 8 roketnya yang keluar per salvo: titik yang dibidik pindah prajurit tiap 10 frame, dan badannya belum sempat mengejar.
- Jarak tembaknya 60 m, tapi pandangannya cuma 35 m sejak 2026-12-30 (dulu 46 m). Jarak penuhnya baru terpakai kalau ada unit lain yang melihat musuhnya. Sendirian lawan Heavy Tank dia sekarang selalu kalah (dulu menang 80 %).
- Tabung kosong terisi lagi begitu saja: tutupnya maju dari dalam tabung, tidak ada yang mengisinya.
- Delapan roket yang jatuh di satu titik tanah menumpuk jadi bola api oranye ±1 detik. Di badan tank tidak begitu.
- Waktu diam di game badannya benar-benar diam. Di demo Blender dia bernapas pelan.

**Machine Gun Team "63"** (`robot_mg_f2`)
- Sisi kiri, belakang, dan bawah senapannya rancangan sendiri, karena gambarnya cuma memperlihatkan depan kanan. Cara membawanya juga: di gambar senapannya sudah terpasang.
- Ketiga prajurit memakai cat yang sama dengan regu infanteri, jadi nomornya sama-sama 06. Di gambar nomornya beda-beda.
- Waktu regu berputar mengelilingi senapan, kotak pelurunya ikut bergeser sendiri di tanah.
- Waktu memasang dan membongkar, lengan dan kaki sempat saling tembus sampai ±5 cm.
- Waktu memasang, lengan orang ketiga lewat jalur yang beda dari film demo (senapannya paling jauh 44 cm di satu saat, sabuk pelurunya 15 cm). Geraknya tetap mulus. Pose lainnya sama dengan demo sampai beberapa milimeter.
- Di tikungan tajam telapaknya bergeser 12-15 cm per detik. Jalan lurus 2-3 cm per detik.
- Orang ketiga tidak menembak selama memasok peluru, padahal dia masih memegang senapan.
- Pose orang terakhir yang membawa senapan sendirian belum diuji tembus badan.
- Lemah dari samping dan belakang, dan hampir tidak berguna sambil jalan. Itu disengaja, tapi AI belum memakainya dengan pintar: dia dikirim bareng pasukan lain, bukan dipasang menjaga jalur.
- Pelurunya belum membuat musuh tiarap atau melambat seperti di Company of Heroes.

**Rail Skirmisher "62"** (`robot_skirmisher_f2`)
- Sisi kiri, belakang, atap, dan pangkal senapannya rancangan sendiri, karena gambarnya cuma memperlihatkan depan dan sisi kanan.
- Moncongnya 2,8 m di depan titik tengahnya. Musuh di bawah ±5 m kena tepat di moncong, dan di jarak 7 m garisnya bisa melenceng 9° dari arah laras. Di jarak tembak biasa lurus.
- Waktu menembak, dari dekat badannya jadi jingga sekejap karena kena cahaya kilatnya sendiri.
- Garis tembaknya menembus teman dan pohon tanpa meninggalkan bekas. Peluru semua unit lain juga begitu.
- Waktu diam di game badannya benar-benar diam. Di demo Blender dia bernapas pelan.
- Badannya jauh lebih besar dari penembak jitu lama, jadi lebih gampang kena. Railgun-nya selalu tepat, jadi dengan darah yang sama (140) kekuatannya setara: menang 50 % dari 400 duel berbiaya sama, unit lama 54 %. Lawan infanteri lebih kuat, lawan Scout Car dan tank ringan sedikit lebih lemah.
- Berkas penembak jitu lama masih ada dan tidak dipakai lagi: `Tools/recoil_sniper.lua`, `Tools/recoil_units/infanteri_sniper_f2`, `SoloInfantryMotion.cs`, dan model Unity `infanteri-sniper-f2*` serta `robot-skirmisher-f2-bangkai*`.

**Raider Car "28"** (`raider_f2`)
- Tutup jendelanya ±20 % lebih tinggi dan roda belakangnya sedikit lebih kecil dari gambar acuan.
- Atap, belakang, dan kotak peluru di bawah senapan rancangan sendiri, karena gambarnya cuma memperlihatkan depan dan satu sisi.
- 12 segitiga menumpuk, 0,003 m²: jendela depan dan penutupnya.
- Tiap senapan cuma menjaga sisinya. Waktu lewat di samping musuh hanya satu yang menembak, jadi damage sambil jalannya di bawah raider lama (14,8 lawan 19,0 per detik). Musuh tepat di depan di bawah 7 m juga cuma kena satu senapan.
- Di bawah 11 m, pelurunya bisa keluar sampai 6° dari arah larasnya.
- Lajunya 6 m/s seperti raider lama, kalah dari Light Tank Fraksi 2 (8,4 m/s), padahal perannya raider cepat.
- Dilihat dekat, sisi badannya menguning sesaat waktu menembak, karena cahaya moncongnya menempel ke cat.
- Pembuat gambar acuannya belum ada di layar Credits, menunggu namanya dari user.

**Infantry Squad** (`robot_infanteri_f2`)
- Keenam prajurit memakai tekstur yang sama, jadi semuanya bernomor 06.
- Tidak ada gerak kaget waktu kena tembak dan tidak ada gerak jatuh: user memilih percikan api dan ledakan (2026-12-25).
- Potongan yang terlempar bisa menembus prajurit di sebelahnya.
- Waktu keluar Barracks regunya masih rapat: bahu mereka bersinggungan selama ±2 detik.
- 3 segitiga menumpuk, 0,006 m²: tangan kiri di senapan.
- Bukan soal model: satu lawan satu regu ini seimbang dengan Infantry Squad Fraksi 1 sejak jarak tembaknya 25 m (menang 45, kalah 45 dari 96 duel; waktu masih 20 m menang 4 dari 48). Tiga regu lawan tiga regu masih kalah (menang 7 dari 40; waktu 20 m tidak pernah menang). Damage 4,6 menyeimbangkan yang tiga lawan tiga, tapi satu lawan satunya jadi menang 37 lawan 9.

**Anti-Armour Squad** (`robot_roket_f2`)
- Kedua prajurit bazooka memakai tekstur yang sama, jadi sama-sama bernomor 09.
- Waktu lari, lengan bawah kirinya masuk ±3 cm ke pelindung bahu.
- Kuda-kudanya kurang jongkok dan rangka belakang peluncurnya sedikit lebih rendah dari gambar acuan.
- Bazookanya hanya menembak sambil berdiri. Kalau disuruh jalan di tengah isi ulang, roketnya tetap terisi tanpa gerak tangan.
- Waktu keluar Barracks regunya rapat: ±2 detik peluncurnya masuk ke badan teman di sebelahnya.
- Asap semburannya tebal. Kalau dua prajurit bazooka menembak bergantian, dari dekat badan mereka sempat tertutup ±1 detik.
- Dari dekat, badan prajurit SMG-nya menguning waktu menembak karena kena cahaya larasnya sendiri. Infantry Squad Fraksi 2 sama.
- Bukan soal model: lawan Anti-Armour Squad Fraksi 1 regu ini seimbang (menang 43, kalah 40 dari 84 duel). Lawan Infantry Squad Fraksi 1 kalah (menang 8 dari 80), seperti seharusnya.

## Tembakan dan kotak tembak (semua unit)

Bukan soal model. Ditemukan 2026-12-25 waktu bidikan roket regu dibenahi.

- Kotak tembak tiap prajurit berdiri 0,5 m ke samping dan 0,5 m ke belakang dari prajurit yang digambar. Roket sudah dibidik ke tengah kotaknya, tapi senapan regu masih dibidik ke gambarnya, jadi sebagian peluru yang tepat menembus badan tanpa kena. Kalau diluruskan, baku tembak antar-infanteri 13 sampai 36 % lebih singkat dan infanteri Fraksi 1 lebih sering menang (tiga regu lawan tiga regu: 29 dari 32, sekarang 23), jadi angka infanteri harus disetel ulang.
- Kotak tembak hampir semua kendaraan dan robot terangkat setengah tinggi modelnya (Medium Tank Fraksi 1: 2,1 sampai 5,6 m, modelnya 0 sampai 4,3 m). Titik bidiknya ada di tepi bawah kotak, jadi sebagian peluru lewat di bawahnya. Roket regu sudah menghindarinya, senjata lain belum.
- Ledakan musuh di tengah regu selalu memberi kerusakan penuh ke prajurit terdekat, walaupun dia di luar jangkauan ledakannya.
- Riot Robot Fraksi 2 kena di bagian badannya, bukan di kotak tembaknya, karena datanya disalin dari regu.
- Titik yang dibidik di sebuah regu pindah ke prajurit lain tiap 10 frame, 2 sampai 10 m jauhnya. Badan atau turet penembaknya ikut berayun (robot berat Fraksi 1 dan 2 sama-sama ±11° per detik), dan peluru rentetan unit Fraksi 2 yang jatuh temponya waktu laras masih mengejar ditahan. Diukur di Heavy Robot 2026-12-26: ±seperempat peluru MG-nya tidak keluar waktu menembak regu, lawan tank tidak ada yang hilang.
- Roket Assault Walker Fraksi 2 (model lama) melukai penembaknya sendiri, 42 per roket, kalau musuhnya menempel di badannya. Ditemukan 2026-12-26 waktu Anti-Armour Mech diuji. Di mech itu sudah dicegah (`noSelfDamage`), di Assault Walker belum.
- Semua unit tempur pemain mulai dengan sikap Hold, karena skrip AI dari game dasar memberikannya ke setiap tim. Unit yang punya roket pasif tetap maju sendiri, jadi tulisan "Hold" di tombolnya tidak berlaku buat mereka.

## Bangunan

**HQ, Barracks, Vehicle Factory, dan versi T2-nya**
- Dari dekat sekali teksturnya lebih lembut dari unit: 76 sampai 105 texel per meter, sedangkan unit 167 ke atas. Satu tekstur 4096 harus menutup bangunan 15 sampai 17 m. Vehicle Factory T2 paling lembut, ±66, karena bangunannya 22 × 26 m.
- Gerbang, pintu, belahan, dan lift bergerak tanpa bunyi. Yang terdengar cuma bunyi produksi.
- Waktu runtuh, puingnya potongan beton abu-abu, padahal bangunannya logam hijau.

**HQ** (`inti_komando_f2`)
- Engineer sampai di luar sekitar 1 detik lebih lama dari HQ lama, karena dibuat di dalam garasi.

**Barracks** (`pabrik_robot_f2`)
- Prajurit regu baru digambar setelah selesai dibuat. Selama produksi ruangannya kosong dan lasernya menyorot lantai. Pabrik regu Fraksi 1 juga begitu.
- Unit sampai di luar 0,1 sampai 0,6 detik lebih lama dari pabrik lama.

**Vehicle Factory** (`pabrik_kendaraan_f2`)
- Waktu terbuka, peluru dari depan meledak di mulut celah, bukan di kendaraan di dalamnya. Penyebabnya kotak tembak bangunan cuma satu kotak. Pabrik lama juga begitu.
- Kendaraan berikutnya mulai dicetak begitu tempatnya kosong, jadi hologram laras panjang (141 dan 139) sempat menembus kendaraan yang sedang keluar.

**Barracks T2** (`pabrik_t2_robot_f2`)
- Selama robotnya dibuat, pintunya tertutup (disengaja, permintaan user 2026-12-26). Dari luar tandanya cuma kipas yang berputar, lampu sorot yang menyapu, dan bunyi produksi.
- Dibantu engineer sebanyak apa pun, robotnya keluar paling cepat tiap ±12 detik, karena pintu dan liftnya butuh waktu.
- Kalau jalan di depannya tersumbat, robot yang baru jadi berdiri di lubangnya dan liftnya tetap di atas, jadi yang berikutnya menunggu.
- Porosnya cukup untuk robot sepanjang ±6 m. Robot berlaras sepanjang Sniper Mech F1 (7,7 m) akan menembus dinding poros. Sekarang yang dibuat di sini cuma Assault Walker, dan itu muat.
- Kotak tembaknya cuma pelat setinggi 1,3 m. Peluru yang mengarah ke unit di belakangnya lewat menembus lampu sorotnya.
- Tanah yang berlubang cuma ada di peta buatan editor (sekarang memang cuma itu yang ada di menu). Di peta lama, tanahnya akan menutup lubangnya.

**Vehicle Factory T2** (`pabrik_t2_kendaraan_f2`)
- Selama kendaraannya dibuat, pintunya tertutup dan tidak ada bagian luar yang bergerak (Barracks T2 punya kipas dan lampu sorot). Tandanya cuma bunyi produksi.
- Kerjanya 10 persen lebih cepat untuk mengganti waktu pintu dan lift. Heavy Tank dan Rocket Artillery tetap 45 detik, tapi Main Battle Tank jadi 54 detik (dulu 55).
- Dibantu 20 engineer, kendaraannya keluar tiap ±10 sampai 15 detik. Lebih cepat dari itu tidak bisa, karena pintu dan liftnya butuh waktu.
- Kalau jalan di depannya tersumbat, kendaraan yang baru jadi berdiri di lubangnya dan liftnya tetap di atas, jadi yang berikutnya menunggu.
- Kotak tembaknya cuma pelat setinggi 1,3 m. Peluru yang mengarah ke unit di belakangnya lewat menembus ruang kendali dan menara udaranya.
- Tiga kendaraan yang dibuat di sini masih model lama, jadi warnanya abu-abu dan tidak seragam dengan pabriknya.
- Tanah yang berlubang cuma ada di peta buatan editor, sama seperti Barracks T2.

## Fraksi 1

**Gatling Walker dan Sniper Mech**
- Mesh kaki kiri dan kanannya tertukar sisi. Hampir tidak kelihatan karena bentuknya nyaris simetris.
- 16 peluru Gatling Walker keluar dalam 0,5 detik, padahal dirancang ±1 detik. Daya rusaknya sama. Sebabnya sama dengan Riot Robot Fraksi 2.
- Sinar Sniper Mech melemah menurut jarak: dari 450 di dekatnya tinggal kira-kira separuh di jarak tembak terjauh. Belum jelas apakah ini disengaja. Obatnya satu baris data (`minintensity`).

## Peta

**Cinder Reach** (dibangun ulang 2026-12-29)
- Rumah, reruntuhan, dan bangkai menahan peluru dan pandangan (2026-12-30), tapi tidak bisa hancur, dan prajurit tidak bisa berlindung atau masuk ke dalamnya.
- Tembok kebun, pagar, karung pasir, dan pohon satuan tidak menahan peluru. Hutan lebat cuma menutupi pandangan.
- Pagar kayu, semak, dan puing kecil tidak menghalangi. Unit berjalan menembusnya tanpa merobohkannya.
- Kawah baru dan bekas roda cuma gambar. Kawah lama juga tidak membuat unit terguncang.
- Api dan asap di 12 bangkai dan reruntuhan menyala terus sepanjang permainan dan tidak bersuara.
- Dari kamera terjauh, pinggir hutan terbaca seperti gumpalan karena pohonnya memakai model paling ringan.
