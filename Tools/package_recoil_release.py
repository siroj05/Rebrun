"""Package Recoil for a standalone build: engine + prepared Faction II game + compiled maps.

Run once on the development PC before building the player (no Python on the player's PC):
    python Tools/package_recoil_release.py [map keys...]      (default: every map in RtsUi/Maps.json)
    python Tools/package_recoil_release.py lokal [map keys...]  (a build for this PC only, see LOCAL_NOTICE)
Output: Assets/StreamingAssets/Recoil (read-only at run time). RecoilMoveSession writes start.txt and
bridge.cfg per match into a write folder under the user's local app data. Port, token, playable depth and
spectator go in through MODOPTIONS; the scenario (iron fields, starts) is picked by the skenario modoption.
"""
import json
import re
import shutil
import sys

from prepare_recoil_live import prepare
from test_recoil_paths import ENGINE, FORK_ENGINE, PROJECT, WORK, map_dimensions

# GPL (user decision 2026-12-21, option A): the release ships our Recoil fork, so its source must be public. Fill in
# the public repository of the fork (branch experimental) before packaging it; the script refuses otherwise.
FORK_SOURCE_URL = ""
# The GPL asks for the source once the program is handed to somebody else, so a build that stays on the developer's PC
# may be made before that. "lokal" on the command line says so and marks the package; Tools/installer.iss refuses it.
LOCAL_MARK = "LOCAL-BUILD-DO-NOT-SHARE.txt"
LOCAL_NOTICE = """Local test build. Do not give this folder, the game or an installer made from it to anybody else.

It contains a modified build of the Recoil engine (GNU General Public License v2 or later) whose source code is not
public yet. Publish the source first (docs/serah-terima-cpp-recoil.md), fill in FORK_SOURCE_URL in
Tools/package_recoil_release.py and package again without "lokal".
"""
SOURCE_NOTICE = """This game runs on a modified build of the Recoil engine (spring-headless.exe and its files in this folder).
Recoil is free software under the GNU General Public License v2 or later; see doc/ for the license texts and AUTHORS.

Source code of this modified engine (branch "experimental"):
    {url}
Upstream Recoil: https://github.com/beyond-all-reason/RecoilEngine
"""

OUT = PROJECT / "Assets/StreamingAssets/Recoil"
ENGINE_FOLDERS = ("base", "fonts", "AI/Interfaces", "AI/Skirmish/NullAI", "doc")  # doc: GPL texts, AUTHORS

CONFIG_LUA = """-- Release build: the session values come from the start script's MODOPTIONS.
local options = Spring.GetModOptions and Spring.GetModOptions() or {}
return {
    port = tonumber(options.unity_port),
    token = options.unity_token,
    playableZ = tonumber(options.unity_playablez),
    spectator = options.unity_spectator == "1",
}
"""


def map_keys():
    maps = json.loads((PROJECT / "Assets/Resources/RtsUi/Maps.json").read_text(encoding="utf-8-sig"))["maps"]
    return [m["key"] for m in maps]


def main(keys, local=False):
    keys = keys or map_keys()
    fork = ENGINE.resolve() == FORK_ENGINE.resolve()
    if fork and not FORK_SOURCE_URL and not local:
        raise SystemExit("The fork engine is GPL: set FORK_SOURCE_URL (public repository of recoil-fork) first.")
    if OUT.exists():
        shutil.rmtree(OUT)
    OUT.mkdir(parents=True)
    # Engine: the headless binary, its DLLs and the data folders the session copies used.
    shutil.copy2(ENGINE / "spring-headless.exe", OUT)
    shutil.copy2(ENGINE / "README-SDL.txt", OUT)
    for dll in ENGINE.glob("*.dll"):
        shutil.copy2(dll, OUT)
    for folder in ENGINE_FOLDERS:
        shutil.copytree(ENGINE / folder, OUT / folder)
    (OUT / "maps").mkdir()
    if fork and FORK_SOURCE_URL:
        (OUT / "RECOIL-SOURCE.txt").write_text(SOURCE_NOTICE.format(url=FORK_SOURCE_URL), encoding="utf-8")
    elif fork:
        (OUT / LOCAL_MARK).write_text(LOCAL_NOTICE, encoding="utf-8")

    scenarios, catalogue = {}, {}
    for index, key in enumerate(keys):
        port = 900 + index
        print(f"MAP {key}", flush=True)
        prepare(port, "release", False, map_key=key, faction2=True)
        session = WORK / f"recoil-live-{port}"
        if index == 0:
            shutil.copytree(session / "games", OUT / "games")
        shutil.copy2(session / "maps/open.sdz", OUT / "maps" / f"{key}.sdz")
        scenario = (session / "games/RTSPC.sdd/gamedata/skenario.lua").read_text(encoding="utf-8")
        start = (session / "start.txt").read_text(encoding="ascii")
        (OUT / f"start-{key}.txt").write_text(start, encoding="ascii")
        folder = PROJECT / "Assets/Resources/PathTest" / key
        config = json.loads((folder / "Map.json").read_text(encoding="utf-8")) if (folder / "Map.json").is_file() else None
        if config is None:
            raise SystemExit(f"Map.json missing for {key}")
        # The session was prepared for 1 vs 1, so its skenario.lua has only two starts. Keep every start of the map;
        # skenario.lua below keeps as many as there are teams (bug user 2026-12-10: "WATCH AI 2 VS 2" played 1 vs 1).
        awal = config.get("awal", [])
        if len(awal) > 2:
            full = ", ".join(f"{{hadap = {e['hadap']}, insinyur = {{{e['insinyur'][0]},{e['insinyur'][1]}}}}}" for e in awal)
            scenario, count = re.subn(r"awal = \{.*\},\n", lambda _: f"awal = {{{full}}},\n", scenario, count=1)
            assert count == 1, f"skenario.lua for {key} has no awal line"
        scenarios[key] = scenario
        _, _, depth = map_dimensions(config)
        catalogue[key] = {"playableZ": depth * 8, "start": f"start-{key}.txt"}

    game = OUT / "games/RTSPC.sdd"
    # One game for every map: the skenario modoption picks the map's iron fields and starts.
    body = ",\n".join(f'    ["{key}"] = (function()\n{text.strip()}\nend)()' for key, text in scenarios.items())
    (game / "gamedata/skenario.lua").write_text(
        f"local all = {{\n{body}\n}}\n"
        "local key = Spring.GetModOptions and (Spring.GetModOptions() or {}).skenario\n"
        f'local aturan = all[key] or all["{keys[0]}"]\n'
        "-- One start per team (Gaia excluded): 1 vs 1 uses the first two, 2 vs 2 all four.\n"
        "local teams = Spring.GetTeamList and #Spring.GetTeamList() - 1\n"
        "if teams and teams >= 2 and teams < #aturan.awal then\n"
        "    for i = #aturan.awal, teams + 1, -1 do aturan.awal[i] = nil end\n"
        "end\n"
        "return aturan\n", encoding="utf-8")
    (game / "LuaUI/unity_config.lua").write_text(CONFIG_LUA, encoding="utf-8")
    (OUT / "maps.json").write_text(json.dumps(catalogue, indent=1), encoding="utf-8")
    size = sum(f.stat().st_size for f in OUT.rglob("*") if f.is_file())
    print(f"DONE {len(keys)} map(s), {size / 1e6:.0f} MB in {OUT}", flush=True)


if __name__ == "__main__":
    main([a for a in sys.argv[1:] if a != "lokal"], local="lokal" in sys.argv[1:])
