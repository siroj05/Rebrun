# Rebrun (Recoil Brain Unity)

Experimental RTS: **Unity draws, Recoil thinks.** Unity 6 (URP) renders the battlefield, UI and effects; the
[Recoil engine](https://github.com/beyond-all-reason/RecoilEngine) runs headless as the simulation "brain":
units, weapons, economy, enemy AI and pathfinding. The two talk over a local TCP socket (Lua bridge in
`Tools/recoil_unity_faction2.lua`, C# side in `Assets/Scripts/RecoilMoveSession.cs` and `Faction2Match.cs`).

## Layout

| Folder | What |
|---|---|
| `Assets/Scripts` | Game code: match, camera, effects, UI, map kit, Recoil session |
| `Assets/Resources` | Shaders, map data (heights, layers, flora placement), UI |
| `Assets/Editor` | Build script (`RTS > Build Windows Player`) |
| `Tools` | Python + Lua: Recoil game preparation, map compile, packaging, installer |
| `docs` | Notes and hand-over documents |

Not in git: `Library`, `Build`, `Logs`, the packaged engine (`Assets/StreamingAssets/Recoil`) and all art
assets (models, textures, sounds, fonts), which are distributed separately.

## Requirements

- Unity 6000.6.7f1
- Python 3 (development only: match preparation and packaging)
- The Recoil engine 2026.09.03 and the v3 game folder next to this project (`../rts-pc-v3`)
- The art asset pack copied into `Assets`

## Build a standalone game / installer

1. `python Tools/package_recoil_release.py` puts the engine, the prepared game and compiled maps into
   `Assets/StreamingAssets/Recoil`. Run it again after changing maps or Recoil Lua. While the source of the modified engine
   is not public, add `lokal`: a build for this PC only, which the installer refuses.
2. Unity: `RTS > Build Windows Player` (or batch `-executeMethod Rts.Ui.EditorTools.BuildPlayer.Windows`) →
   `Build/Windows`.
3. Check: `Build/Windows/experimental.exe -smoketest` starts a match, moves a unit and quits with code 0.
4. Installer: `ISCC.exe Tools/installer.iss` (Inno Setup 6) → `Build/Installer`.

## Licence

All rights reserved, see `LICENSE`. Third-party parts (Recoil is GPL) are listed in `THIRD_PARTY_NOTICES.md`.
