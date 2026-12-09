# MCP server peta (`Tools/map_mcp.py`)

Server MCP (stdio, Python) supaya AI (Claude Code, Codex, dll.) bisa membuat peta map-editor tanpa membuka Unity. Hasilnya sama dengan yang ditulis editor Unity di `Assets/Resources/PathTest/<key>/` (Map.json, Splat1/2.png, Instances.bytes, Ground.jpg) ditambah `RtsUi/Maps/<key>.jpg`. Peta hasilnya bisa dibuka di editor, dikompilasi untuk Recoil, dan dites dengan `Tools/test_map.py`.

## Pasang

- **Claude Code:** sudah terdaftar di `.mcp.json` (root `experimental`). Buka sesi baru di folder ini, lalu setujui server `rebrun-map`.
- **Codex** (`~/.codex/config.toml`):
  ```toml
  [mcp_servers.rebrun-map]
  command = "python"
  args = ["D:/code/GAME DEV/experimental/Tools/map_mcp.py"]
  ```
- Kebutuhan: Python 3.12 dengan `mcp`, `numpy`, dan `Pillow`. Server tidak memakai scipy.

## Tool

| Tool | Fungsi |
|---|---|
| `map_guide` | Aturan, koordinat, lapisan, kit flora, target desain. Panggil pertama kali. |
| `list_maps` / `load_map` / `new_map` | Daftar peta, buka peta editor yang ada, buat peta baru (512/768/1024 m, simetri `none`/`rotate`/`mirror_x`/`mirror_z`). |
| `sculpt` | Daftar operasi tinggi: noise, raise, plateau, flatten, ridge, ramp, road, smooth, terrace, offset, scale, clamp. |
| `paint` | Mengecat 8 lapisan: fill, circle, path (jalan), rule (lereng/tinggi/noise). |
| `set_starts` / `add_deposits` / `remove_deposits` | Posisi start dan deposit besi. Pasangan cermin ditambah otomatis, tanah di bawahnya diratakan. |
| `scatter_flora` / `clear_flora` | Pohon dan batu dengan kerapatan, pengelompokan (hutan), dan filter tinggi/lereng. |
| `validate` | Cek yang sama dengan tombol Cek di editor, ditambah tes keterjangkauan cepat (grid 4 m, lereng 28°, pohon). |
| `preview` | Gambar top-down `color`/`height`/`slope` dengan penanda start dan deposit. |
| `save` | Menulis file peta. `add_to_menu=True` hanya kalau user minta (menu sengaja cuma Green Peak). |
| `test_in_recoil` | Menjalankan `Tools/test_map.py` (Recoil headless, beberapa menit). |
| `undo` | Batalkan perubahan terakhir (maksimal 4 langkah). |

Koordinat dalam meter dari tengah peta: +x timur, +z utara (atas di preview). Kalau simetri aktif, setiap edit dicerminkan dan peta dijaga simetris persis.

## Batasan

- Hanya memakai kit yang sudah ada: 8 lapisan, 2 jenis alder, 4 jenis spruce, 5 batu. Belum ada air, prop, atau feature yang bisa di-reclaim.
- `validate` adalah perkiraan. Kepastian bisa-tidaknya dimainkan datang dari `test_in_recoil`.
- `save` menolak menimpa folder yang sudah ada kecuali `overwrite=True`, dan selalu menolak menimpa `puncak`, `galangan`, `wadi`, dan `pasir`.
