using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Rts.Ui
{
    // TCP reads can split a line anywhere. Even a 2 km fog grid exceeds a single read,
    // so the per-read budget and the protocol limit must be independent.
    internal sealed class RecoilLineReader
    {
        private const int ReadSize = 8192;
        private const int MaxLineBytes = 128 * 1024;
        private readonly byte[] buffer = new byte[MaxLineBytes + 1]; // leave room for the newline
        private readonly Action<string> receive;
        private int pending;

        internal RecoilLineReader(Action<string> receive) => this.receive = receive;

        internal void ReadChunk(Stream stream)
        {
            int read = stream.Read(buffer, pending, Math.Min(ReadSize, buffer.Length - pending));
            if (read == 0) throw new IOException("Recoil disconnected.");
            int count = pending + read;
            int start = 0, scan = pending;
            while (scan < count)
            {
                int end = Array.IndexOf(buffer, (byte)'\n', scan, count - scan);
                if (end < 0) break;
                int length = end - start;
                while (length > 0 && buffer[start + length - 1] == '\r') length--;
                receive(Encoding.UTF8.GetString(buffer, start, length));   // unit cards: "88 ×2 light · 110 ×2 heavy"
                start = scan = end + 1;
            }

            pending = count - start;
            if (pending > MaxLineBytes)
                throw new IOException($"Recoil message exceeds {MaxLineBytes} bytes.");
            if (start > 0 && pending > 0) Buffer.BlockCopy(buffer, start, buffer, 0, pending);
        }
    }

    internal sealed class RecoilMoveSession : IDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly string token = Guid.NewGuid().ToString("N");
        private readonly Stopwatch connectedFor = Stopwatch.StartNew();
        private readonly RecoilLineReader reader;
        private string sessionFolder;
        private string engineExecutable, isolationFolder;
        private bool launchPending;
        private Process preparation, engine;

        // Packaged Recoil (Tools/package_recoil_release.py): engine, prepared game and compiled maps, read-only.
        internal static string ReleaseFolder => Path.Combine(UnityEngine.Application.streamingAssetsPath, "Recoil");
        // Builds always use the package; the editor keeps the live Python preparation unless this is set
        // (the "release" check stage sets it to test the package from the editor).
        internal static bool ForceRelease;
        internal static bool UseRelease => !UnityEngine.Application.isEditor || ForceRelease;
        private TcpClient client;
        private NetworkStream stream;

        // Loading screen: what the session is doing now and a rough 0..1 progress.
        private volatile string preparationStage = "copy";
        private volatile bool compilingSunderingPass;
        private readonly Stopwatch stageClock = Stopwatch.StartNew();
        private string engineMessage = "";
        private long infologRead;
        private float infologPolled;

        internal bool Ready { get; private set; }
        internal float Elapsed => (float)loadClock.Elapsed.TotalSeconds;
        private readonly Stopwatch loadClock = Stopwatch.StartNew();
        internal string Error { get; private set; }
        internal event Action<string> Message;

        internal RecoilMoveSession(string projectPath, string mapKey, bool closedGate, bool faction2 = false,
            bool productionTest = false, bool fireTest = false, bool spectator = false, int players = 2,
            string factions = null, bool slopeTest = false, bool sandbox = false)
        {
            reader = new RecoilLineReader(ReceiveLine);
            try
            {
                if (UseRelease)
                {
                    StartRelease(mapKey, spectator, players, factions, slopeTest, sandbox);
                    return;
                }
                string tool = Path.Combine(projectPath, "Tools", "prepare_recoil_live.py");
                // Our Recoil fork (recoil-fork/engine, squad movement in C++), else the official build;
                // EXPERIMENTAL_RECOIL_ENGINE picks another engine folder (comparisons).
                string root = Directory.GetParent(projectPath).FullName;
                string forkEngine = Path.Combine(root, "recoil-fork", "engine", "spring-headless.exe");
                engineExecutable = Environment.GetEnvironmentVariable("EXPERIMENTAL_RECOIL_ENGINE") is { Length: > 0 } fork
                    ? Path.Combine(fork, "spring-headless.exe")
                    : File.Exists(forkEngine) ? forkEngine
                    : Path.Combine(root, "rts-pc-v3", ".deps", "recoil", "2026.09.03", "spring-headless.exe");
                if (!File.Exists(tool) || !File.Exists(engineExecutable))
                    throw new IOException("The local Recoil tools or engine are missing.");

                listener.Start(1);
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                sessionFolder = Path.Combine(projectPath, "Logs", "Pathfinding", $"recoil-live-{port}");
                string options = $"\"{tool}\" {port} {token} --map {mapKey}" + (closedGate ? " --closed" : "")
                    + (faction2 ? " --faction2" : "") + (productionTest ? " --production-test" : "")
                    + (fireTest ? " --fire-test" : "") + (spectator ? " --spectator" : "")
                    + (players > 2 ? " --players " + players : "")
                    + (string.IsNullOrEmpty(factions) ? "" : " --factions " + factions)
                    + (slopeTest ? " --slope-test" : "") + (sandbox ? " --sandbox" : "");
                preparation = Launch("python", options, projectPath, captureErrors: true, captureOutput: true);
                preparation.OutputDataReceived += (_, line) =>
                {
                    if (line.Data != null && line.Data.StartsWith("STAGE "))
                    {
                        preparationStage = line.Data.Substring(6).Trim();
                        // The 2048-square SMF for Sundering Pass can take several minutes on a cold cache.
                        // Keep the extra time through packaging because connectedFor covers the whole preparation.
                        if (mapKey == MapKit.SunderingPassKey && preparationStage == "compile")
                            compilingSunderingPass = true;
                        stageClock.Restart();
                    }
                };
                preparation.BeginOutputReadLine();
            }
            catch (Exception exception)
            {
                Fail(exception.Message);
            }
        }

        // One digit per Recoil team, "1" = Faction I and "2" = Faction II (v3 modoption fraksi_<team>).
        internal static string FactionOptions(string factions, int players)
        {
            var text = new StringBuilder();
            for (int team = 0; team < players; team++)
            {
                char faction = factions != null && team < factions.Length ? factions[team] : '2';
                text.Append("fraksi_").Append(team).Append('=').Append(faction == '1' ? '1' : '2').Append(';');
            }
            return text.ToString();
        }

        // Teams 2.. for 2v2 and 4v4: even teams join the player's ally team, odd teams the opponents'. Same lines as
        // extra_teams() in Tools/prepare_recoil_live.py; colours follow Faction2Match.TeamColors.
        private static readonly string[] ExtraTeamColors =
            { "0.10 0.80 0.72", "1 0.56 0.14", "0.98 0.84 0.22", "0.62 0.40 0.98", "1 0.45 0.72", "0.93 0.94 0.96" };

        internal static string ExtraTeams(int players)
        {
            var text = new StringBuilder();
            for (int team = 2; team < players; team++)
                text.Append($"[TEAM{team}]{{TeamLeader=0;AllyTeam={team % 2};RgbColor={ExtraTeamColors[team - 2]};}}\n    ");
            for (int team = 2; team < players; team++)
            {
                string name = team % 2 == 0 ? $"Ally AI {team / 2}" : $"Opponent {team / 2 + 1}";
                text.Append($"[AI{team}]{{Name={name};ShortName=NullAI;Version=0.1;Team={team};Host=0;}}\n    ");
            }
            return text.ToString();
        }

        // Standalone build: no Python. Write this match's start script and bridge config into a session folder
        // under the user's local app data (the install folder may be read-only) and run the packaged engine.
        private void StartRelease(string mapKey, bool spectator, int players, string factions, bool slopeTest, bool sandbox)
        {
            string release = ReleaseFolder;
            engineExecutable = Path.Combine(release, "spring-headless.exe");
            string catalogue = Path.Combine(release, "maps.json");
            if (!File.Exists(engineExecutable) || !File.Exists(catalogue))
                throw new IOException("The packaged Recoil engine is missing (StreamingAssets/Recoil).");
            var maps = UnityEngine.JsonUtility.FromJson<ReleaseMaps>(
                "{\"maps\":" + ToEntries(File.ReadAllText(catalogue)) + "}");
            ReleaseMap map = null;
            foreach (var entry in maps.maps) if (entry.key == mapKey) map = entry;
            if (map == null) throw new IOException($"Map {mapKey} is not in the Recoil package.");

            listener.Start(1);
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            string root = Path.Combine(UnityEngine.Application.persistentDataPath, "Recoil");
            RemoveOldSessions(root);
            sessionFolder = Path.Combine(root, $"session-{port}");
            Directory.CreateDirectory(sessionFolder);
            isolationFolder = release;

            string start = File.ReadAllText(Path.Combine(release, map.start));
            string session = $"unity_port={port};unity_token={token};unity_playablez={map.playableZ};" +
                             $"unity_spectator={(spectator ? 1 : 0)};{(slopeTest ? "ujinanjak=1;" : "")}" +
                             // Squad "[regu]" log off in the player: its 5 s status burst stalled Recoil up to 0.7 s
                             // (user 2026-12-16 "knee slide"). The cause was the console, closed in Tick() since 2026-12-26.
                             "regu_log=0;skenario=";
            start = start.Replace("skenario=", session);
            if (sandbox) start = start.Replace("lawanuji=1;", "lawanuji=0;sandbox=1;");
            if (players > 2) start = start.Replace("[MODOPTIONS]", ExtraTeams(players) + "[MODOPTIONS]");
            start = start.Replace("fraksi_0=2;fraksi_1=2;", FactionOptions(factions, players));
            if (spectator)
            {
                start = start.Replace("Spectator=0;", "Spectator=1;");
                start = start.Replace("GameStartDelay=0;", "GameStartDelay=0;\n    MinSpeed=1;\n    MaxSpeed=8;");
                start = start.Replace("[MODOPTIONS]",
                    "[AI1]{Name=Blue AI;ShortName=NullAI;Version=0.1;Team=0;Host=0;}\n    [MODOPTIONS]");
            }
            File.WriteAllText(Path.Combine(sessionFolder, "start.txt"), start, Encoding.ASCII);
            // TextureMemPoolSize 0 = no fixed pool. A full 2 GB pool left wreck models half-loaded, and the
            // first wreck of such a model deadlocked the sim (CModelLoader::LoadModel waits forever).
            File.WriteAllText(Path.Combine(sessionFolder, "bridge.cfg"),
                $"TextureMemPoolSize = 0\nLuaSocketEnabled = 1\nTCPAllowConnect = 127.0.0.1:{port}\n" +
                "TCPAllowListen = \nUDPAllowConnect = \nUDPAllowListen = \n", Encoding.ASCII);
            preparationStage = "engine";
            launchPending = true;
        }

        [Serializable] private sealed class ReleaseMap { public string key, start; public int playableZ; }
        [Serializable] private sealed class ReleaseMaps { public ReleaseMap[] maps; }

        // maps.json is {"key": {...}, ...}; JsonUtility needs an array, so fold the keys into the entries.
        private static string ToEntries(string json)
        {
            var parts = new System.Collections.Generic.List<string>();
            var match = System.Text.RegularExpressions.Regex.Matches(json, "\"([^\"]+)\"\\s*:\\s*\\{([^}]*)\\}");
            foreach (System.Text.RegularExpressions.Match m in match)
                parts.Add("{\"key\":\"" + m.Groups[1].Value + "\"," + m.Groups[2].Value + "}");
            return "[" + string.Join(",", parts) + "]";
        }

        // Keep the last day of session logs for bug reports.
        private static void RemoveOldSessions(string root)
        {
            if (!Directory.Exists(root)) return;
            foreach (var folder in Directory.GetDirectories(root, "session-*"))
                try
                {
                    if (Directory.GetLastWriteTimeUtc(folder) < DateTime.UtcNow.AddDays(-1)) Directory.Delete(folder, true);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        }

        private static Process Launch(string executable, string arguments, string directory, bool captureErrors,
            bool captureOutput = false)
        {
            return Process.Start(new ProcessStartInfo
            {
                FileName = executable,
                Arguments = arguments,
                WorkingDirectory = directory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = captureErrors,
                RedirectStandardOutput = captureOutput
            }) ?? throw new IOException($"Could not start {Path.GetFileName(executable)}.");
        }

        internal void Tick()
        {
            if (Error != null) return;
            try
            {
                if (preparation != null && preparation.HasExited)
                {
                    if (preparation.ExitCode != 0)
                        throw new IOException(preparation.StandardError.ReadToEnd().Trim());
                    preparation.Dispose();
                    preparation = null;
                    launchPending = true;
                }
                if (launchPending)
                {
                    launchPending = false;
                    string isolation = isolationFolder ?? sessionFolder;
                    engine = Launch(engineExecutable,
                        $"--config \"{sessionFolder}/bridge.cfg\" --isolation --isolation-dir \"{isolation}\" " +
                        $"--write-dir \"{sessionFolder}\" --only-local --nocolor --hidden \"{sessionFolder}/start.txt\"",
                        sessionFolder, captureErrors: false, captureOutput: true);
                    // Nobody reads the engine's console text, but writing it held up the simulation: it goes out letter by
                    // letter, and for each one the engine waits for the program behind the hidden console window. While other
                    // programs kept the processor busy that took ~15 ms a letter, so every line of the AI's minute report
                    // stopped all units and shots for 6 to 12 s (user 2026-12-26). With our end closed a write returns at
                    // once. infolog.txt still gets every line.
                    engine.StandardOutput.Close();
                    // The connect timeout covers the engine only; map preparation has its own limit below.
                    connectedFor.Restart();
                }
                int preparationTimeoutSeconds = compilingSunderingPass ? 900 : 120;
                if (preparation != null && connectedFor.Elapsed.TotalSeconds > preparationTimeoutSeconds)
                    throw new IOException($"Recoil preparation took longer than {preparationTimeoutSeconds} s.");
                if (engine != null && engine.HasExited)
                    throw new IOException($"Recoil exited. See {sessionFolder}/infolog.txt.");
                if (!Ready && preparation == null && connectedFor.Elapsed.TotalSeconds > 90)
                    throw new IOException($"Recoil did not connect. See {sessionFolder}/infolog.txt.");

                if (engine != null && !Ready) ReadEngineProgress();
                if (client == null && listener.Pending())
                {
                    client = listener.AcceptTcpClient();
                    client.NoDelay = true;
                    client.SendTimeout = 150;
                    stream = client.GetStream();
                }
                if (stream == null) return;

                // At least 64 KB a frame, more while there is time: with 8 reads flat a crowded match at ~11 fps could
                // not keep up with Recoil and the whole game ran in slow motion (2026-12-22).
                long started = Stopwatch.GetTimestamp(), budget = Stopwatch.Frequency / 80;   // 12.5 ms
                for (int read = 0; (read < 8 || Stopwatch.GetTimestamp() - started < budget) && stream.DataAvailable; read++)
                    reader.ReadChunk(stream);
            }
            catch (Exception exception)
            {
                Fail(exception.Message);
            }
        }

        private void ReceiveLine(string line)
        {
            if (!Ready)
            {
                if (line != "READY " + token) throw new IOException("Unexpected Recoil session.");
                Ready = true;
                listener.Stop();
                return;
            }
            Message?.Invoke(line);
        }

        // The engine's own load-screen messages, from its infolog (shared read while it writes).
        private void ReadEngineProgress()
        {
            float now = (float)loadClock.Elapsed.TotalSeconds;
            if (now - infologPolled < .25f) return;
            infologPolled = now;
            string path = Path.Combine(sessionFolder, "infolog.txt");
            if (!File.Exists(path)) return;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length <= infologRead) return;
            file.Seek(infologRead, SeekOrigin.Begin);
            using var reader = new StreamReader(file, Encoding.UTF8);
            string text = reader.ReadToEnd();
            int complete = text.LastIndexOf('\n');
            if (complete < 0) return;
            infologRead += Encoding.UTF8.GetByteCount(text.Substring(0, complete + 1));
            const string marker = "SetLoadMessage] text=\"";
            int at = text.LastIndexOf(marker, complete, StringComparison.Ordinal);
            if (at < 0) return;
            int start = at + marker.Length, end = text.IndexOf('"', start);
            if (end > start) engineMessage = text.Substring(start, end - start);
        }

        // Text and rough progress for the loading screen; the match adds "waiting for first units" on top.
        internal (string text, float progress) Stage
        {
            get
            {
                if (Error != null) return (Error, 0f);
                if (Ready) return ("Connected to Recoil", .92f);
                if (preparation != null)
                {
                    float t = (float)stageClock.Elapsed.TotalSeconds;
                    return preparationStage switch
                    {
                        "compile" when compilingSunderingPass => ($"Compiling Sundering Pass for Recoil (only after terrain changes) · {t:0} s",
                            .08f + .22f * Mathf01(t / 360f)),
                        "compile" => ($"Compiling the map for Recoil (only after terrain changes, about 1.5 min) · {t:0} s",
                            .08f + .22f * Mathf01(t / 90f)),
                        "package" => ("Packing the map", .32f),
                        _ => ("Preparing game files", .03f + .05f * Mathf01(t / 3f)),
                    };
                }
                string m = engineMessage;
                if (m.Length == 0) return ("Starting the Recoil engine", .36f);
                if (m.StartsWith("Finalizing Models")) return ("Loading unit models", .62f);
                if (m.Contains("PFS") || m.Contains("PathManager")) return ("Building pathfinding", .78f);
                if (m.StartsWith("Loading Lua") || m.StartsWith("Loading Skirmish")) return ("Starting game scripts and AI", .86f);
                if (m.StartsWith("Loading Map") || m.StartsWith("Parsing Map") || m.StartsWith("Loading SMF")) return ("Loading the map", .42f);
                return ("Loading game data", .5f);
            }
        }

        private static float Mathf01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;

        // units: 1-based indices in the STATE order. Empty or null moves every tank.
        internal bool PositionOrder(int sequence, float x, float z,
            System.Collections.Generic.IReadOnlyList<int> units, bool attackMove) =>
            Send(string.Format(CultureInfo.InvariantCulture, "{0} {1} {2:0.000} {3:0.000} {4}",
                attackMove ? "FIGHT" : "MOVE", sequence, x, z, units == null ? "" : string.Join(",", units)));

        internal bool Send(string command)
        {
            if (!Ready) return false;
            try
            {
                byte[] bytes = Encoding.ASCII.GetBytes(command + "\n");
                stream.Write(bytes, 0, bytes.Length);
                return true;
            }
            catch (IOException exception)
            {
                Fail(exception.Message);
                return false;
            }
        }

        private void Fail(string message)
        {
            Error = string.IsNullOrWhiteSpace(message) ? "Could not start the Recoil test." : message;
            UnityEngine.Debug.LogWarning(Error);
            Dispose();
        }

        private static void Stop(Process process)
        {
            if (process == null) return;
            try
            {
                if (!process.HasExited) process.Kill();
            }
            catch (InvalidOperationException) { }
            finally
            {
                process.Dispose();
            }
        }

        public void Dispose()
        {
            Ready = false;
            listener.Stop();
            stream?.Dispose();
            client?.Dispose();
            stream = null;
            client = null;
            Stop(preparation);
            Stop(engine);
            preparation = null;
            engine = null;
        }
    }
}
