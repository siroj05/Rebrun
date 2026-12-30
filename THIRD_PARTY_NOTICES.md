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

## Sound effects (CC0 and public domain)

Every sound effect is built by `Tools/suara/` from free recordings; the clips are art files and are not in this
repository. No recording needs attribution, but thanks are due:

- USC Gold, Red and Sunset Editorial sound effects libraries, CC0 1.0:
  https://archive.org/details/sound-effect-libraries-red-gold-sunset-editorial
- The Free Firearm Sound Effects Library by Still North Media, CC0 1.0:
  https://archive.org/details/the-free-firearm-sound-effects-library-by-still-north-media
- FSD50K (only its CC0 1.0 clips, uploaded to Freesound by qubodup, ldezem, ReadeOnly, kingsrow, Adam_N, williew705,
  13FPanska_Sychra_Petr, Bidone, HolyMatt123, isbeorn, islandan, j1987, kyles, Lizardhood, lmbubec, mephisto_egmont,
  nielstii, scoffo, StormKat32, trouxel, waxsocks, weaveofkev and Zovex):
  https://zenodo.org/records/4060432
- Nature recordings of Rocky Mountain National Park, U.S. National Park Service, public domain:
  https://www.nps.gov/romo/learn/photosmultimedia/soundlibrary.htm
- The railgun: test firing filmed by the U.S. Office of Naval Research, public domain:
  https://www.dvidshub.net/video/144231/bae-railgun-distro
  and three Freesound clips, CC0 1.0: 162260 by qubodup, 410559 by MichelleGrobler, 396240 by weaveofkev

## Art assets

Models, textures, sounds and fonts are not in this repository and are distributed separately.

The Faction II Light Artillery is an original 3D model based on the "155" tank drawing by Patrick Wagesreither, who
gave permission on 2026-12-23 to use the design in this game as long as the game is free and credits the artist by name.

The Faction II Light Tank is an original 3D model based on the drawing "Special Block 01 / Prototype B-Tank" by the same
artist, Patrick Wagesreither.

The Faction II Anti-Swarm Robot is an original 3D model based on the drawing "Magnum Bockgrunt" by the same artist,
Patrick Wagesreither.

The Faction II Rail Skirmisher is an original 3D model based on the drawing "Cubelander Railman" by the same artist,
Patrick Wagesreither.

The Faction II Infantry Squad is an original 3D model based on the "Block Grunts, Set A" concept drawings by the same
artist, Patrick Wagesreither.

The soldiers with the four-tube launcher of the Faction II Anti-Armour Squad are an original 3D model based on the
drawing "Ballsplitter BS1" by the same artist, Patrick Wagesreither.

The machine gun of the Faction II Machine Gun Team is an original 3D model based on the drawing "Spheregrinder BMG" by
the same artist, Patrick Wagesreither.

The Faction II Heavy Robot is an original 3D model based on the drawing "Block Armored Catso" by the same artist,
Patrick Wagesreither.

The ground, buildings, props and plants of the map Cinder Reach are original models. Their pictures are made from photo
textures and scanned plants by Poly Haven, CC0 1.0 (https://polyhaven.com):

- Textures: aerial_grass_rock, aerial_mud_1, bark_brown_02, brown_mud_02, brown_mud_03, burned_ground_01,
  clay_roof_tiles_03, cobblestone_01, concrete_debris, concrete_wall_008, dark_planks, defense_wall, dirt_aerial_02,
  excavated_soil_wall, factory_brick, farm_soil, forest_leaves_02, forrest_ground_01, green_metal_rust, hessian_230,
  leafy_grass, medieval_blocks_02, medieval_red_brick, old_stone_wall, plastered_wall_03, reed_roof_04, rocks_ground_01,
  roof_slates_02, rough_plaster_broken, rough_wood, rusty_metal_02, sandstone_blocks_05, snow_02, weathered_brown_planks,
  withered_grass, worn_corrugated_iron
- Plants: dry_branches_medium_01, fern_02, fir_sapling_medium, grass_medium_01, grass_medium_02, nettle_plant,
  searsia_lucida, shrub_02, shrub_03, wild_rooibos_bush
