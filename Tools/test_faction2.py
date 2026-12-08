"""Exercise the full Faction II roster and production via the Unity protocol."""
import argparse
import socket
import subprocess
import time
import uuid

from prepare_recoil_live import PRODUCTION_IRON, prepare
from test_recoil_paths import ENGINE, PROJECT, WORK


def run_production(conn, pipe):
    factories = {"pabrik_kendaraan_f2": (600, 1040), "pabrik_robot_f2": (605, 1280)}
    # Count the extra Engineer Tank produced by the factory instead of the starting one.
    completed = {}
    definitions = {}
    keys = {}
    commands = {}
    frame = phase = expected_cost = 0
    deadline = time.monotonic() + 70

    def build(builder, target, x=0, z=0):
        print(f"Queued {definitions[target][0]} at simulation frame {frame}", flush=True)
        conn.sendall(f"BUILD {builder} {target} {x} {z}\n".encode())

    while time.monotonic() < deadline:
        raw = pipe.readline().decode().strip()
        if not raw:
            break
        kind, *fields = raw.split("|")
        if kind == "FRAME":
            frame = int(fields[0])
        elif kind == "DEF":
            number, key, _, _, iron, _, options = fields
            definitions[number] = (key, float(iron), options.split(",") if options else [])
            keys[key] = number
        elif kind == "BANK":
            bank = float(fields[0])
            if phase > 0:
                assert bank <= last_bank + 0.05, f"Iron income appeared: {last_bank} -> {bank}"
            last_bank = bank
        elif kind == "NOTICE":
            raise AssertionError(raw)
        elif kind == "TEST_AI":
            raise AssertionError("The opposing AI built a structure during the production test.")
        elif kind == "UNIT" and fields[2] == "0" and fields[1] in definitions and float(fields[-1]) == 1:
            unit, number = fields[:2]
            key = definitions[number][0]
            completed.setdefault(key, set()).add(unit)
        elif kind == "END":
            engineer = completed.get("tank_insinyur_f2")
            if phase == 0 and engineer:
                assert abs(bank - PRODUCTION_IRON) < 0.05, bank
                builder = next(iter(engineer))
                options = definitions[keys["tank_insinyur_f2"]][2]
                assert not {keys.get("ekstraktor_besi"), keys.get("konverter_besi_f2")} & set(options)
                for key, (x, z) in factories.items():
                    target = keys[key]
                    build(builder, target, x, z)
                    expected_cost += definitions[target][1]
                phase = 1
            for key in factories:
                if phase == 0 or key in commands or not completed.get(key):
                    continue
                builder = next(iter(completed[key]))
                for target in definitions[keys[key]][2]:
                    product, cost, _ = definitions[target]
                    commands.setdefault(key, set()).add(product)
                    build(builder, target)
                    expected_cost += cost
            if commands.keys() != factories.keys():
                continue
            products = set().union(*commands.values())
            assert len(products) == 12, f"Expected all 12 Faction II products, got {sorted(products)}"
            if not products <= completed.keys() or len(completed["tank_insinyur_f2"]) < 2:
                continue
            if abs(bank - (PRODUCTION_IRON - expected_cost)) > 1:
                continue
            print(f"{len(products)} unit types completed in {frame / 30:.1f} simulated seconds; "
                  f"iron {PRODUCTION_IRON:.0f} -> {bank:.1f}, matching native costs of {expected_cost:.0f}.", flush=True)
            conn.sendall(b"QUIT\n")
            return
    raise RuntimeError(f"Production did not complete at frame {frame}: {completed}; {commands}")


