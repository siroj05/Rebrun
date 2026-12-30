# Uji Galangan Runtuh — Move dan formasi dinamis 20 Riot Tank

**Tanggal:** 6 Desember 2026  
**Lingkungan:** Unity `experimental` dan Recoil 2026.09.03 dari `rts-pc-v3`

## Cerita

Peta Galangan Runtuh dan model Riot Tank Fraksi 2 dari folder Blender `unit-test` dipasang di demo Unity. Dua puluh tank mulai di dua lajur selang-seling dengan posisi awal yang diacak memakai seed tetap, supaya percobaan gerbang terbuka dan tertutup bisa dibandingkan.

Uji rekaman konvoi memeriksa rute, jarak antarbodi, dan respons terhadap pengereman. Tank terdepan sengaja diberi perintah berhenti selama tiga detik, lalu melanjutkan perjalanan. Uji interaktif berikutnya mengirim perintah **Move** lewat klik kanan, lalu mengganti tujuan selagi konvoi masih bergerak.

## Masalah

- Formasi rapat membuat tank belakang berisiko menyundul tank depan, terutama saat antre di gerbang dan saat arah gerak berubah.
- Demo awal hanya memutar rute yang sudah direkam, sehingga pemain belum bisa memilih titik tujuan baru dari Unity.
- Saat 20 tank menerima tujuan bersama, mereka perlu slot masing-masing agar tidak berebut titik yang sama.

## Solusi

- Di mode **Live Move**, Unity meneruskan klik kanan ke Recoil lokal. Penyusun formasi klik kanan dari v3 membagikan tujuan ke slot yang berbeda dan QTPFS menghitung lintasan tiap tank. Slot berjarak 8 m ke samping dan 10 m searah gerak (celah akhir median 2,9 m untuk hull 7,0 × 3,7 m; jarak slot harus di atas 7,58 m, lihat masalah di bawah), dan dorongan separasi Recoil dimatikan khusus mode ini. Sebelumnya slot 16 m dengan separasi 5 m menyisakan celah median 7,3 m. Klik berikutnya mengganti tujuan dan menghitung ulang susunan dari posisi tank saat itu.
- Tank mulai bergerak bergiliran. Pengendali jarak mengurangi laju tank yang menyusul dari belakang. Mendekati posisi akhir, manuver mengandalkan penghindaran bawaan Recoil agar batas laju konvoi tidak menahan tank saat masuk slot.
- Lingkaran teal menandai slot tujuan di Unity. Tombol **Open Gate** dan **Block Gate** menyiapkan kedua kondisi peta. **Inspect Tank** membantu melihat jarak antarunit dari dekat.

| Skenario | Gerbang terbuka | Gerbang tertutup |
| --- | --- | --- |
| Rekaman konvoi dan uji rem | 20/20 melewati area gerbang | 20/20 melewati area gerbang setelah memutar |
| Move langsung, lalu ganti tujuan saat berjalan | 20/20 mencapai slot | 19/20 mencapai slot |

Jarak antarbodi terkecil pada **uji rekaman konvoi** adalah **1,59 m**. Pada uji **Live Move**, tank dihitung mencapai slot jika pusatnya berada dalam **4 m** dari titik tujuan yang ditetapkan untuk tank tersebut.

[Cuplikan perubahan tujuan](../Logs/Pathfinding/recoil-live-redirect.png) · [Cuplikan gerbang tertutup](../Logs/Pathfinding/recoil-live-blocked.png) · [Penyusun formasi v3](../../rts-pc-v3/game/RTSPC.sdd/LuaUI/formasi.lua) · [Skrip uji konvoi](../Tools/test_recoil_paths.py)

## Masalah yang belum terselesaikan

- Tidak ada untuk gerak formasi.
- **Selesai 6 Desember 2026:** satu tank sebelumnya berhenti 4–8 m dari slot saat gerbang tertutup dan tujuan diganti di tengah jalan. Penyebabnya: Recoil menyelesaikan MOVE lebih awal kalau ada tank kawan yang diam dalam jarak dua kali radius tabrakan (2 × 3,79 m = 7,58 m) dari tujuan. Slot samping 7 m berada di bawah batas itu. Tiga retry juga sudah terpakai saat macet di gerbang. Perbaikannya: slot samping dibuat 8 m, dan jatah retry di-reset kalau tank masih bergerak mendekat. Uji tanpa AI lawan, dengan perintah MOVE ke (2500, 1530), lalu ke (2500, 1650) setelah 2,5 detik:
  - Sebelum: 19/20 tank di 5 run, tank tertinggal 4,2–8,2 m.
  - Sesudah: 20/20 tank di 4 run, paling jauh 0,9 m dari slot, semua tiba dalam 69 detik.
  - Di peta terbuka, jarak bodi akhir ke tetangga terdekat: median 2,9 m, minimum 2,2 m.

  [Log uji lama](../Logs/Pathfinding/recoil-live-65292/commands.log) · [Log sesudah perbaikan](../Logs/Pathfinding/recoil-live-63931/infolog.txt)

# Uji Galangan Runtuh — Riot Tank 20 vs 20 melawan Expert AI

**Tanggal:** 6 Desember 2026

## Cerita

Dua puluh Riot Tank pemain mulai di sisi barat. Dua puluh Riot Tank Expert berwarna merah mulai di sisi timur, pada posisi cermin. Kedua kubu memakai model dan statistik Riot Tank Fraksi 2 supaya skenario bisa dipakai mengamati gerak regu. Pemain memilih tank, lalu klik kanan ke arah pertempuran. Tank otomatis menembak saat sasaran dapat dijangkau.

## Masalah

Uji konvoi sebelumnya hanya punya pasukan pemain. Unity juga mengasumsikan semua tank hidup sepanjang sesi, jadi ID dan slot perintah perlu tetap konsisten ketika ada tank hancur.

## Solusi

- Sesi lokal menyalin modul tempur Expert v3 ke folder uji yang terisolasi. Profil Expert memakai gaya tetap `seimbang`. Modul garis depan, ingatan kontak LOS/radar, penggabungan regu, dan formasi tembak berjalan dalam Recoil. QTPFS tetap menangani lintasan.
- Recoil menjalankan meriam dan menghitung kerusakan. Unity menampilkan peluru dari posisi proyektil, HP yang berkurang, serta jumlah tank tersisa. Pilihan dan formasi mengabaikan tank yang sudah hancur.
- Uji otomatis dengan gerbang terbuka dan tertutup menemukan regu AI bergabung dan membentuk garis tembak. Kedua uji menghasilkan korban di kedua sisi. Perintah awal mendapat 20 slot, lalu perintah kedua mendapat 19 slot untuk unit yang masih hidup saat dikirim. [Skrip uji](../Tools/test_recoil_opponent.py) · [Log gerbang terbuka](../Logs/Pathfinding/recoil-live-53627/commands.log) · [Log gerbang tertutup](../Logs/Pathfinding/recoil-live-53634/commands.log)
- Play Mode menampilkan dua pasukan dan menerima perintah formasi dari klik kanan. HUD turun ke 19 vs 19 setelah kontak di gerbang. Tombol **Replay** tetap memuat uji konvoi. [Tampilan 20 vs 20](../Logs/RtsUiCheck/opponent-20v20.png) · [Kontak di gerbang](../Logs/RtsUiCheck/opponent-engagement.png)

## Masalah yang belum terselesaikan

- Skenario ini hanya menguji taktik regu. Belum ada produksi, ekonomi, pembangunan markas, atau unit spesialis.
- Regu bisa bergerombol saat dua kubu masuk bersamaan ke gerbang sempit.
- Pencahayaan dan efek tempur Unity masih pratinjau. Tank yang hancur hilang dari peta dan model render Unity belum mengikuti gerakan turret dari Recoil.

# Uji Galangan Runtuh — Kemiringan sasis di medan tidak rata

**Tanggal:** 6 Desember 2026

## Cerita

Satu Riot Tank dipilih di Play Mode dan diperintah mendaki lereng di sisi barat. Tank kemudian diperintah berbalik dan turun. Kamera **Inspect Tank** mengikuti tank terpilih dan menampilkan elevasi serta sudut sasis.

## Masalah

Posisi tank sebelumnya mengikuti tinggi tanah di satu titik tengah. Sasis tetap datar saat melewati lereng, sehingga roda di depan atau belakang bisa terlihat melayang atau menembus tanah.

## Solusi

Unity mengambil tinggi permukaan di enam kontak roda dan memakai kemiringan depan–belakang serta kiri–kanan untuk menempatkan sasis. Pengambilan tinggi mengikuti diagonal segitiga mesh tanah. Pemain, lawan, dan mode Replay memakai metode yang sama. Arah kompas, perintah gerak dan penghitungan lintasan tetap berasal dari Recoil.

| Sampel Play Mode | Elevasi sasis | Pitch sasis |
| --- | ---: | ---: |
| Mendaki | 1,61 m | +4,5° |
| Berhenti di lereng | 5,54 m | +11,7° |
| Kembali turun | 4,21 m | −11,6° |
| Sampai di bagian yang lebih rata | 1,15 m | +0,7° |

Pada permukaan datar di **Replay**, panel mencatat pitch dan roll **0,0°**. [Sampel mendaki](../Logs/RtsUiCheck/elevation-uphill.png) · [Berhenti di lereng](../Logs/RtsUiCheck/elevation-hilltop.png) · [Sampel turun](../Logs/RtsUiCheck/elevation-downhill.png) · [Sampel Replay](../Logs/RtsUiCheck/elevation-replay.png)

## Masalah yang belum terselesaikan

Keenam roda masih bagian dari satu model kaku. Pada permukaan yang melintir atau terlalu cembung, titik roda yang lebih rendah bisa terangkat. Suspensi per roda dan pembidikan turret di tampilan Unity masih di luar uji ini.

# Uji Galangan Runtuh — Attack Move dari tombol F

**Tanggal:** 6 Desember 2026

## Cerita

Dalam uji 20 vs 20, pemain memilih tank, menekan **F** atau tombol **Attack Move [F]**, lalu klik kiri ke posisi di balik garis musuh. Penanda formasi berwarna jingga. **Esc** atau klik kanan membatalkan pemilihan tujuan. Klik kanan biasa mengirim Move.

## Masalah

Sebelumnya Unity hanya bisa mengirim Move. Pengulangan otomatis untuk Move yang macet juga perlu dibatasi pada perintah itu agar tidak mengganti Attack Move saat tank sedang berhenti untuk menembak.

## Solusi

Unity mengirim `CMD.FIGHT` lewat Recoil untuk masing-masing slot formasi. Recoil memasukkan serangan sementara di depan tujuan dan melanjutkan perintah awal ketika kontak selesai. Expert di sisi timur tetap memakai modul garis depan v3. Dia mengeluarkan `FIGHT` saat maju dan memilih perintah serangan atau formasi tembak sesuai keadaan.

Uji headless lulus untuk Move dan Attack Move pada kedua keadaan gerbang. Log Attack Move merekam `FIGHT` di kedua kubu dan serangan sementara di antrean pemain. Gerbang terbuka juga merekam tank kembali bergerak dengan `FIGHT` awal. Giliran Move berikutnya berhasil untuk tank yang selamat. Di Play Mode, tombol **F**, pembatalan, tombol HUD, dan klik tujuan sudah dicoba. [Skrip uji](../Tools/test_recoil_opponent.py) · [Log terbuka](../Logs/Pathfinding/recoil-live-53055/commands.log) · [Log tertutup](../Logs/Pathfinding/recoil-live-53084/commands.log) · [Screenshot formasi](../Logs/RtsUiCheck/fight-hotkey-formation.png)

## Masalah yang belum terselesaikan

