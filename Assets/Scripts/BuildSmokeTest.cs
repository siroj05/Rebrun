using System;
using System.Collections;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// Standalone build check: "experimental.exe -smoketest" starts a Green Peak match from the menu, waits for
    /// Recoil to load, orders the engineer to move, writes SMOKE lines to Player.log and quits. Exit code 0 = ok.
    /// Add -smoke3v3 to check the allied starts on Cinder Reach. Does nothing without -smoketest.
    /// </summary>
    internal sealed class BuildSmokeTest : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Begin()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-smoketest") < 0) return;
            var host = new GameObject("Build smoke test");
            DontDestroyOnLoad(host);
            host.AddComponent<BuildSmokeTest>();
        }

        private IEnumerator Start()
        {
            Log($"start, release Recoil = {RecoilMoveSession.UseRelease}, streaming assets {Application.streamingAssetsPath}");
            RtsInterface ui = null;
            for (int i = 0; i < 100 && ui == null; i++)
            {
                ui = FindAnyObjectByType<RtsInterface>();
                yield return new WaitForSecondsRealtime(.1f);
            }
            if (ui == null) { Finish(false, "no RtsInterface"); yield break; }
            yield return new WaitForSecondsRealtime(1f);
            bool threeVsThree = Array.IndexOf(Environment.GetCommandLineArgs(), "-smoke3v3") >= 0;
            string key = threeVsThree ? MapKit.CinderReachKey : "puncakedit";
            int players = threeVsThree ? 6 : 2;
            Log($"map={key} players={players}");
            ui.TestStartMatch(key, players);
            float started = Time.realtimeSinceStartup;
            string last = null;
            Faction2Match match = null;
            while (Time.realtimeSinceStartup - started < 180f)
            {
                match = ui.TestMatch;
                if (match != null)
                {
                    if (match.LoadError != null) { Finish(false, "load error: " + match.LoadError); yield break; }
                    var (text, _, _) = match.Loading;
                    if (text != last) Log($"{Time.realtimeSinceStartup - started,5:0.0} s  {text}");
                    last = text;
                    if (match.Loaded) break;
                }
                yield return new WaitForSecondsRealtime(.25f);
            }
            if (match == null || !match.Loaded) { Finish(false, "match did not load in 180 s"); yield break; }
            Log($"loaded after {Time.realtimeSinceStartup - started:0.0} s");
            if (threeVsThree)
            {
                int[] counts = match.TestUnitsPerTeam(players);
                Log($"visible units by team [{string.Join(",", counts)}]");
                // In player mode Recoil withholds enemy units outside line of sight.
                for (int team = 0; team < players; team += 2)
                    if (counts[team] == 0) { Finish(false, $"empty allied team {team}"); yield break; }
            }
            var mobile = new System.Collections.Generic.List<(int Id, Vector3 Position)>();
            match.TestMobile(mobile);
            if (mobile.Count == 0) { Finish(false, "no own mobile units"); yield break; }
            var from = mobile[0].Position;
            match.TestMove(from + new Vector3(-20f, 0f, -10f), mobile.ConvertAll(m => m.Id));
            yield return new WaitForSecondsRealtime(8f);
            match.TestMobile(mobile);
            float moved = Vector3.Distance(from, mobile[0].Position);
            Log($"engineer moved {moved:0.0} m");
            Finish(moved > 5f, moved > 5f ? "Recoil pathfinding moves units" : "unit did not move");
        }

        private static void Log(string text) => Debug.Log("SMOKE " + text);

        private static void Finish(bool ok, string reason)
        {
            Log((ok ? "PASS " : "FAIL ") + reason);
            Application.Quit(ok ? 0 : 1);
        }
    }
}