def run_iron(conn, pipe):
    definitions, deposits = {}, {}
    frame = phase = 0
    previous_metal = last_metal = 0
    target = baseline = None
    deadline = time.monotonic() + 55
    while time.monotonic() < deadline:
        line = pipe.readline().decode().strip()
        if not line:
            break
        kind, *fields = line.split("|")
        if kind == "DEF":
            definitions[fields[1]] = fields[0]
        elif kind == "DEPOSIT":
            deposits[fields[0]] = tuple(map(float, (fields[1], fields[3])))
        elif kind == "FRAME":
            frame = int(fields[0])
        elif kind == "BANK":
            last_metal, rate = float(fields[0]), float(fields[2])
        elif kind == "UNIT":
            if fields[2] != "0":
                continue
            if fields[1] == definitions["tank_insinyur_f2"] and phase == 0 and frame >= 45:
                engineer = fields[0]
                extractor = definitions["ekstraktor_besi"]
                assert len(deposits) == 12, deposits
                target = deposits["2"]
                baseline = rate
                conn.sendall(f"BUILD {engineer} {extractor} 600 1040\n".encode())
                phase = 1
            elif fields[1] == definitions["ekstraktor_besi"]:
                assert phase >= 2, "The off-deposit order built an extractor."
                actual = float(fields[3]), float(fields[5])
                assert actual == target, (actual, target)
                if float(fields[-1]) == 1 and phase == 2:
                    previous_metal = last_metal
                    placed_frame = frame
                    conn.sendall(f"BUILD {engineer} {extractor} {target[0]} {target[1]}\n".encode())
                    phase = 3
        elif kind == "NOTICE" and phase == 1:
            assert fields[0] == "Place the Iron Extractor on an iron deposit.", line
            # Aim just beside the center and require the actual unit to land at Recoil's snapped coordinates.
            conn.sendall(f"BUILD {engineer} {extractor} {target[0]+20} {target[1]+4}\n".encode())
            phase = 2
        elif kind == "NOTICE" and phase == 3:
            assert fields[0] == "This iron deposit is occupied.", line
            phase = 4
        elif kind == "END" and phase == 4 and frame - placed_frame >= 90:
            assert abs(rate - baseline - 2.5) < 0.05 and last_metal > previous_metal + 6, (baseline, rate, previous_metal, last_metal)
            print(f"Iron Extractor completed at {target}. Iron income: {baseline} -> {rate}/s. "
                  f"Stock rose {previous_metal} -> {last_metal}. Off-site and duplicate orders rejected.", flush=True)
            conn.sendall(b"QUIT\n")
            return
    raise RuntimeError(f"Iron test did not complete at frame {frame}, phase {phase}, deposits {deposits}.")


