# UI di lapangan perang

Semua yang melayang di atas unit atau tergambar di tanah: bar darah, lencana regu, tanda unit yang dipilih, sasaran, garis perintah, grup, dan alarm. Permintaan user 2026-12-26. Bentuk dan angkanya usulan Claude.

## Kapan muncul

| Tanda | Kapan |
|---|---|
| Lencana regu (pelat warna tim, lambang senjata, satu ruas bar per prajurit) | Selalu, punya sendiri dan musuh |
| Bar darah unit dan bangunan | Kalau rusak, dipilih, disorot, atau Alt ditahan. Di Settings bisa dibuat selalu tampil |
| Lencana unit tunggal (bentuk unitnya sendiri) | Kalau dipilih atau disorot, sampai jarak kamera 60 |
| Bangunan yang sedang dibangun | Bar biru dan persennya |
| Pabrik yang bekerja | Lambang unit yang dibuat, kemajuannya, dan sisa pesanan (×N) |
| Nama, jumlah prajurit, dan darah | Setelah kursor diam ¼ detik di atas unit |
| Angka kecil di kiri | Nomor grup |
| Kotak kecil oranye di bawah bar | Sisa roket regu bazooka |
| Garis biru muda di bawah bar | Isi ulang senjata yang butuh 3 detik lebih |
| Garis kuning di bawah bar | Kru senapan mesin sedang memasang senjatanya |

Warna bar: hijau di atas 55 %, kuning di atas 28 %, oranye di bawahnya. Musuh selalu merah. Bagian pucat yang menyusul turun memperlihatkan besarnya kerusakan barusan.

Dari kamera jauh modelnya hilang di balik ikon strategis, jadi yang tersisa cuma bar tipis di bawah ikonnya.

## Di tanah

- **Dipilih**: cincin hijau di tiap prajurit dan robot, bingkai dengan tanda arah depan di kendaraan, sudut siku di bangunan.
- **Disorot**: garis putih tipis. Musuh merah.
- **Sasaran**: lingkaran merah berputar di musuh yang disuruh serang, biru untuk unit yang dijaga atau diperbaiki.
- **Perintah**: garis putus-putus yang berjalan ke tujuannya, warnanya per jenis perintah.

## Klik dan tombol

- Klik lencana sama dengan klik unitnya, termasuk klik kanan untuk menyerang.
- Klik dua kali atau Ctrl+klik memilih semua unit sejenis di layar.
- Ctrl+1 sampai 9 membuat grup, Shift+angka menambah, angka memilih, dan angka dua kali pindah ke sana.
- Unit yang diserang di luar layar memunculkan pelat merah dengan panah di tepi layar, dan lingkaran merah di peta kecil. Klik pelatnya atau tekan Spasi untuk melihatnya.
- Kursor jadi bidikan di atas musuh kalau yang dipilih bersenjata.

## Peta kecil

Titik unit, kotak kamera, alarm, dan klik memakai arah yang sama dengan gambar petanya: utara di atas, sama seperti layar waktu pertandingan dimulai. Sampai 2026-12-26 semuanya terbalik atas-bawah terhadap gambarnya, karena di Recoil z = 0 ada di atas. Tahap uji `hud` membandingkan letak Command Core di peta kecil dengan titik mulainya di menu.

## Berkas

| Berkas | Isi |
|---|---|
| `Tools/build_badges.py` | Menggambar lambang semua unit dari modelnya sendiri ke `Resources/Faction2/Badges.png` dan `Badges.json` (8 detik) |
| `Assets/Scripts/Faction2MatchOverlay.cs` | Aturannya: siapa menampilkan apa, sorot, grup, alarm |
| `Assets/Scripts/BattleOverlay.cs` | Menggambar lencana dan bar di layar: satu elemen UI Toolkit di bawah panel, satu panggilan gambar |
| `Assets/Scripts/GroundMarks.cs`, `GroundMark.shader` | Menggambar tanda di tanah dalam satu mesh |
| `Assets/Scripts/RangeRings.cs` | Lingkaran jarak tembak |
| `Tools/recoil_unity_faction2.lua` | Kabar dari simulasi: `PROD` (isi pabrik), `LOAD` (isi ulang), kolom kelima `PATHS` (unit yang dituju) |

`Badges.png` tidak masuk git, sama seperti gambar lain. Setiap model baru atau yang berubah: jalankan `python -X utf8 Tools/build_badges.py`. Ceklisnya (`lambang`) memberi tahu kalau lupa.

Regu memakai lambang senjatanya. Regu baru didaftarkan di `SQUADS` dan potongan senjatanya di `GUNS` di alat itu.

## Uji

`python -X utf8 Tools/ceklis/unity.py lapangan` (±3 menit). Bagiannya: `klik`, `adegan`, `alarm`, `geser`, `film`, `beban`. Tombol perintah dan peta kecil diuji tahap `orders` dan `hud`, halaman Settings tahap `mainmenu`.