Uji gerbang tertutup mengonfirmasi kontak dan tembakan. Pergerakan kembali setelah pertempuran terkonfirmasi di gerbang terbuka. Versi Unity saat ini mendukung tujuan dari satu klik. Formasi drag dan antrean Shift dari v3 belum dibawa.

# Uji Galangan Runtuh — Bar HP dan statistik Riot Tank

**Tanggal:** 6 Desember 2026

## Cerita

Pilih satu Riot Tank untuk membaca HP dan statistiknya di kiri bawah. Pilih 20 tank lalu kirim **Attack Move** untuk melihat total HP regu dan kondisi kedua kubu selama kontak.

## Masalah

Sebelumnya, HP hanya tampil sebagai garis pendek pada tank yang sudah rusak. Pemain belum bisa membaca angka HP unit, kondisi total regu, dan statistik senjatanya.

## Solusi

Bar HP horizontal tampil pada tank pilihan serta tank rusak di kedua kubu. Tepi biru menandai pasukan pemain dan tepi merah menandai lawan. Isi bar berubah dari hijau ke kuning pada 60% HP, lalu merah pada 30%. Kartu menampilkan HP aktual dan kapasitas HP dari Recoil. Untuk pilihan grup, angka dijumlahkan dari anggota hidup yang terpilih.

| Statistik Riot Tank Fraksi II | Nilai |
| --- | ---: |
| HP awal | 700 |
| Armor | Light |
| Damage per tembakan | 35 vs Light, 25 vs Heavy |
| Jangkauan | 28 m |
| Reload | 2,1 s |
| Kecepatan maksimum | 6,2 m/s |

Uji headless memeriksa paket HP, penurunan HP dalam kontak, dan nilai senjata pada Move serta Attack Move untuk gerbang terbuka dan tertutup. Play Mode menampilkan **700/700 HP** saat memilih satu tank dan **14.000/14.000 HP** saat memilih 20 tank di awal. Setelah tank rusak atau hancur, indikator dan angka total mengikuti kondisi anggota yang masih hidup. [Skrip uji](../Tools/test_recoil_opponent.py) · [Kartu unit](../Logs/RtsUiCheck/health-card-final.png) · [HP saat kontak](../Logs/RtsUiCheck/health-battle-final.png)

## Masalah yang belum terselesaikan

Bar HP dapat saling menutup saat banyak tank berhimpitan di lorong. Angka total regu tetap bisa dibaca di kartu pilihan.

# Uji Wadi Merah — Pertempuran di gurun terbuka

**Tanggal:** 6 Desember 2026

## Cerita

Wadi Merah adalah peta gurun baru dengan bentang **768 × 640 m**. Panjang dan lebarnya masing-masing dua kali Galangan Runtuh, sehingga luasnya empat kali. Dataran tengah berupa dasar lembah kering tanpa bangunan, dan bukit pasir membatasi pandangan di kedua sisi. Masing-masing kubu mulai dengan 20 Riot Tank pada posisi simetris.

## Masalah

Demo Unity sebelumnya memakai batas koordinat dan ukuran yang khusus untuk Galangan Runtuh. Peta baru memerlukan tinggi medan, ukuran, tekstur, dan titik awal sendiri sehingga posisi klik dan jalur Recoil cocok dengan yang terlihat di Unity.

## Solusi

