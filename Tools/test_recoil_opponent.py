"""Check native Move, Attack Move and Expert tactics in both gate layouts."""
import re
import socket
import subprocess
import time
import uuid

from prepare_recoil_live import prepare
from test_recoil_paths import ENGINE, WORK

ORDER_PROBE = """
local announced, interrupted = {}, {}
local runOpponentFrame = gadget.GameFrame
function gadget:UnitCommand(unit, def, team, command)
    if command == CMD.FIGHT and not announced[team] then
        announced[team] = true
        Spring.Echo("TEST_NATIVE_FIGHT " .. team)
    end
end
function gadget:GameFrame(frame)
    runOpponentFrame(self, frame)
    if frame % 3 ~= 0 then return end
    for _, unit in ipairs(Spring.GetTeamUnits(0)) do
        local q = Spring.GetUnitCommands(unit, 2)
        if q[1] and q[1].id == CMD.ATTACK and q[2] and q[2].id == CMD.FIGHT and not interrupted[unit] then
            local x, _, z = Spring.GetUnitPosition(unit)
            interrupted[unit] = {x, z}
            Spring.Echo("TEST_FIGHT_ENGAGED " .. unit)
        elseif q[1] and q[1].id == CMD.FIGHT and interrupted[unit] then
            local x, _, z = Spring.GetUnitPosition(unit)
            local start = interrupted[unit]
            if (x - start[1])^2 + (z - start[2])^2 > 40^2 then
                interrupted[unit] = nil
                Spring.Echo("TEST_FIGHT_RESUMED " .. unit)
                Spring.SetGameRulesParam("test_fight_resumed", 1)
            end
        end
    end
end
"""


def run(closed, verb):
    with socket.create_server(("127.0.0.1", 0)) as listener:
        port = listener.getsockname()[1]
        token = uuid.uuid4().hex
        prepare(port, token, closed)
        work = WORK / f"recoil-live-{port}"
        print(work, flush=True)
        game = work / "games/RTSPC.sdd"
        # Extend the prepared copy so a later live session can overwrite the probe.
        with (game / "LuaRules/Gadgets/unity_opponent.lua").open("a", encoding="utf-8") as opponent:
            opponent.write(ORDER_PROBE)
        start = work / "start.txt"
        start.write_text(start.read_text().replace("GameStartDelay=0;", "GameStartDelay=0;MinSpeed=10;MaxSpeed=10;"))
        with (game / "LuaUI/main.lua").open("a") as bridge:
            bridge.write('\nlocal update = Update\nlocal sent = false\nfunction Update() update() if not sent and Spring.GetGameFrame()>0 then sent=true; Spring.SendCommands("setspeed 10") end end\n')
            bridge.write("""
local acceleratedUpdate = Update
local reported = false
function Update()
    acceleratedUpdate()
    if client and not reported and sp.GetGameRulesParam("test_fight_resumed") == 1 then
        reported = true
        publish("FIGHT_RESUMED")
    end
end
""")
        with (work / "commands.log").open("wb") as log, subprocess.Popen(
            [ENGINE / "spring-headless.exe", "--config", work / "bridge.cfg", "--isolation",
             "--isolation-dir", work, "--write-dir", work, "--only-local", "--nocolor", "--hidden", start],
            cwd=work, stdout=log, stderr=subprocess.STDOUT,
        ) as process:
            try:
                listener.settimeout(15)
                conn, _ = listener.accept()
                with conn, conn.makefile("rwb") as pipe:
                    conn.settimeout(10)
                    assert pipe.readline().decode().strip() == f"READY {token}"
                    results = {}
                    initial = {}
                    moved_after_loss = False
                    wait_for_resume = verb == "FIGHT" and not closed
                    resumed = not wait_for_resume
                    deadline = time.monotonic() + 40
                    while time.monotonic() < deadline:
                        line = pipe.readline().decode().strip()
                        if not line:
                            break
                        key, _, payload = line.partition(" ")
                        if key in ("STATE", "ENEMY"):
                            records = payload.split(";")
                            assert len(records) == 20
                            positions = [tuple(map(float, p.split(","))) if p != "-" else None for p in records]
                            assert all(p is None or (len(p) == 5 and 0 <= p[3] <= p[4] and p[4] > 0) for p in positions)
                            if any(p is not None and 0 < p[3] < p[4] for p in positions):
                                results["damaged"] = True
                            if key not in initial:
                                initial[key] = positions
                                assert all(p and (p[0] < 1536 if key == "STATE" else p[0] > 1536) for p in positions)
                                if len(initial) == 2:
                                    conn.sendall(f"{verb} 1 2350 1420\n".encode())
                            results[key] = positions
                            if key == "STATE" and resumed and not moved_after_loss and None in positions:
                                conn.sendall(b"MOVE 2 1000 1056\n")
                                moved_after_loss = True
                        elif key == "PLAN":
                            seq, *slots = payload.split(";")
                            results[f"order-{seq}"] = len(slots)
                            assert len(set(slots)) == len(slots)
                        elif key == "ERROR":
                            raise RuntimeError(payload)
                        elif key == "SHELLS" and payload:
                            results["shots"] = True
                        elif key == "FIGHT_RESUMED":
                            resumed = True
                        elif key == "UNIT_STATS":
                            stats = tuple(map(float, payload.split(",")))
                            assert len(stats) == 5 and all(value > 0 for value in stats)
                            results["stats"] = stats
                        if moved_after_loss and "order-2" in results and None in results.get("ENEMY", []):
                            break
                    assert results.get("order-1") == 20
                    assert any(p is None or p[0] < q[0] - 200 for p, q in zip(results["ENEMY"], initial["ENEMY"]))
                    (work / "battle-positions.txt").write_text(repr(results))
                    assert results.get("shots")
                    assert results.get("damaged") and results.get("stats")
                    assert resumed and moved_after_loss and 0 < results.get("order-2", 0) < 20
                    print(f"{verb=} {closed=} losses player={results['STATE'].count(None)} enemy={results['ENEMY'].count(None)} "
                          f"slots={results['order-1']} and {results['order-2']} after losses; stats={results['stats']}", flush=True)
                    conn.sendall(b"QUIT\n")
            finally:
                if process.poll() is None:
                    process.terminate()
        log_text = (work / "commands.log").read_text(encoding="utf-8", errors="replace")
        assert "UNITY_EXPERT " in log_text and re.search(r"formasiTembak=[1-9]\d*", log_text)
        assert "TEST_NATIVE_FIGHT 1" in log_text
        if verb == "FIGHT":
            assert "TEST_NATIVE_FIGHT 0" in log_text and "TEST_FIGHT_ENGAGED " in log_text
            if wait_for_resume:
                assert "TEST_FIGHT_RESUMED " in log_text
        else:
            assert "tugas=bertahan" in log_text
        assert "lua call-in execution error" not in log_text.lower()


if __name__ == "__main__":
    for closed in (False, True):
        for verb in ("FIGHT", "MOVE"):
            run(closed, verb)