def run(roster_only=False, production_test=False, iron_test=False):
    with socket.create_server(("127.0.0.1", 0)) as server:
        port, token = server.getsockname()[1], uuid.uuid4().hex
        prepare(port, token, False, faction2=True, production_test=production_test)
        work = WORK / f"recoil-live-{port}"
        print(work, flush=True)
        start = work / "start.txt"
        start.write_text(start.read_text().replace("GameStartDelay=0;", "GameStartDelay=0;MinSpeed=10;MaxSpeed=10;"))
        if iron_test:
            start.write_text(start.read_text().replace("lawanuji=1;", "lawanuji=0;"))
        script = work / "games/RTSPC.sdd/LuaUI/main.lua"
        probe = work / "games/RTSPC.sdd/LuaRules/Gadgets/faction2_test.lua"
        probe.write_text("""
function gadget:GetInfo() return {name="Faction II Test Probe", enabled=true} end
if not gadgetHandler:IsSyncedCode() then return end
function gadget:UnitFinished(unit, def, team)
    if team == 1 then
        local name = UnitDefs[def].name
        if name == "pabrik_kendaraan_f2" or name == "pabrik_robot_f2" or name == "ekstraktor_besi" or name == "pompa_minyak" then
            Spring.SetGameRulesParam("unity_test_ai_built", 1)
        end
    end
end
""", encoding="utf-8")
        if production_test:
            with probe.open("a", encoding="utf-8") as stream:
                stream.write("""
function gadget:Initialize()
    local scenario = VFS.Include("gamedata/skenario.lua")
    assert(#scenario.ladang == 0, "Iron deposits are present")
end
""")
        if roster_only:
            with probe.open("a", encoding="utf-8") as stream:
                stream.write("""
function gadget:GameFrame(frame)
    if frame ~= 30 then return end
    local index = 0
    for _, def in ipairs(UnitDefs) do
        if def.customParams.fraksi == "2" or def.name == "ekstraktor_besi" or def.name == "pompa_minyak" or def.name == "radar" then
            local x, z = 215 + (index%4)*185, 300 + math.floor(index/4)*190
            assert(Spring.CreateUnit(def.name, x, Spring.GetGroundHeight(x, z), z, 1, 0), def.name)
            index = index + 1
        end
    end
    local light = "tank_ringan_f2"
    local ax, bx, z = 692, 892, 1390
    local a = assert(Spring.CreateUnit(light, ax, Spring.GetGroundHeight(ax,z), z, 1, 0))
    local b = assert(Spring.CreateUnit(light, bx, Spring.GetGroundHeight(bx,z), z, 3, 1))
    Spring.GiveOrderToUnit(a, CMD.ATTACK, {b}, 0)
    Spring.GiveOrderToUnit(b, CMD.ATTACK, {a}, 0)
end
""")
        with script.open("a", encoding="utf-8") as stream:
            stream.write("""
local original = Update
local accelerated
local tested
function Update()
    original()
    if client and not accelerated then
        accelerated = true
        Spring.SendCommands("setspeed 10")
    end
    if client and not tested and sp.GetGameRulesParam("unity_test_ai_built") == 1 then
        tested = true
        send("TEST_AI")
    end
end
""")
        cmd = [ENGINE / "spring-headless.exe", "--config", work / "bridge.cfg", "--isolation",
               "--isolation-dir", work, "--write-dir", work, "--only-local", "--hidden", start]
        with (work / "commands.log").open("wb") as log, subprocess.Popen(cmd, cwd=work, stdout=log, stderr=subprocess.STDOUT) as process:
            try:
                server.settimeout(40)
                conn, _ = server.accept()
                with conn, conn.makefile("rb") as pipe:
                    conn.settimeout(15)
                    assert pipe.readline().decode().strip() == f"READY {token}"
                    if iron_test:
                        run_iron(conn, pipe)
                        return
                    if production_test:
                        run_production(conn, pipe)
                        return
                    defs, roster, progress = {}, {}, {}
                    army, positions = {}, {}
                    ai_built, hidden_frames = False, False
                    seen_all, saw_shot, saw_hit = False, False, False
                    start_x = None
                    order = 0
                    deadline = time.monotonic() + 58
                    while time.monotonic() < deadline:
                        raw = pipe.readline().decode().strip()
                        if not raw:
                            break
                        kind, *fields = raw.split("|")
                        if kind == "DEF":
                            key = fields[1]
                            models = PROJECT / "Assets/Resources/Faction2/Models"
                            assert (models / (key.replace("_", "-") + ".bytes")).is_file(), key
                            roster[key] = fields[0]
                            defs[fields[0]] = key
                        elif kind == "UNIT" and fields[1] in defs:
                            key = defs[fields[1]]
                            if fields[2] == "0":
                                army[key] = fields[0]
                                positions[key] = float(fields[3])
                                progress[key] = float(fields[-1])
                        elif kind == "TEST_AI":
                            ai_built = True
                        elif kind == "PIECE" and fields[-1] == "1":
                            hidden_frames = True
                        elif kind == "SHOT":
                            saw_shot = True
                        elif kind == "HIT":
                            saw_hit = True
                        elif kind == "NOTICE":
                            print(raw)
                        elif kind == "END" and roster_only:
                            seen_all |= len(roster) == 20 and roster.keys() <= army.keys()
                            if seen_all and saw_shot and saw_hit:
                                conn.sendall(b"QUIT\n")
                                print("All 20 entries reached the bridge. Live combat sent projectile and impact events.", flush=True)
                                return
                        elif kind == "END" and not roster_only and "tank_insinyur_f2" in army:
                            if order == 0:
                                assert {"inti_komando_f2","pabrik_robot_f2","pabrik_kendaraan_f2",
                                        "konverter_besi_f2","heavy_tank_f2","robot_anti_swarm_f2",
                                        "medium_artileri_f2","ekstraktor_besi","pompa_minyak","radar"} <= roster.keys()
                                print(f"Native roster ({len(roster)}): {', '.join(sorted(roster))}", flush=True)
                                conn.sendall(f"BUILD {army['tank_insinyur_f2']} {roster['pabrik_kendaraan_f2']} 600 1040\n".encode())
                                order = 1
                            elif order == 1 and progress.get("pabrik_kendaraan_f2") == 1:
                                conn.sendall(f"BUILD {army['pabrik_kendaraan_f2']} {roster['tank_ringan_f2']} 0 0\n".encode())
                                order = 2
                            elif order == 2 and progress.get("tank_ringan_f2") == 1:
                                start_x = positions["tank_ringan_f2"]
                                conn.sendall(f"FIGHT 1100 1260 {army['tank_ringan_f2']}\n".encode())
                                conn.sendall(f"BUILD {army['tank_insinyur_f2']} {roster['pabrik_robot_f2']} 605 1280\n".encode())
                                order = 3
                            elif order == 3 and progress.get("pabrik_robot_f2") == 1:
                                conn.sendall(f"BUILD {army['pabrik_robot_f2']} {roster['robot_infanteri_f2']} 0 0\n".encode())
                                order = 4
                            elif order == 4 and progress.get("robot_infanteri_f2") == 1 and ai_built:
                                assert positions["tank_ringan_f2"] > start_x + 40, positions
                                assert hidden_frames, "No native visibility state was relayed"
                                conn.sendall(b"QUIT\n")
                                print("Engineer built both factories; Light Tank and Infantry Robot produced; Attack Move and AI expansion verified.", flush=True)
                                return
                        if kind == "END":
                            army.clear()
                            positions.clear()
                            progress.clear()
                    raise RuntimeError(f"Test did not complete: production stage {order}, roster={seen_all}, "
                                       f"projectile={saw_shot}, impact={saw_hit}.")
            finally:
                if process.poll() is None:
                    process.terminate()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--roster", action="store_true", help="Verify every native model spawns and reaches the bridge.")
    mode.add_argument("--production-test", action="store_true", help="Produce every Faction II unit without iron income.")
    mode.add_argument("--iron-test", action="store_true", help="Check deposit placement and actual iron income.")
    args = parser.parse_args()
    run(args.roster, args.production_test, args.iron_test)