- Blender, Unity, dan Recoil memakai grid medan yang sama. Jarak antartitik grid 2 m, mesh 245.760 segitiga, dan rentang tinggi sekitar 18,4 m. Bentuk medan simetris terhadap rotasi 180°.
- Tekstur **Rippled Sand** dari **Quixel Megascans**, paket **Texture Set 2K**, diunduh lewat Fab. Base Color dicampur dengan warna lembah dan bukit ke atlas **4096 × 3414**. Normal **1024²** diterapkan di Blender dan Unity. Roughness **1024²** dipasang di material Blender. [Listing Fab](https://www.fab.com/listings/a6bcc789-dd82-4b9a-861f-01bbe3f1a1fe) · [Fab Standard License](https://www.fab.com/eula)
- Uji Recoil dengan QTPFS menjalankan 20 vs 20. Perintah Attack Move menghasilkan 20 slot unik di sisi timur, pasukan pemain melintasi pusat peta, dan HP kedua kubu berkurang saat kontak. Empat skenario regresi Move dan Attack Move di Galangan Runtuh juga lulus. [Skrip uji Wadi Merah](../Tools/test_desert_live.py) · [Log Recoil](../Logs/Pathfinding/recoil-live-60521/commands.log)
- Sumber Blender menyimpan tekstur terpaket. Peta muncul di dropdown Unity dan bisa dimainkan lewat **Open Path Test**. Klik tujuan Attack Move dari Play Mode mengirim 20 slot formasi dan kedua kubu bergerak. [Sumber Blender](../../blender-assets/peta/wadi-merah/wadi-merah.blend) · [Render RTS](../../blender-assets/peta/wadi-merah/wadi-rts.png) · [Detail riak](../../blender-assets/peta/wadi-merah/wadi-lereng.png) · [Play Mode](../Logs/RtsUiCheck/wadi-attack-move.png)

## Masalah yang belum terselesaikan

Skenario gurun ini masih untuk pertempuran 20 vs 20. Belum ada ekonomi mineral atau pembangunan markas. Normal riak terlihat dari dekat dan berbaur dengan warna medan pada zoom RTS jauh.

# Uji Wadi Merah — Revisi tekstur permukaan

**Tanggal:** 6 Desember 2026

## Cerita

Pasir beriak berwarna terang di bukit beralih ke tanah kering berkerikil di dasar lembah. Variasi endapan terbaca saat seluruh peta terlihat. Riak dan kerikil terlihat saat kamera turun mendekati tank.

## Masalah

Versi pertama merangkum Base Color pasir 2K menjadi sampel 30 × 30 piksel sebelum mencampurnya ke atlas peta. Akibatnya, memperbesar kamera hanya memperbesar warna atlas yang sudah kehilangan detail.

## Solusi

- Unity dan Blender memakai Base Color, Roughness, dan Normal 2048² dari dua paket Texture Set 2K. Pasir berasal dari **Rippled Sand** (`rippled_sand_vd3lecfs_2k.zip`), tanah berkerikil berasal dari **Canyon Dry Mud** (`canyon_dry_mud_wdrecfu_2k.zip`). Keduanya dari Quixel Megascans di Fab. [Rippled Sand](https://www.fab.com/listings/a6bcc789-dd82-4b9a-861f-01bbe3f1a1fe) · [Canyon Dry Mud](https://www.fab.com/listings/ca63dab0-c9b4-4154-a1f9-ebf872ea179d) · [Fab Standard License](https://www.fab.com/eula)
- Material mengulang pasir tiap 2,6 m dan tanah kering tiap 3,4 m. Mask RGB 2048 × 1707 mengatur campuran kedua bahan, variasi warna, dan endapan. Atlas 4096 × 3414 dipakai untuk kompilasi peta Recoil dan sebagai cadangan visual Unity. Minimap diturunkan dari atlas.
- Uji Play Mode memeriksa zoom RTS dan dekat tank. Uji Recoil Wadi Merah lulus pada 20 vs 20 dengan 20 slot Attack Move unik, tank melewati pusat, dan kedua kubu menerima damage. Empat skenario Move dan Attack Move pada Galangan Runtuh juga lulus. [Sebelum](../Logs/RtsUiCheck/wadi-before-restart.png) · [RTS](../Logs/RtsUiCheck/wadi-revised-rts.png) · [Dekat](../Logs/RtsUiCheck/wadi-revised-close.png) · [Render lereng Blender](../../blender-assets/peta/wadi-merah/wadi-lereng.png) · [Log Recoil](../Logs/Pathfinding/recoil-live-52423/commands.log)

## Masalah yang belum terselesaikan

Pengulangan riak mulai kelihatan di bentang pasir yang luas saat dilihat sangat dekat. Material berlapis ini dipasang di tampilan Unity dan Blender. Recoil menggunakan atlas peta.

# Uji Hamparan Pasir — Peta uji tanpa penghalang

**Tanggal:** 6 Desember 2026

## Cerita

Hamparan Pasir adalah peta uji gurun **768 × 640 m** tanpa bangunan, pohon, gerbang, atau tebing. Medannya berupa alun pasir landai dengan tinggi 0,1–2,5 m dan kemiringan maksimum 1,3°, sehingga seluruh peta bisa dilewati tank uji. Titik awal Team 1 dan lawan sama dengan Wadi Merah.

## Masalah

Galangan Runtuh punya penghalang, dan Wadi Merah punya bukit setinggi sampai 18 m. Uji gerak dan formasi butuh medan terbuka supaya hasilnya tidak tercampur efek rute memutar.

## Solusi

- `Tools/make_pasir.py` membuat `Map.json`, mesh `Terrain.bytes` (grid 8 m, 15.360 segitiga, sesuai anggaran aset experimental 600–17.000; selisih tinggi ke data 2 m maksimal 1 cm), atlas `Ground.jpg`, `SurfaceMask.png`, pratinjau menu, dan entri `Maps.json` langsung dari Python, tanpa langkah Blender. Grid tingginya sama untuk Unity dan Recoil.
- Tekstur memakai ulang Rippled Sand dan Canyon Dry Mud dari folder Wadi Merah. Tanah padat hanya muncul tipis di beberapa cekungan.
- Shader peta ini mencampur sampel pasir kedua yang diputar 35° dengan skala 3,7 m, supaya pengulangan riak 2,6 m pecah.
- Recoil memilih peta lewat `--map pasir`. Uji MOVE 20 tank tanpa AI lawan: 20/20 tank tiba, semuanya dalam 0,1 m dari slot. Selama perjalanan tidak ada bodi yang bersentuhan (jarak minimum 0,8 m), dan jarak bodi akhir ke tetangga median 2,9 m. [Skrip peta](../Tools/make_pasir.py)

## Masalah yang belum terselesaikan

Tampilan shader di Unity belum dicek di Play Mode. Pola bukit pasir dari atas masih agak teratur.

## Uji tempur 20 vs 20

Team 1 mendapat satu Attack Move ke titik tengah pasukan lawan, sedangkan lawan dipegang Expert AI. Game dijalankan headless 10×, sampai salah satu pihak habis.

| Run | Peta | Kontak pertama | Selesai | Pemenang | Sisa Team 1 | HP sisa |
|---|---|---|---|---|---|---|
| p1 | Hamparan Pasir | 20,9 s | 56 s | Team 1 | 6 | 69% |
| p2 | Hamparan Pasir | 20,5 s | 56 s | Team 1 | 6 | 76% |
| p3 | Hamparan Pasir | 18,4 s | 51 s | Team 1 | 6 | 69% |
| w1 | Wadi Merah | 19,5 s | 71 s | Team 1 | 2 | 16% |

Di peta terbuka, Team 1 menang ketiga kalinya dengan 6 tank tersisa. Sebagian besar korban jatuh antara detik 20 dan 40. Tank terakhir Expert AI bertahan 10–15 detik sebelum hancur. Di Wadi Merah pertempurannya lebih ketat. Pemain hanya memberi satu Attack Move, jadi hasil ini belum mengukur kekuatan AI melawan pemain yang aktif mengatur unit. Log Recoil tidak berisi error Lua. [Log p1](../Logs/Pathfinding/recoil-live-53221/commands.log) · [Log w1](../Logs/Pathfinding/recoil-live-65288/commands.log)

# Uji Hamparan Pasir dan Wadi Merah — Jarak tank saat kontak

**Tanggal:** 6 Desember 2026

## Cerita

Pemain memilih 20 Riot Tank dan memberi satu Attack Move ke sisi lawan Expert. Saat barisan depan berhenti untuk menembak, tank belakang harus mengurangi laju dan punya ruang untuk meneruskan perintah saat jalurnya terbuka.

## Masalah

Penjaga jarak sebelumnya hanya melihat perintah Move jarak jauh dari pihak pemain. Begitu Recoil menjalankan serangan sementara di tengah Attack Move, tank yang berhenti di depan tidak lagi dihitung sebagai penghalang bagi pengikutnya. Tapak gerak persegi juga lebih pendek dari lambung Riot Tank.

## Solusi

Pengatur laju melihat posisi, arah, dan kecepatan tank kawan di kedua kubu, termasuk tank diam dan yang sedang menembak. Tank pengikut mengerem secara bertahap dengan sasaran ruang dua meter dari lambung di depannya. Batas laju dilepas saat jalur terbuka. Recoil tetap menentukan jalur, target, dan antrean perintah. Pada skenario uji, tapak gerak memanjang dari 3 × 3 menjadi 3 × 4 sel Recoil, dengan buffer 16 elmo dan resistansi dorong. Perhitungan laju nominal regu Expert memakai statistik unit agar rem satu tank tidak menyebar ke satu regu.

Jarak diukur dari kotak lambung yang diputar mengikuti arah tank, dengan sampel status native sekitar tiap 0,1 detik simulasi. Di Hamparan Pasir, tumpang tindih terburuk sebelum revisi mencapai 2,90 m. Setelah revisi, dua putaran menghasilkan nol sampel dengan tumpang tindih lebih dari 25 cm. Di Wadi Merah, dua putaran juga nol pada ambang itu. Keduanya tetap menghasilkan tembakan dan korban di dua kubu. [Skrip ukur](../Tools/test_combat_spacing.py) · [Log sebelum](../Logs/Pathfinding/recoil-live-58325/commands.log) · [Log Hamparan Pasir](../Logs/Pathfinding/recoil-live-58086/commands.log) · [Log Wadi Merah](../Logs/Pathfinding/recoil-live-58087/commands.log)

## Masalah yang belum terselesaikan

Batas kotak lambung di Wadi masih sesekali bersinggungan sampai sekitar 18 cm saat berbelok. Sebagian unit dapat bertahan di luar jangkauan setelah kontak pertama tanpa perintah tambahan. Pengujian ini memakai Riot Tank di proyek Unity experimental.

# Uji Galangan Runtuh — Kontak di sekitar bangunan tengah

**Tanggal:** 6 Desember 2026

## Cerita

20 Riot Tank melawan 20 tank Expert. Pemain memberi satu Attack Move ke sisi timur. Gerbang tengah diuji dalam dua kondisi agar terlihat perbedaan antara masuk lewat lorong dan memutar lewat sisi bangunan.

## Masalah

Uji perintah lulus, tetapi penjaga jarak yang bekerja di peta terbuka masih menyisakan tumpang tindih lambung di Galangan Runtuh. Angka berikut menghitung sampel saat setidaknya satu pasangan tank sekubu bertumpuk lebih dari 25 cm.

| Gerbang | Pemain | Expert | Tumpang tindih terburuk |
| --- | ---: | ---: | ---: |
| Terbuka | 474 dari 1.056 | 251 dari 1.055 | 3,54 m |
| Tertutup | 825 dari 1.198 | 3 dari 1.197 | 3,45 m |

## Solusi

Pengujian ulang memakai Recoil headless 10×. Keempat skenario Move dan Attack Move lulus. Kedua kubu menembak dan menerima kerusakan. Di gerbang terbuka, log mengonfirmasi tank melanjutkan Attack Move setelah serangan sementara. Setelah ada korban, perintah baru tetap diterima dan mendapat slot sesuai unit yang masih hidup. [Skrip ukur jarak](../Tools/test_combat_spacing.py) · [Log perintah](../Logs/Pathfinding/recoil-live-56753/commands.log) · [Log jarak gerbang terbuka](../Logs/Pathfinding/recoil-live-56751/commands.log) · [Log jarak gerbang tertutup](../Logs/Pathfinding/recoil-live-56752/commands.log)

## Masalah yang belum terselesaikan

Langkah berikutnya perlu mengatur giliran masuk dari titik tunggu sebelum lorong dan tikungan. Batas laju saja bertugas menjaga jarak saat mendekati tank searah. Galangan juga melibatkan tank yang datang dari sudut berbeda. Skenario ini tetap memakai paket Riot Tank dengan taktik Expert dari v3. Skirmish dengan ekonomi, produksi, dan pasukan campuran perlu paket gameplay v3 lengkap.

# Uji Galangan Runtuh — Skirmish Fraksi 2 dengan gameplay v3

**Tanggal:** 7 Desember 2026

## Cerita

Menu **Galangan Runtuh → Faction II Skirmish** membuka deathmatch 1v1 melawan Expert di Unity. Pemain mulai dengan Command Core, Engineer Tank, dan Defense Tower. Pilih insinyur untuk menempatkan bangunan. Pilih pabrik untuk memesan unit. Klik kanan memberi Move atau menyerang target. Tombol **F** memilih Attack Move. **Open Path Test** tetap membuka uji konvoi dan kontak 20 lawan 20.

## Masalah

Skenario lama hanya memuat Riot Tank serta sebagian modul AI Expert. Unity menerima posisi dari Recoil, tetapi pabrik, ekonomi, daftar unit campuran, dan identitas unit yang baru diproduksi belum tersedia di layar.

## Solusi

- Mode baru memuat salinan paket v3 lengkap dengan skenario Galangan, QTPFS, statistik asli, biaya dan waktu produksi, serta AI Expert. Unity mengirim perintah dan membaca HP, stok dan aliran sumber daya, posisi unit, serta pose bagian. Sumber model dan tekstur diambil dari aset v3. Berkas produksi v3 tetap sebagai sumber untuk sesi baru.
- Roster aktif berisi **12 unit bergerak** dan **8 bangunan**. Unit bergerak mencakup Engineer Tank, Scout Halftrack, Light Tank, Medium Tank, Heavy Tank, Tank Destroyer, Riot Tank, Light Artillery, Medium Artillery, Infantry Robot, Rocket Robot, dan Anti-Swarm Robot. Bangunan mencakup Command Core, Vehicle Factory, Robot Factory, Defense Tower, Iron Converter, Iron Extractor, Oil Pump, dan Radar. Tiga bangunan terakhir memakai model bersama dari v3.
- Importer memindahkan 46 model, termasuk versi bangkai dan aset Gardu, Depot, dan Relay lama. Ketiga jenis lama tetap berupa aset di Experimental mengikuti daftar produksi aktif v3. Satuan Unity 1 m per 8 elmo. UV, mask warna tim, nama bagian, dan pivot dibawa dari model sumber. Unity membaca pose bagian dari Recoil, termasuk status bagian tersembunyi yang dipakai oleh variasi fase track.
- Uji headless 10× memeriksa 20 entri native dan padanan modelnya. Engineer Tank menyelesaikan Vehicle Factory dan Robot Factory. Pabrik menghasilkan Light Tank serta Infantry Robot. Light Tank bergerak lewat Attack Move dan AI menyelesaikan bangunan ekonomi atau produksi. Uji roster memunculkan seluruh 20 entri dan memeriksa kiriman peristiwa proyektil serta benturan. Di Play Mode, Vehicle Factory dibuat dengan klik dan menu produksi tampil dari data Recoil. [Skrip uji](../Tools/test_faction2.py) · [Log produksi](../Logs/Pathfinding/recoil-live-49627/commands.log) · [Log roster](../Logs/Pathfinding/recoil-live-58268/commands.log) · [Menu Vehicle Factory](../Logs/RtsUiCheck/faction2-final-factory-menu.png)

## Masalah yang belum terselesaikan

Skenario yang terpasang saat ini 1v1 di Galangan Runtuh. Unity menampilkan efek tembakan dan benturan sederhana. Paket suara, efek tempur v3 lengkap, dan tampilan fog of war belum dipindahkan ke renderer Unity. Recoil v3 dan Python masih dipakai dari workspace lokal untuk menjalankan mode ini.

# Uji Galangan Runtuh — Produksi Fraksi 2 tanpa sumber mineral

**Tanggal:** 7 Desember 2026

## Cerita

Pilih **Galangan Runtuh → Faction II Production Test** di Experimental. Pemain mulai dengan Engineer Tank, 6.000 Iron, dan 24.000 Energy. Masukkan pesanan dari Vehicle Factory dan Robot Factory untuk menguji kedua antrean produksi.

## Masalah

Skirmish biasa memberi pemasukan besi dari markas dan membuka tambang serta konversi energi. Pemasukan itu memengaruhi pengukuran biaya produksi. AI lawan juga bisa memotong antrean uji lewat pertempuran.

## Solusi

Sesi uji tidak memuat ladang atau prop bijih. Pemasukan besi dari markas, konverter, dan reklamasi dimatikan di sesi ini. Lawan tidak menerima perintah AI. Markas tetap menghasilkan energi. Recoil memakai biaya dan waktu produksi v3.

Uji Recoil 10× menyelesaikan pembangunan kedua pabrik, lalu memproduksi 9 jenis kendaraan dan 3 jenis robot dalam **3 menit 55 detik waktu simulasi**. Biaya kedua pabrik dan 12 unit mencapai **2.900 Iron**. Stok tercatat turun dari 6.000 menjadi 3.100,2, dengan toleransi pengukuran di bawah satu Iron. Tes skirmish biasa juga lulus, termasuk pembangunan AI. [Skrip uji](../Tools/test_faction2.py) · [Hasil uji produksi](../Logs/Pathfinding/production-no-minerals.txt)

Di Unity Play Mode, Vehicle Factory dibangun lewat HUD dan menyelesaikan produksi Light Tank. Menu Engineer Tank menyembunyikan Iron Extractor dan Iron Converter. Prop bijih di dekat markas juga sudah hilang. [Pratinjau Play Mode](../Logs/RtsUiCheck/production-play-mode.png)

## Masalah yang belum terselesaikan

Pengukuran produksi dilakukan dari stok awal yang cukup. Perilaku antrean saat besi habis belum diuji di skenario ini.

# Uji Galangan Runtuh — Iron Extractor di deposit baru

**Tanggal:** 7 Desember 2026

## Cerita

Di **Faction II Skirmish**, penanda Iron menyala pada deposit kosong meskipun tidak ada seleksi. Untuk membangun, pilih Engineer Tank, klik **Iron Extractor**, lalu klik model bijih atau area dekat pusatnya.

## Masalah

Prop bijih lama digabung dalam mesh peta. Pusat visualnya dapat bergeser dari titik bangun hasil pembulatan kisi Recoil. Klik yang meleset sedikit bisa ditolak meski terlihat masih di atas deposit.

## Solusi

Unity menempatkan deposit baru pada pusat kisi yang dikirim oleh Recoil. Klik hingga 4 m dari pusat menempel pada titik itu. Recoil tetap memeriksa tapak dan aturan satu ekstraktor per deposit. Ketika konstruksi muncul, bijih dan penanda disembunyikan agar tapak bangunan bersih. Versi uji Unity memakai bake albedo, normal, metallic dan smoothness dari sumber Blender, dengan tapak terpisah yang mengikuti permukaan.

Uji Recoil mengklik 20 elmo ke samping dan 4 elmo ke utara pusat. Ekstraktor selesai tepat di **(256, 1.232) elmo**. Perintah di luar deposit dan perintah kedua pada slot terisi ditolak. Setelah selesai, pemasukan naik dari **1,0 menjadi 3,5 Iron/detik**, dengan kontribusi ekstraktor **2,5 Iron/detik**. Uji produksi tanpa sumber mineral juga tetap menyelesaikan kedua pabrik dan 12 jenis unit. [Hasil uji ekstraktor](../Logs/Pathfinding/iron-placement.txt) · [Hasil uji produksi](../Logs/Pathfinding/iron-regression-production.txt)

Unity Play Mode mengonfirmasi alur dari tombol Iron Extractor sampai unit selesai 600/600 HP. HUD menunjukkan pemasukan Iron +3,5 per detik. [Penanda sebelum membangun](../Logs/RtsUiCheck/iron-deposit-placement.png) · [Ekstraktor selesai](../Logs/RtsUiCheck/iron-extractor-live.png)

Penanda diperjelas dengan kuning yang lebih terang, ikon tiga batang yang lebih besar, dan siku yang lebih tebal dengan garis tepi gelap. Perbandingan diambil dari posisi kamera yang sama tanpa seleksi. [Sebelum dan sesudah](../Logs/RtsUiCheck/iron-marker-sebelum-sesudah.png)

Bingkai penanda kini persegi 5,60 × 5,60 m, dengan pelat ikon persegi 2,10 × 2,10 m. Keempat sudut bingkai masih berada dalam radius klik 4 m. [Tampilan di Unity](../Logs/RtsUiCheck/iron-marker-square-close.png)

## Masalah yang belum terselesaikan

Penempatan diuji pada satu deposit dekat markas pemain. Kelayakan tapak di setiap deposit atau di peta lain belum diukur.

# Uji Galangan Runtuh — Sinkronisasi animasi Fraksi 2

**Tanggal:** 7 Desember 2026

## Cerita

Dua belas jenis unit Fraksi 2 berjalan, berbelok, dan berhenti di Galangan Runtuh. Sebelas unit bersenjata diberi sasaran. Engineer Tank membangun Oil Pump untuk menguji boom dan lampu kerjanya. Setiap sampel Recoil dibandingkan dengan nama bagian dan pivot model yang dimuat Unity.

## Masalah

Pada laju kiriman 10 Hz, sebagian roda Scout Halftrack dan Engineer Tank bisa berputar lebih dari 180° di antara dua pose. Interpolasi mengambil putaran terpendek sehingga roda bisa terlihat berputar mundur ketika tank maju.

## Solusi

Recoil mengirim pose pada tiap tick simulasi yang tersedia, sampai 30 Hz pada kecepatan normal. Unity memproses satu snapshot utuh, menginterpolasi di antara dua pose native yang berurutan, dan memakai pose terakhir langsung jika snapshot terlewat. Pergantian fase track memakai pasangan snapshot yang sama dengan pose roda.

Uji 12 unit menemukan nol bagian hilang atau berlebih dan selisih pivot terbesar 0,7 mm. Semua unit bergerak, semua unit bersenjata menembak, dan setiap track memakai tepat satu fase aktif per sisi pada sampel gerak. Putaran roda terbesar pada satu tick dalam uji ini 160,4°. Uji produksi juga kembali menyelesaikan kedua pabrik dan 12 jenis unit. [Hasil audit per unit](../Logs/Pathfinding/recoil-live-54238/rig-audit.json) · [Hasil uji produksi](../Logs/Pathfinding/faction2-rig-regression.txt)

Unity Play Mode dipakai untuk memeriksa model pada tahap berjalan dan membidik dengan skenario yang sama. [Saat berjalan](../Logs/RtsUiCheck/faction2-rig-moving.png) · [Saat membidik](../Logs/RtsUiCheck/faction2-rig-aiming.png)

## Masalah yang belum terselesaikan

Uji ini meliputi gerak maju, belok, berhenti, dan tembak. Sinkronisasi pada manuver mundur manual serta kapasitas jembatan data saat pertempuran besar belum diukur.

# Uji Galangan Runtuh — Animasi Light Tank di Unity

**7 Desember 2026**

## Cerita

Di **Faction II Skirmish** dan **Faction II Production Test**, tombol **Light Tank: Unity** mengalihkan animasi Light Tank ke pose Recoil dan sebaliknya. Uji memakai 20 Light Tank Fraksi 2 dengan urutan maju, belok, berhenti, lalu menyerang tanah. Ukuran yang dicatat adalah payload TCP dari Recoil ke Unity selama 495 tick atau 16,5 detik simulasi. Sampel meliputi gerak dan pertempuran dengan skenario serta seed yang sama.

## Masalah

Roda dan fase track Light Tank sebelumnya ikut dikirim sebagai pose. Pada 20 tank, bagian-bagian itu menyumbang 78.042 pesan selama rekaman. Animasi badan juga belum merespons perubahan laju.

## Solusi

Unity memakai posisi dan arah yang sudah diinterpolasi untuk menghitung jarak tempuh setiap sisi. Jarak sisi diubah menjadi putaran roda dan satu fase track aktif per sisi. Badan merespons akselerasi, pengereman, dan belok. Event tembak Recoil membawa ID penembak, tick, dan koordinat moncong. Unity memakai event itu untuk memundurkan laras visual. Yaw turret, pitch laras, posisi soket moncong, dan simulasi proyektil tetap berasal dari Recoil.

| Pengukuran | Pose Recoil | Animasi Unity |
| --- | ---: | ---: |
| Byte per detik simulasi | 426.895,5 | 32.744,8 |
| Byte per detik waktu nyata pada pengujian | 374.728,7 | 31.781,8 |
| Pesan roda dan track dalam rekaman | 78.042 | 0 |

Payload per detik simulasi turun **92,3%**. Sembilan belas tank mencapai kondisi tembak pada skenario ini. Unity menerima 95 event tembak tanpa ID event ganda. Uji saklar pada satu sesi mengonfirmasi urutan Unity → Recoil → Unity dengan 0 → 32.190 → 0 pesan roda dan track. [Baseline](../Logs/Pathfinding/light-motion-before.json) · [Sesudah](../Logs/Pathfinding/light-motion-after.json) · [Log saklar](../Logs/Pathfinding/light-motion-switch.json)

| Parameter visual | Nilai |
| --- | ---: |
| Batas pitch karena gerak | ±2,5° |
| Batas roll | ±3,0° |
| Kecepatan pelandaian | 9 s⁻¹, sekitar 0,33 detik untuk meredam 95% |
| Hentakan badan saat tembak | Hingga 0,65° |
| Hentakan laras | 0,18 m, mundur 0,04 detik dan kembali 0,18 detik |

Regresi rig lulus untuk 12 unit. Light Tank tetap menerima `turret`, `laras`, dan `moncong`. Produksi kedua pabrik dan 12 unit lulus. Unity mengompilasi C# dan memutar ulang paket dari kedua sesi di Play Mode. Pada empat pasangan frame, posisi dan arah sasis, arah laras, serta posisi moncong cocok. Uji transform visual dengan belok di tempat 8° menghasilkan putaran roda −25,15° di kiri dan +25,15° di kanan. Gerakan mundur membalik arah kedua roda. [Regresi rig](../Logs/Pathfinding/light-motion-rig-regression.txt) · [Regresi produksi](../Logs/Pathfinding/light-motion-production.txt) · [Verifikasi Play Mode](../Logs/RtsUiCheck/light-motion-render-test.txt)

| Adegan | Pose Recoil 960×540 | Animasi Unity 960×540 |
| --- | --- | --- |
| Berjalan | [Frame 60](../Logs/RtsUiCheck/light-motion-recoil-jalan.png) | [Frame 60](../Logs/RtsUiCheck/light-motion-unity-jalan.png) |
| Berbelok | [Frame 140](../Logs/RtsUiCheck/light-motion-recoil-belok.png) | [Frame 140](../Logs/RtsUiCheck/light-motion-unity-belok.png) |
| Mengerem | [Frame 241](../Logs/RtsUiCheck/light-motion-recoil-rem.png) | [Frame 241](../Logs/RtsUiCheck/light-motion-unity-rem.png) |
| Menembak | [Frame 310](../Logs/RtsUiCheck/light-motion-recoil-tembak.png) | [Frame 310](../Logs/RtsUiCheck/light-motion-unity-tembak.png) |

[Perbandingan empat adegan](../Logs/RtsUiCheck/light-motion-perbandingan.png)

## Masalah yang belum terselesaikan

Pengukuran ini mencakup 20 Light Tank. Kapasitas pada skirmish besar dengan roster campuran belum diukur. Saat berpindah ke animasi Unity di tengah gerak, fase track dan rotasi roda mulai lagi dari fase dasar, sehingga transisi dapat terlihat satu kali. Pemeriksaan arah mundur dan belok di tempat memakai transform uji di Unity. Lereng ekstrem belum diuji untuk efek kemiringan badan.

# Uji Galangan Runtuh — Light Tank menembak sambil bergerak

**Tanggal:** 7 Desember 2026

## Cerita

Buka scene `Assets/Scenes/LightTankFire.unity`, lalu tekan Play. Mode **Light Tank Fire Test** langsung berjalan tanpa melewati menu. Mode yang sama juga bisa dibuka dari menu Galangan Runtuh. Sepuluh Light Tank Team 1 bergerak bolak-balik sejauh 60 m ke utara dan selatan setiap 12 detik. Di sisi timur ada sepuluh Light Tank lawan yang diam, tidak menembak, dan HP-nya dipulihkan terus. Turret Team 1 harus berputar ke samping dan menembak sambil badan tank bergerak. Lawan tidak menerima perintah AI.

## Masalah

Hentakan laras di `TrackedVehicleMotion` menaruh laras di posisi diam yang disimpan saat tank dibuat. Recoil mengirim posisi laras dalam ruang model. Pivot laras berada 2,2 m di depan pivot turret, jadi posisi laras ikut mengorbit saat turret berputar. Posisi diam itu menimpa posisi tersebut setiap frame, sehingga laras bisa terlepas dari turret ketika turret menghadap ke samping.

## Solusi

Hentakan sekarang dihitung dari pose laras Recoil pada frame yang sama. Kalau pada satu frame tidak ada pose baru, hentakan frame sebelumnya dibatalkan dulu supaya tidak menumpuk. Semua skrip C# ter-compile tanpa error dengan Roslyn milik Unity.

Uji Recoil headless selama 1.350 frame (45 detik) berjalan sesuai rencana:

- 10 Light Tank Team 1 dan 10 target muncul.
- Team 1 bergerak di rentang z 896–2.030 elmo.
- Turret berputar ke seluruh arah relatif terhadap badan, dari −179° sampai 179°.
- Setiap tank Team 1 menembak 9–26 kali, total 204 event tembak. Tembakan pertama terjadi pada frame 27.
- Tidak ada unit yang hancur. HP target terendah 9.999.604 dari 10.000.000. Team 1 tidak menerima kerusakan.

[Log](../Logs/Pathfinding/recoil-live-53078/commands.log)

## Masalah yang belum terselesaikan

Tampilan laras saat turret menghadap ke samping belum dicek di Play Mode. Skenario ini tidak memakai bangunan atau ekonomi. Unit awal dari skenario Galangan tetap muncul di markas.

# Uji ulang Galangan Runtuh — Animasi dan tembakan samping Light Tank

**7 Desember 2026**

## Cerita

Pilot animasi diperiksa ulang memakai skenario A/B 20 Light Tank dan skenario Light Tank Fire Test. Skenario kedua menyediakan tembakan sambil bergerak dengan target di sisi kendaraan.

## Masalah

Ketika turret menoleh ke samping, konversi sumbu X membuat model dan posisi moncongnya berada di sisi berlawanan dari titik peluncuran Recoil. Perbandingan lama memakai sasaran di depan sehingga selisih lateral itu tidak terangkat.

## Solusi

Unity mencerminkan sumbu X mesh, normal, pivot, urutan segitiga, dan pose bagian Light Tank secara konsisten ketika memuat model. Penamaan sisi roda tetap mengikuti aset. Konfigurasi Unity menggunakan letak fisik masing-masing sisi setelah refleksi. Posisi, arah badan, target, timing tembak, dan lokasi proyektil masih memakai koordinat dari Recoil.

Di 76 tembakan samping dengan pose tersedia pada tick yang sama, median selisih posisi moncong terhadap titik moncong saat tembak turun dari **9,37 m menjadi 0,12 m**. Persentil 90 turun dari **10,55 m menjadi 0,57 m**. Satu frame terpilih juga diverifikasi memakai transform Unity, dengan selisih **0,108 m**. Ini ukuran jarak moncong, dalam meter. [Hasil uji 76 tembakan](../Logs/Pathfinding/light-motion-side-fire.json) · [Screenshot Play Mode 960×540](../Logs/RtsUiCheck/light-motion-unity-tembak-samping.png)

Pengukuran ulang 20 tank pada build sekarang mencatat **430.738,4 → 50.211,5 byte per detik simulasi**, turun **88,3%**. Uji perpindahan mode menunjukkan **0 → 32.528 → 0** paket roda dan track. Regresi rig, produksi 12 unit, dan kompilasi C# lulus. Pada belok kanan di tempat, roda kiri berputar maju +25,15° dan roda kanan mundur −25,15°. Uji mundur juga lulus. [Mode Recoil](../Logs/Pathfinding/light-motion-recoil-retest.json) · [Mode Unity](../Logs/Pathfinding/light-motion-after-retest.json) · [Saklar A/B](../Logs/Pathfinding/light-motion-switch-retest.json) · [Regresi rig](../Logs/Pathfinding/light-motion-rig-retest.txt) · [Regresi produksi](../Logs/Pathfinding/light-motion-production-retest.txt) · [Hasil Play Mode](../Logs/RtsUiCheck/light-motion-render-test.txt)

## Masalah yang belum terselesaikan

Perbaikan sumbu dan uji moncong samping mencakup satu jenis unit, Light Tank. Kemiringan di lereng ekstrem dan beban pertandingan besar masih perlu diuji. Refleksi menukar detail visual kiri dan kanan Light Tank, sehingga tekstur asimetris seperti tulisan perlu dicek bila nanti ditambahkan.

# Uji Galangan Runtuh — Animasi Unity untuk 12 unit Fraksi 2

## Cerita

Semua unit aktif Fraksi 2 menjalani urutan maju, belok, berhenti, dan membidik. Sebelas unit bersenjata menembak dan Engineer Tank memakai boom serta lampu ketika membangun. **Unit motion: Unity / Recoil** di HUD mengalihkan sumber pose gerak secara langsung.

## Masalah

Pilot sebelumnya hanya mencakup Light Tank. Lima kendaraan berantai lain punya poros roda terpusat pada sumbu X meski mesh rodanya berada di samping, Riot Tank memakai kemudi depan dan belakang, dan robot punya rantai sendi sendiri. Menerapkan konfigurasi Light Tank ke semua model membuat sisi dan urutan sendinya keliru.

## Solusi

- **Delapan kendaraan berantai** memakai radius roda, jarak antarfase, dan lebar track dari rig v3. Unity membaca sisi fisik dari sabuk dan menghitung jarak tempuh tiap sisi.
- **Riot Tank** memutar enam roda serta membelokkan pasangan roda depan dan belakang. Kemudi menggunakan batas sudut rig.
- **Tiga robot** memakai siklus langkah asli dari rig v3. Unity mengomposisikan rotasi paha, betis, dan telapak dengan pivot masing-masing. Pinggul Anti-Swarm tetap memakai pose Recoil karena bagian itu juga menjadi induk badan yang membidik.
- **Delapan kendaraan bersenjata** memakai event tembak untuk hentakan laras visual. Recoil tetap mengendalikan bidikan, posisi moncong, dan tembakan. Bidikan badan robot, hentakan Anti-Swarm, serta lengan kerja Engineer tetap berasal dari Recoil. Konversi sumbu mesh dan pose berlaku untuk semua unit bergerak Fraksi 2.

Regresi rig lulus dalam mode Unity dan Recoil, serta produksi menyelesaikan kedua pabrik dan 12 tipe unit. Play Mode memverifikasi 12 tipe bergerak pada 270 frame, arah roda dalam belok di tempat pada sembilan kendaraan, dan hentakan laras tanpa menggeser soket pada delapan kendaraan bersenjata. Kompilasi C# lulus. [Rig Unity](../Logs/Pathfinding/faction2-all-motion-rig.txt) · [Rig Recoil](../Logs/Pathfinding/faction2-all-motion-native.txt) · [Produksi](../Logs/Pathfinding/faction2-all-motion-production.txt) · [Play Mode](../Logs/RtsUiCheck/faction2-all-motion-render-test.txt)

Pada 267 tick gerak yang sama, payload setara 30 snapshot/detik turun dari **537.497 ke 52.465 byte/detik** atau **90,24%**. Selama fase tembak setelah perintah berhenti, 210 tick yang tumpang tindih tercatat **57.180 vs 57.590 byte/detik**. [Trafik](../Logs/Pathfinding/faction2-all-motion-traffic.json) · [Saklar pada 20 Light Tank](../Logs/Pathfinding/faction2-all-motion-switch.json)

[Riot Tank](../Logs/RtsUiCheck/faction2-motion-riot_tank_f2.png) · [Robot Anti-Swarm](../Logs/RtsUiCheck/faction2-motion-robot_anti_swarm_f2.png)

## Masalah yang belum terselesaikan

Peralihan ke mode Unity pada saat unit bergerak dapat memulai siklus track atau langkah dari fase dasar. Arah proyektil terhadap moncong pada seluruh kombinasi sudut dan senjata belum diukur. Pertandingan besar dengan roster campuran masih perlu diuji.

# Uji visual Fraksi 2 — Cat unit dan bangunan terlalu gelap

## Cerita

Bandingkan render Play Mode Galangan Runtuh pada sudut kamera RTS yang sama. Sampel mencakup Light Tank, Riot Tank, Robot Anti-Swarm, Command Core dengan strip biru, serta Vehicle Factory dengan strip merah.

## Masalah

Shader Unity memakai kanal pantulan atlas Recoil sebagai metallic. Nilai pantulan yang besar mengurangi kontribusi warna cat, dan area teduh hanya mendapat cahaya isi yang rendah. Pelat dan pola camo jadi sulit dibedakan.

## Solusi

Kanal pantulan sekarang mengatur kilap spekular. Cahaya isi netral pada shader model menerangi atap dan sisi pelat. Tint tim mendapat sedikit campuran netral supaya tetap terbaca di area teduh. Shader tetap memakai atlas yang sama untuk pola cat, mask tim, dan emisi.

Median luma 8-bit pada area model naik dari 50 ke 103 untuk Light Tank, 52 ke 93 untuk Riot Tank, 53 ke 87 untuk Robot Anti-Swarm, 44 ke 81 untuk Command Core, dan 55 ke 99 untuk Vehicle Factory. Dalam perbandingan dengan pose, kamera, dan lampu yang sama, semua piksel di luar model berubah paling banyak 2 tingkat per kanal. [Perbandingan](../Logs/RtsUiCheck/faction2-lighting-perbandingan.png) · [Pengukuran piksel](../Logs/RtsUiCheck/faction2-lighting-pixels.txt)

## Masalah yang belum terselesaikan

Uji pencahayaan mencakup satu peta dan lima model sampel. Jalur render ini masih memakai atlas Recoil; peta normal dari sumber Blender belum dipasang di Unity.

# Uji tempur AI lawan AI — Galangan Runtuh

## Cerita

Uji deathmatch 1v1 Fraksi 2 lawan Fraksi 2, Expert lawan Expert, seed 1. Galangan Runtuh memakai 12 titik besi dan ekonomi skirmish. Kedua tim dikendalikan AI skenario Recoil. Simulasi dipercepat dan dibatasi 30 menit. Uji berjalan tanpa jendela, menggunakan salinan pertandingan yang disiapkan untuk Unity Experimental.

## Masalah

Perlu memastikan kedua AI bisa mendirikan ekonomi di peta, mengerahkan pasukan, dan menyelesaikan pertandingan dengan menghancurkan HQ.

## Solusi

Kedua AI membangun ekstraktor dan kedua jenis pabrik. Kontak pertama terjadi sekitar 03:27, ketika menara tim merah mengenai Light Tank tim biru. Tim biru kemudian membalas sekitar 04:54. Tim merah menghancurkan HQ biru pada 25:43 waktu simulasi. Uji memakan 96,4 detik waktu nyata, termasuk pemuatan Recoil.

| Ukuran | Biru (tim 0) | Merah (tim 1) |
| --- | ---: | ---: |
| Unit tempur selesai diproduksi | 16 | 81 |
| Unit tempur tersisa | 0 | 54 |
| Ekstraktor selesai dibangun | 7 | 9 |
| Konverter selesai dibangun | 2 | 7 |
| Pemasukan besi per detik saat selesai | 3,0 | 27,3 |

Jumlah produksi dihitung dari unit yang selesai dibangun setelah pertandingan dimulai, sampai frame kemenangan. Unit terbanyak di tim biru adalah Medium Tank (6). Tim merah paling banyak memproduksi Infantry Robot (28), lalu Rocket Robot dan Medium Tank (masing-masing 14). [Log statistik](../Logs/Pathfinding/galangan-ai-vs-ai/statistik.txt)

## Masalah yang belum terselesaikan

Satu ronde belum cukup untuk memisahkan pengaruh posisi awal dan pilihan AI dari selisih hasil. Uji ini memeriksa simulasi, dengan tampilan tempur Unity di luar cakupannya. Log headless mencatat kegagalan atlas efek permukaan saat pemuatan. Simulasi terus berjalan hingga aturan kemenangan terpicu.

# Uji visual AI lawan AI di Unity — Galangan Runtuh

## Cerita

Buka **Watch AI vs AI** di menu Galangan Runtuh. Unity menampilkan pertandingan Recoil dari kursi penonton. Kedua kubu memakai Fraksi 2, tingkat Expert, dan ekonomi skirmish dengan 12 titik besi.

## Masalah

Uji AI sebelumnya hanya merekam hasil simulasi headless. Pemain belum bisa menonton dua AI di tampilan Unity.

## Solusi

Mode penonton menampilkan kedua markas dari kamera peta serta jam simulasi. Tombol **Last Impact** mengarahkan kamera ke titik benturan terakhir. **Overview**, kecepatan **1× / 4× / 8×**, dan **Restart** tersedia selama menonton. Perintah unit tidak tersedia bagi penonton.

Play Mode berhasil memuat kedua kubu. Log Recoil mengonfirmasi status penonton, kedua AI aktif, dan perpindahan 8× ke 1×. Kedua tim tampil di peta dan tombol **Last Impact** bekerja setelah ada benturan. [Tampilan Play Mode](../Logs/RtsUiCheck/galangan-ai-spectator-impact.png)

## Masalah yang belum terselesaikan

Uji visual ini berhenti diverifikasi saat pertandingan masih berlangsung. Efek tembakan dan benturan Unity masih memakai representasi sederhana dari bridge.

# Uji efek tempur v3 di Unity — Galangan Runtuh

## Cerita

Efek visual aktif di sesi Fraksi 2 yang memakai bridge Unity–Recoil, termasuk **Watch AI vs AI** dan **Light Tank Fire Test**.

## Masalah

Bridge lama mengirim posisi peluru dan benturan mentah. Unity menggambar garis yang sama di titik benturan sehingga kilatan moncong, jenis permukaan, dan skala ledakan hilang.

## Solusi

- Salinan Recoil untuk Unity meneruskan event asli dari `efek_tempur_v2.lua` dan `efek_benturan_tanah.lua`. ID event dipakai untuk mencegah emisi berulang ketika bridge menerima beberapa frame sekaligus.
- Unity memakai ulang atlas `benturan-baja.png`, `ledakan-tanah.png`, `artileri-tanah-debu.png`, serta 2.180 rekaman lintasan pasir 3D dari `artileri-tanah-pasir.bin`. Posisi dan ukuran pasir dikonversi dari elmo ke meter.
- Kilatan moncong, tracer, jejak asap, bola api 3D, dan serpihan hancur diadaptasi dari profil v3 ke Unity. Profil artileri memakai kilat singkat dan jejak asap lebih tipis. Ledakan bangunan diskalakan dari lebar tapak. Efek ini digambar dari event visual tanpa mengubah daya rusak, sasaran, atau simulasi Recoil.

Skenario Recoil mengirim event untuk meriam, artileri, benturan baja, benturan artileri di tanah, dan hancurnya kendaraan serta bangunan. Play Mode merender kelima sampel dan memeriksa partikel aktif. Regresi roster 20 entri lulus. [Perbandingan visual](../Logs/RtsUiCheck/combat-fx-preview.png) · [Uji Play Mode](../Logs/RtsUiCheck/combat-fx-visual-test.txt) · [Log regresi](../Logs/Pathfinding/unity-combat-fx/regresi-roster.txt)

## Masalah yang belum terselesaikan

Audio tempur, bekas ledakan di medan, dan lapisan shockwave v3 belum tersambung di Unity. Uji visual terfokus belum mencakup roket dan artileri kena unit secara terpisah.

# Uji ulang animasi Fraksi 2 — Menara dan bangunan produksi

## Cerita

Putar ulang paket Recoil di Play Mode. Menara menembak sasaran di satu sisi lalu membidik ke sisi seberang. Selama uji, kedua pabrik berproduksi, radar berputar, konverter menyala bergantian, dan ekstraktor kemudian dimatikan.

## Masalah

Model dan pose Menara Pertahanan masih memakai basis X bangunan statis. Saat turret membidik dari samping, model terlihat berputar ke arah cermin. Sebelum koreksi, median jarak soket visual dari moncong Recoil sekitar 9,87 m. Pompa Minyak dan Ekstraktor Besi memakai skrip statis di Recoil, sehingga Unity tidak menerima gerak mekanisnya.

## Solusi

- Terapkan basis X yang sama pada mesh, turret, laras, dan soket menara. Recoil tetap menentukan kapan menara membidik dan menembak. Turret menempuh 128,4° saat sasaran berganti sisi. Pada delapan tembakan setelah bidikan stabil, deviasi maksimum soket dari moncong Recoil 0,7 mm.
- Impor siklus mekanis Pompa Minyak serta Ekstraktor Besi dari metadata model Blender yang dipakai proyek lama. Unity memutar pose hanya selama bangunan beroperasi. Uji mengonfirmasi bor berhenti saat statusnya dimatikan.
- Uji Play Mode mengonfirmasi kedua pintu pabrik dan lampu produksinya, putaran Radar, serta empat indikator Konverter Besi bergantian. Regresi 12 unit bergerak lulus di mode Unity dan Recoil. Uji visual mengonfirmasi langkah tiga robot, arah roda saat sembilan kendaraan memutar, dan hentakan laras terpisah pada delapan kendaraan. Robot Infanteri berputar dengan badan karena moncongnya terpasang di badan dan rig tidak memuat turret.
 
[Laporan Play Mode](../Logs/RtsUiCheck/building-animation-test.txt) · [Uji gerak 12 unit](../Logs/RtsUiCheck/light-motion-render-test.txt) · [Regresi Recoil](../Logs/Pathfinding/unity-animation-audit/regresi-rig-recoil.txt) · [Tampilan Unity](../Logs/RtsUiCheck/unity-animation-audit.png)

## Masalah yang belum terselesaikan

Bendera ekstraktor masih menyatu dengan mesh versi Recoil. Uji ini belum mengukur keselarasan moncong semua senjata pada setiap sudut tembak dan lereng. Menara mengikuti perilaku bidik Recoil, sehingga diam ketika tidak ada sasaran yang bisa dibidik.

# Uji jejak asap proyektil — Galangan Runtuh

## Cerita

Putar ulang paket satu tembakan Medium Tank dan satu tembakan Medium Artillery di Unity. Keduanya memakai posisi moncong, sampel lintasan, dan titik benturan dari Recoil.

## Masalah

Bridge memperbarui posisi peluru setiap tiga tick. Unity sebelumnya hanya menempatkan 12 kepulan mulai dari awal setiap segmen. Pada paket meriam yang berjarak 7,01 m, 1,01 m di ujung segmen tidak terisi. Jejak artileri juga terlihat terputus saat jarak antarkepulan melebihi diameter awalnya.

## Solusi

Isi seluruh segmen secara merata dan sesuaikan diameter agar kepulan saling tumpang tindih. Lengkapi segmen terakhir dari posisi peluru terakhir ke titik benturan. Jejak memakai alokasi partikel terpisah dari debu ledakan. Profil warna, ketebalan, dan waktu hidup tetap dibedakan per jenis senjata.

Play Mode menguji lintasan meriam 19,68 m dan artileri 63,94 m. Jarak terjauh antarkepulan yang terukur sepanjang lintasan masing-masing 0,319 m dan 0,190 m. Paket posisi yang diulang tidak menambah kepulan. [Tangkapan Play Mode](../Logs/RtsUiCheck/projectile-smoke-perbandingan.png) · [Laporan uji](../Logs/RtsUiCheck/projectile-smoke-test.txt)

## Masalah yang belum terselesaikan

Jejak belum diukur saat pertempuran besar dengan banyak tembakan bersamaan.

# Uji asap tipis dan cahaya tembak — Galangan Runtuh

## Cerita

Gunakan event moncong dari Recoil untuk meriam tank, artileri, dan senjata peluru kecil. Cek apakah asap cepat pudar, proyektil berkilau saat keluar, dan pelat serta medan menerima cahaya dari moncong.

## Masalah

Kepulan yang sudah tersambung masih terlalu tebal. Jejak meriam bertahan 1,6 detik. Tracer bercahaya, tetapi belum ada kilau pada badan proyektil atau sumber cahaya di moncong.

## Solusi

Jejak lebih tipis dengan umur **0,36 detik** untuk meriam tank, **0,26 detik** untuk artileri, dan **0,18 detik** untuk peluru kecil. Kepulan moncong juga lebih kecil dan pendek. Jejak roket tetap memakai profil masing-masing. Mesh di ujung tracer memantulkan cahaya matahari dengan kilau tambahan yang turun setelah keluar dari moncong. Cahaya titik tanpa bayangan menerangi pelat dan tanah selama sekitar 0,10–0,14 detik. Unity memakai maksimal delapan lampu moncong aktif.

Uji Play Mode memeriksa umur partikel dan pendar di tiga kelas peluru, serta profil roket kecil sebagai pembanding. Rangkaian foto memperlihatkan area yang tersorot dengan kamera dan pose yang sama. [Cahaya mati dan aktif](../Logs/RtsUiCheck/muzzle-light-perbandingan.png) · [Laporan uji](../Logs/RtsUiCheck/muzzle-light-test.txt)

## Masalah yang belum terselesaikan

Batas lampu saat banyak unit menembak tepat bersamaan belum diuji pada pertempuran besar.

# Uji api dan asap moncong di Unity

## Cerita

Putar ulang event tembak meriam tank, artileri, dan peluru kecil. Periksa fase kilatan dan kepulan yang tertinggal di moncong.

## Masalah

Setelah efek asap dipersingkat, kepulan moncong dan api artileri terlalu samar dari kamera RTS.

## Solusi

Perbesar inti api 3D di moncong dan tambahkan kepulan lokal. Api bertahan hingga 0,20 detik. Setelah 0,25 detik, api sudah padam dan masih ada delapan kepulan pada meriam serta artileri, dan lima pada peluru kecil. Durasi jejak proyektil tetap 0,36, 0,26, dan 0,18 detik. Kilau proyektil serta lampu moncong tetap aktif sesuai profilnya. [Tangkapan Play Mode](../Logs/RtsUiCheck/muzzle-burst-preview.png) · [Laporan uji](../Logs/RtsUiCheck/muzzle-burst-test.txt)

## Masalah yang belum terselesaikan

Keterbacaan saat banyak meriam menembak serempak dari zoom terjauh belum diukur.

# Uji Galangan Runtuh — Tune up grafis siang yang bersih

**Tanggal:** 7 Desember 2026

## Cerita

Buka Galangan Runtuh, misalnya lewat **Faction II Skirmish** atau scene `LightTankFire`, lalu tekan **G** untuk berganti antara grafis *tuned* dan *original*. Label di kiri bawah layar menampilkan mode yang aktif, fps, dan resolusi. Arah tampilan mengikuti permintaan user: cahaya siang yang bersih dan segar seperti genre Sanctuary: Shattered Sun. Target 1080p dan 60 fps.

## Masalah

- Jarak bayangan 50 m, padahal kamera ortografis RTS berada sekitar 90 m dari fokus pada zoom bawaan. Akibatnya bayangan tidak muncul sama sekali di sudut pandang main.
- MSAA mati.
- Cahaya masih bawaan template: matahari putih dengan intensitas 2 dan ambient bawaan.
- Kamera scene ikut merender di bawah kamera RTS, sehingga biaya render dobel.
- SSAO memakai radius 0,3 m dan falloff 100 m. Dengan jarak kamera RTS, efeknya tidak terlihat.

## Solusi

[RtsGraphics.cs](../Assets/Scripts/RtsGraphics.cs) dipasang pada kamera RTS di `GalanganPathTest.CreateCamera`, jadi berlaku untuk semua mode yang memakai kamera itu. Yang diaturnya:

- **Bayangan:** jaraknya dihitung ulang setiap frame dari ukuran dan sudut kamera, supaya seluruh layar mendapat bayangan di setiap zoom. Resolusi shadow map 4096.
- **Anti-aliasing:** MSAA 4×.
- **Cahaya:** matahari putih hangat (1, 0,96, 0,89) dengan intensitas 2,35 dan elevasi 52°, datang dari kiri atas tampilan bawaan. Ambient trilight memakai langit biru muda, horizon abu, dan tanah hangat. Kabut linear biru pucat hanya muncul di tepi jauh pandangan rendah.
- **Post-processing:** tonemapping Neutral, exposure +0,12, kontras +8, saturasi +14, suhu −4, dan bloom halus (threshold 1,05, intensitas 0,28) untuk kilat tembakan. Vignette dan motion blur dimatikan.
- **Kamera scene** dimatikan selama mode tuned aktif.
- **SSAO** di `Assets/Settings/PC_Renderer.asset`: intensitas 0,8, radius 1,2 m, falloff 1.500 m. Backup ada di scratchpad Claude.

Semua setelan dikembalikan saat tombol G ditekan atau mode selesai. Perubahan SSAO di renderer asset bersifat permanen dan tidak ikut tombol G. Semua skrip ter-compile tanpa error.

## Masalah yang belum terselesaikan

Belum dilihat di Play Mode, dan fps belum diukur. Nilai warna dan sudut matahari masih perlu disetel bersama user dari screenshot.

# Uji meriam membidik sebelum menembak

## Cerita

Menara Pertahanan Fraksi 2 menembakkan rentetan. Pada tick 280, sasaran pindah ke sisi yang berlawanan saat rentetan masih aktif. Rekam simulasi Recoil lalu putar ulang data yang sama di Unity Play Mode.

## Masalah

Dua proyektil sudah keluar pada tick 285 dan 300 saat laras masih berputar. Arah mendatarnya berbeda 130,49° dan 114,59° dari laras. Interpolasi Unity juga bisa menggambar pose sebelumnya ketika kilatan sudah tampil pada pose tick tembak.

## Solusi

Salinan Recoil untuk Unity memeriksa kesiapan bidik serta arah moncong sebelum memulai rentetan. Jika sasaran berpindah di tengah rentetan, Recoil melewati proyektil yang jatuh tempo saat laras di luar sudut tembak. Unity mengambil pose unit penembak dari tick peluncuran yang sama dengan kilatan dan hentakan. [Kontrol rentetan Recoil 2026.09.03](https://github.com/beyond-all-reason/RecoilEngine/blob/2026.09.03/rts/Sim/Weapons/Weapon.cpp#L435-L568)

Sesudah perbaikan, menara menahan kedua tembakan prematur dan menembak lagi pada tick 391. Dari 23 tembakan yang keluar, selisih arah mendatar maksimum 0,31°. Di Unity Play Mode, selisih maksimum posisi kilatan terhadap moncong 0,8 mm. Uji tambahan dengan perubahan pose 90° dalam satu paket memastikan lampu moncong memakai pose terbaru dan unit lain tetap diinterpolasi. Regresi rig 12 unit Fraksi 2 dan uji Light Tank menembak ke samping ikut lulus. [Uji sudut](../Logs/Pathfinding/unity-aim-before-fire/sudut-menara.txt) · [Uji Play Mode](../Logs/RtsUiCheck/aim-before-fire-test.txt) · [Regresi rig](../Logs/Pathfinding/unity-aim-before-fire/rigs.txt)

## Masalah yang belum terselesaikan

Uji pindah sasaran di tengah rentetan dilakukan pada Menara Pertahanan Fraksi 2. Kondisi yang sama belum diukur per tipe meriam.

## Uji Galangan Runtuh — Unit menapak tanah dan zoom ala v3

**7 Desember 2026** · Belum dicek di Play Mode.

- **Penyebab melayang:** Y unit dari Recoil selalu 1,0 m di atas permukaan terrain Unity. Diukur dari 31.000 sampel `UNIT` di `recoil-live-53078/firetest.pkl`: median 1,000 m, rentang 0,93–1,05 m.
- **Perbaikan** (`Faction2Match.cs`, `Seat`):
  - Kendaraan duduk di permukaan dan miring mengikuti empat titik jejak (40% ukuran collider), dihaluskan sekitar 80 ms.
  - Robot berkaki tetap tegak, menapak di titik tengah.
  - Bangunan tegak di sudut jejak terendah supaya tidak ada sisi yang melayang.
  - Bangkai juga ditaruh di permukaan.
  - Efek tembakan, ledakan, dan deposit dikoreksi dengan offset yang dipelajari dari unit darat (`groundBias`).
- **Zoom** (`GalanganPathTest.ReadCameraInput`), mengikuti kamera overhead Recoil di v3:
  - sekitar 17,5% per notch, Shift 3× lebih cepat;
  - zoom in menuju titik tanah di bawah kursor, zoom out mundur dari tengah layar;
  - transisi halus sekitar 70 ms.
- **Yang perlu dicek:** tank di lereng tidak menembus tanah, bangunan besar di lereng (pondasi terkubur di sisi atas), dan muzzle flash di lereng (posisi moncong dari Recoil tidak ikut miring).

## Uji Galangan Runtuh — Efek tembakan lebih terbaca dari kamera RTS

**7 Desember 2026** · Belum dicek di Play Mode.

- **Penyebab:** warna efek panas maksimal 1,0, sedangkan ambang bloom 1,05. Akibatnya api moncong, tracer, dan percikan tidak pernah kena bloom, dan tonemapping Neutral meredupkannya di siang yang terang.
- **Perbaikan:**
  - Properti `_Glow` (bawaan 1) di `CombatEffects.shader`.
  - Nilai glow: tracer 3,2, api 2,4, percikan 2,6. Asap, debu, dan serpihan tetap 1.
  - Intensitas bloom `RtsGraphics` naik dari 0,28 ke 0,45. Ambang tetap 1,05 supaya tanah yang kena matahari tidak ikut berpendar.
  - Lebar tracer dikali √(ukuran zoom / 47) saat zoom keluar, dan tidak berubah di zoom bawaan atau lebih dekat.

# Uji Puncak Hijau — Skirmish Faction II 1v1

## Cerita

Buka Puncak Hijau melalui menu Skirmish. Uji kendaraan dari kedua markas, produksi AI dengan deposit besi, dan tampilan pertempuran di bukit tengah. Berkas review Blender menampilkan geometri medan dan bangunan yang sama dengan versi Unity.

## Masalah

Mode Faction II sebelumnya memakai koordinat kamera, deposit, dan penempatan dari ukuran Galangan Runtuh. Peta 1.024 × 1.024 m juga memerlukan permukaan yang sama di Unity dan Recoil, tiga jalur dari tiap markas, dan tapak bangunan yang dapat dihindari QTPFS.

## Solusi

Koordinat dunia dan batas kamera memakai ukuran peta aktif. Puncak Hijau memakai grid tinggi 2 m, 8 bangunan dengan tapak penghalang, dan 20 deposit simetris dari seed 20261207. Uji QTPFS mencapai 28 tujuan tanpa macet 5 detik. Semua deposit bisa dipasangi ekstraktor. Expert vs Expert membangun pabrik dan ekstraktor di kedua sisi, lalu bertempur di bukit tengah. Rekaman Play Mode 1080p dengan grafis tuned menghasilkan 174,6 FPS pada overview dan 137,7 FPS pada cuplikan pertempuran. [Serah terima peta](serah-terima-peta-besar.md) · [Uji rute](../Logs/Pathfinding/puncak-path-audit.json) · [Pratinjau Play Mode](../Logs/RtsUiCheck/puncak-playmode-contact-sheet.jpg)

## Masalah yang belum terselesaikan

Interpolasi di tebing curam masih dapat berbeda sampai 0,47 m di antara titik grid. Pengukuran FPS pertandingan interaktif dengan proses Recoil aktif masih menyusul.

## Uji Puncak Hijau — Desain ulang layout dan permukaan resolusi tinggi

## Cerita
GPT (Codex) berhenti di tengah pengerjaan peta Puncak Hijau karena limit. User minta dilanjutkan dengan standar tinggi: resolusi tinggi dan permukaan bervariasi (rumput, tanah, pasir, pepohonan).

## Masalah
- Layout lama masih berbentuk bukit dataran dengan bibir dan jalan cincin, pola yang sebelumnya tidak disukai user.
- Tint rumputnya belang-belang dan teksturnya kelihatan berulang.
- Jalan tampak datar.

## Solusi
- `Tools/puncak_layout.py` (baru) jadi satu sumber untuk layout:
  - teras markas di belakang sungai kering dengan 3 ford;
  - bukit dua puncak dengan celah di tengah;
  - punggung bukit bersadel;
  - jalan menyebar dari markas tanpa cincin luar;
  - hutan dari kepadatan.
- Mask 4K (25 cm/px) dengan bekas roda.
- Material Blender anti-ulang memakai dua skala dan dua rotasi.
- Belang loreng rumput dihilangkan: campuran dua foto rumput sekarang 60% rata dan variasinya berperiode ±30 m.
- `Tools/test_puncak.py` lulus: 20/20 deposit, kedua puncak, 3 rute × 2 arah, dan Expert vs Expert dengan 228 event tempur.

## Masalah yang belum terselesaikan
- Pohon belum ada di Unity dan belum menjadi blocker Recoil.
- Material 4K Blender belum di-bake ke Unity.
- Play Mode di layout baru belum dicek.
- Dua kendaraan sempat diam 10,5 detik di kaki tanjakan puncak, lalu tetap sampai.

**Revisi 2026-12-08:** bangunan dihapus. Deposit dari 20 jadi 28, dengan tambahan di pita tepi kiri/kanan. Uji Recoil 36/36 lulus, 28/28 deposit bisa dibangun.

**2v2 (2026-12-08):** 4 markas (tim genap di barat, ganjil di timur) dan 30 deposit. `--players 4` ada di Recoil. Di Unity ada tombol 2v2, warna tim kawan, dan target hanya ke lawan. Uji 38/38 lulus. AI 2v2: keempat tim membangun ekstraktor dan pabrik, 1.712 event tempur. Play Mode 2v2 belum dicek user.

# Uji UI lapangan perang

**Tanggal:** 26 Desember 2026

## Cerita

User meminta bar darah, lencana regu, tanda unit yang dipilih, dan UI lain yang diperlukan di lapangan perang. Aturan lengkapnya ada di [ui-lapangan.md](ui-lapangan.md).

## Masalah

- Belum ada bar darah di atas unit, regu tidak punya tanda, dan unit yang diserang di luar layar tidak kelihatan.
- Memilih 160 unit sekaligus memakan 17 ms per frame hanya untuk lingkaran jarak tembaknya.
- Titik unit, kotak kamera, dan klik di peta kecil terbalik atas-bawah terhadap gambar petanya. Ketahuan karena pelat alarm menunjuk ke kiri bawah, sedangkan di peta kecil pertempurannya ada di kiri atas.
- Roket kecil Heavy Robot F2 terlihat seperti bola putih selebar 5–8 m di layar asli. Film uji lama direkam lewat kamera ke tekstur, jadi hal ini tidak kelihatan.
- Tahap uji `orders` dan `hud` masih mencari unit Fraksi 1, jadi selalu gagal sejak pemain mulai sebagai Fraksi 2.

## Solusi

- Semua lencana dan bar digambar satu elemen UI Toolkit. Semua tanda di tanah jadi satu mesh.
- Bagian lingkaran jarak tembak yang tertutup lingkaran lain dihitung dari sudutnya. Hasilnya sama di 167.424 titik uji.
- Peta kecil memakai utara di atas untuk gambar, titik, dan klik. Command Core sekarang digambar di (0,125; 0,594), sama dengan titik mulainya di menu.
- Sirip roket kecil dibuat dua sisi dengan titik yang sama, jadi arah mukanya saling menghapus. Tiap sisi sekarang punya titik sendiri. Di film yang sama, frame dengan gumpalan putih turun dari 177 jadi 0.
- `new Film(..., screen: true)` merekam layar yang sebenarnya, lengkap dengan UI.

| 160 unit di editor, thread utama per frame | Tanpa UI ini | Biasa | Semua dipilih, semua bar tampil |
| --- | --- | --- | --- |
| Sebelum perbaikan lingkaran | 6,9 ms | 7,3 ms | 31,6 ms |
| Sesudah | 6,9 ms | 7,3 ms | 10,8 ms |

Tahap `lapangan`, `orders` (13 dari 13), `hud`, `mainmenu`, dan `sandbox` lolos. [Film](../Logs/RtsUiCheck/lapangan-film.mp4) · [Pertempuran](../Logs/RtsUiCheck/lapangan-47.png) · [Alarm](../Logs/RtsUiCheck/lapangan-alarm.png)

## Masalah yang belum terselesaikan

- Lencana unit yang berdiri sangat rapat masih saling menutupi sebagian.
- Belum dicoba user di pertandingan sungguhan. `.exe` sudah memuatnya sejak 26 Desember 2026.

# Cinder Reach: menyetel tampilan sambil jalan

**Tanggal:** 29 Desember 2026

`python -X utf8 Tools/ceklis/unity.py district::live` membuka peta tanpa simulasi. Setelah baris `LIVE` muncul di `Logs/RtsUiCheck/editor-check-report.txt`, tulis perintah ke `Logs/RtsUiCheck/medan.txt`: baris pertama nomor bebas, baris berikutnya satu perintah per baris. Jawabannya ada di `medan-ok.txt` dengan nomor yang sama.

| Perintah | Hasil |
| --- | --- |
| `refresh` | Mengambil shader, gambar, dan berkas peta yang berubah |
| `shot nama x z zoom pitch yaw [lebar tinggi]` | Foto `cinder-nama.png` |
| `light Field nilai` | Mengubah satu nilai cahaya, misalnya `light SunPitch 33`. `SunIntensity` hanya terasa di unit, `LandSun` di medannya |
| `bench nama x z zoom pitch yaw` | Waktu per frame dengan dan tanpa pemandangan |
| `map` | Foto lurus dari atas untuk `Tools/cinder_picture.py` |
| `quit` | Selesai |

Skrip C# dan tinggi tanah (`Map.json`) baru terbaca setelah Unity dibuka ulang.

# Rumah menahan peluru dan pandangan

**Tanggal:** 30 Desember 2026

Permintaan user: peluru jangan menembus rumah, dan musuh jangan tahu ada sasaran kalau pandangannya terhalang. Aturan dan berkasnya ada di `docs/serah-terima-cpp-recoil.md`.

## Simulasi

`python -X utf8 Tools/ceklis/sim.py Tools/ceklis/uji_penghalang.lua SASARAN 110 peta=cinderreach` menaruh setiap unit bersenjata di balik rumahnya sendiri, dengan musuh 20 m di sisi seberang. Enam detik pertama tidak ada yang memberi tahu letak musuhnya, delapan detik berikutnya letaknya diketahui dari pihak lain, lalu unitnya disuruh menyerang.

| Yang diuji | Sasaran tank | Sasaran regu |
| --- | --- | --- |
| Jenis unit yang diuji | 41 | 39 |
| Peluru yang menembus tembok | 0 | 0 |
| Musuh yang kena sebelum unitnya disuruh memutar | 0 | 0 |
| Kena sesudah memutar | 33 jenis, tengahnya 5,0 detik | 35 jenis, tengahnya 5,4 detik |

- Yang tidak pernah kena: lima artileri dengan jarak tembak minimum, dan robot artileri F1 yang tidak bisa menembak musuh sedekat 10 m (di tempat terbuka juga tidak bisa). Dua robot F2 sibuk menembak musuh lain di dekatnya; waktu diuji sendirian keduanya kena.
- `SASARAN:unit,unit` menguji unit itu saja di rumah yang saling berjauhan. Di situ tidak satu pun unit melihat musuh di balik rumahnya.
- `SASARAN:unit:10` menaruhnya di tempat terbuka, 10 m dari musuhnya.

## Unity

- `unity.py rumah`: dua tank di dua sisi satu rumah. Musuhnya tidak digambar sampai tank kita memutar, lalu filmnya (`rumah.mp4`), tembok yang kena tembakan, dan biaya kabutnya.
- `unity.py rumah::live`: berhenti di foto pertama dan menunggu perintah seperti `district::live`, untuk menyetel rupa kabut.
- `unity.py rumah:puncakedit`: foto kabut di Green Peak.
- `unity.py ai3v3` sekarang juga menghitung peluru yang berhenti di tembok.

# Jarak pandang tank dan robot 35 m

**Tanggal:** 30 Desember 2026

Usulan yang disetujui user ("gua setuju ama sarannya"): semua tank dan robot tempur melihat sejauh infanteri, 35 m, seperti di Company of Heroes. Dulu 34 sampai 48 m. Scout (60 m), raider (44 m), sniper (48 dan 64 m), engineer, dan bangunan tidak berubah. Aturannya satu tempat: `KEEP_SIGHT` di `Tools/prepare_recoil_live.py` berisi unit yang punya pandangan sendiri; semua unit bersenjata lain yang bukan regu otomatis 35 m.

Acuannya: di CoH3 Riflemen, Grenadier, Sherman, Panzer IV, Hellcat, dan Tiger semuanya 35 m, Scout 45 m (data gamenya di coh3stats.com, patch 3.0.7). Untuk CoH2 sumbernya cuma tulisan pemain di forum coh2.org tahun 2017: infanteri, tank, dan regu senjata 35, pengintai 50, sniper 45, pioneer 42.

- Dari seluruh daftar unit dan senjata cuma jarak pandang 23 unit yang berubah.
- 13 unit yang jangkauannya lebih dari 35 m ditaruh 3 m di dalam jangkauannya. Sendirian 12 di antaranya tidak menembak (satu Medium Tank berdiri tepat di batas pandangannya). Dengan satu regu di depan, semuanya menembak dari jarak penuh (Tank Destroyer 43 m, Heavy Tank Destroyer 51 m, Anti-Armour Mech 55 m).
- Duel, 40 kali per baris, sebelum dan sesudahnya (menang untuk unit yang pertama):

| Duel | Sendirian | Ditemani satu regu di tiap pihak |
| --- | --- | --- |
| Heavy Tank F2 lawan Heavy Tank F1 | 100 % -> 5 % | 73 % -> 73 % |
| Heavy Tank F2 lawan 2 Medium Tank | 100 % -> 60 % | 88 % -> 90 % |
| Tank Destroyer F1 lawan Medium Tank F2 | 0 % -> 0 % | 35 % -> 33 % |
| 3 Heavy Tank Destroyer lawan 2 Main Battle Tank | 80 % -> 23 % | 38 % -> 10 % |
| Anti-Armour Mech lawan Heavy Tank F1 | 80 % -> 0 % | 35 % -> 25 % |
| 3 Anti-Armour Mech lawan 2 Siege Tank | 45 % -> 18 % | 33 % -> 10 % |

- Laga AI 14 menit di Cinder Reach, satu kali masing-masing: tidak ada error, artileri tetap mendapat sasaran (jarak rata-rata 112 m), dan 45 % damage tank destroyer masih datang dari jarak lebih dari 36 m (dulu 75 %).
- Tahap Unity dan simulasi yang menaruh sasaran lebih jauh dari 35 m sudah disesuaikan: `tankberatf2`, tahap tank F1 lama, dan `uji_tembus.lua` (di sana sekarang ada regu yang melihatkan).

# Model musuh yang tertinggal di tepi kabut

**Tanggal:** 30 Desember 2026

Laporan user: waktu kabutnya didekati, model musuh tertinggal dan nyangkut, padahal musuhnya tidak di situ.

- **Sebabnya di Unity, bukan di simulasi.** Waktu satu unit hilang dari pandangan, modelnya ditahan 0,25 detik, siapa tahu itu kematian dan ledakannya baru menyusul. Catatannya satu per nomor unit. Kalau unit yang sama muncul lagi lalu hilang lagi dalam 0,25 detik itu, catatan kedua menimpa yang pertama, jadi model pertama tidak pernah dihapus dan berdiri di sana sampai laganya selesai.
- **Seberapa sering:** dua laga AI tanpa layar (12 menit, dihitung dari kedua pihak): musuh hilang secepat itu 3 dan 0 kali di Cinder Reach, 0 dan 1 kali di Green Peak. Di kecepatan main yang lebih tinggi lebih sering, karena 0,25 detiknya memakai jam asli. Yang kena kendaraan, robot, dan bangunan. Regu cuma terlihat dobel paling lama 1,5 detik.
- **Obatnya** (`Faction2Match.cs`): catatannya satu per model (`leaving` jadi daftar), dan model lama langsung dibuang begitu unitnya muncul lagi (`ComeBack`), jadi tidak pernah ada dua. Regu ikut.
- **Uji:** `unity.py kabut` membuat empat musuh keluar-masuk kabut 30 kali dalam 2 detik, lalu hilang. Di kode lama tertinggal 14 sampai 15 model per musuh. Sesudahnya tidak ada yang tertinggal, tidak ada yang dobel, dan yang hancur tepat sesudah muncul lagi juga hilang bersih.
- Setiap tahap Unity sekarang ditutup dengan cek yang sama (`TestStray`): model tanpa unit di peta dihitung sebagai error.

# Rocket Artillery F2 "257"

**Tanggal:** 30 Desember 2026

Truk roket baru untuk Vehicle Factory T2 F2 (`artileri_roket_t2_f2`), dari `blender-assets/rocket-artillery-257`. Dia jalan dengan kotak tertutup. Waktu menembak kotaknya terangkat, memutar ke sasaran, dan membuka pintunya, sementara truknya diam.

- **Simulasi:** `sim.py Tools/ceklis/uji_roket.lua artileri_roket_t2_f2 150`, 14 tempat (delapan arah dan jarak, tiga lereng, dan perintah yang datang di tengah salvo): semuanya lolos. Roket pertama keluar 2,1 detik setelah perintah kalau sasarannya di depan, 2,7 detik di samping, 3,9 detik di belakang. Tiap roket keluar dari tabungnya sendiri. Badan truk tidak ikut memutar. Musuh di bawah 30 m tidak ditembak.
- Roketnya jatuh paling jauh 9,6 m dari titik bidik di jarak 32 m, sampai 27 m di jarak 190 m.
- `keluar`, `lift`, dan `rumah` lolos. `duel` menang 1 % (yang lama 3 %): artileri memang tidak dibuat untuk duel tanpa pengintai.
- **Data:** dari seluruh daftar unit dan senjata cuma `artileri_roket_t2_f2` dan senjatanya yang berubah.
- **Unity, tahap `roketf2`:** 16.494 segitiga, tekstur 4096 tanpa kompresi. Sudut meja, lengan, kotak, dan kedua pintunya selisih paling besar 2,1° (rata-rata 0,11°) dari demo Blender sepanjang salvo. Dua salvo berturut-turut berisi 12 roket, jeda 0,2 detik, jarak antar salvo tepat 20 detik. Disuruh jalan, kotaknya tertutup lagi dalam 2,8 detik. Bannya 0 sampai 1 cm dari tanah.
- **`vehiclet2:lift:artileri_roket_t2_f2`:** rata dengan lift, 2,29 m dari dinding poros, dan pintunya baru membuka sesudah truknya jadi.
- Dua truk di belakang satu regu, lawan dua Medium Tank dan satu regu di jarak 68 m: satu salvo menghabisi regunya, kedua tank selamat.
- **AI** (`uji_ai_t2.lua`, dua truk per tim sejak menit pertama, 12 menit): di Green Peak 8 truk menembakkan 789 roket, di Cinder Reach 8 truk 726 roket, 3 hancur dari 16. Yang dibuat AI sendiri baru keluar sesudah menit 7.

# Artileri menembak lewat atap

**Tanggal:** 30 Desember 2026

Ketahuan waktu menguji Rocket Artillery "257" di Cinder Reach: artileri maju mendekati musuhnya, padahal rumah di depannya jauh di bawah lintasan pelurunya.

- **Sebab pertama, di engine:** aturan "rumah menahan peluru" memeriksa lengkung hitungan engine sendiri, yang nyaris datar (puncaknya 3 m di jarak 100 m). Lintasan aslinya dibuat Lua dan puncaknya 13 m. Sekarang sudut aslinya diberikan ke engine lewat `solids_lob` (`engine-exp12`).
- **Sebab kedua, di semua peta:** Light dan Medium Artillery F1 tidak pernah menembak kalau berdiri di lereng yang miring ke samping ±8°. Mereka tanpa turret, jadi larasnya yang terangkat melenceng 7,4 sampai 9,8° dari sasaran, sedangkan `recoil_aim_gate.lua` cuma menerima 7°. Sekarang yang diperiksa arah badannya. Pelurunya tetap terbang lurus ke sasaran, tapi dari dekat larasnya masih kelihatan melenceng.
- **Uji:** `sim.py Tools/ceklis/uji_lewat_atap.lua semua 80 peta=cinderreach`, tujuh jenis artileri di 42 tempat di balik rumah. Dulu 9 yang menembak dari tempatnya, sisanya jalan sampai 80 m. Sekarang 41. Peluncur roket baru: 16 dari 16. `uji_penghalang.lua` tetap 0 peluru menembus tembok di 41 tempat. Laga AI 12 menit di Green Peak identik sebelum dan sesudahnya. Di Cinder Reach peluncur roket yang jalan terus padahal ada musuh terlihat dalam jangkauan turun dari 590 ke 174 detik.
