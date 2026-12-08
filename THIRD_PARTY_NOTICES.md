# Third-party notices

## Recoil engine (GPL-2.0-or-later)

The game simulation (units, weapons, economy, AI scripts, pathfinding) runs in the
[Recoil engine](https://github.com/beyond-all-reason/RecoilEngine) (`spring-headless.exe`) as a separate
process. Unity talks to it over a local TCP socket.

- The engine binaries are **not** in this repository. `Tools/package_recoil_release.py` copies them into
  `Assets/StreamingAssets/Recoil/` (ignored by git) before a build.
- Recoil is licensed under the GNU General Public License, version 2 or later. When a build or installer that
  contains the engine is distributed, the engine's licence text and its source must be offered with it:
  source: https://github.com/beyond-all-reason/RecoilEngine (version used: 2026.09.03).
- The engine ships with third-party libraries (SDL2, OpenAL, zlib, libpng, FreeType, DevIL and others) under
  their own licences; their notices come with the engine distribution.

Because the engine runs as its own program and is only driven over a socket, the licence of this repository's
own code is separate (see `LICENSE`).

## Unity

Built with Unity 6000.6 and the Universal Render Pipeline under the
[Unity Terms of Service](https://unity.com/legal/terms-of-service). Unity packages are fetched by the Package
Manager and are not stored in this repository.

## Barlow fonts (SIL Open Font License 1.1)

The in-match HUD uses Barlow Medium and Barlow Condensed Bold (Copyright 2017 The Barlow Project Authors,
https://github.com/jpt/barlow), licensed under the SIL Open Font License 1.1. The licence text ships next to the
fonts (`Assets/Resources/RtsUi/Hud/Fonts/OFL.txt`); like other art files they are not in this repository.

## Art assets

Models, textures, sounds and fonts are not in this repository and are distributed separately.
