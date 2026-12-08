#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Debug = UnityEngine.Debug;

namespace Rts.Ui
{
    /// <summary>
    /// Editor-only Play Mode verification and screenshot/FPS capture for Puncak Hijau (1024 x 1024 m).
    /// Triggered automatically when Logs/RtsUiCheck/puncak-capture-request.json exists.
    /// </summary>
    [InitializeOnLoad]
    internal sealed class PuncakMapCapture : MonoBehaviour
    {
        [Serializable]
        private sealed class Request
        {
            public string capture;
            public int baseFrame;
            public int battleFrame;
            public float battleX, battleZ;
        }

        private const int ShotWidth = 960, ShotHeight = 540;
        private const int BenchWidth = 1920, BenchHeight = 1080;
        private string folder;
        private Request request;

        static PuncakMapCapture()
        {
            EditorApplication.delayCall += MaybeStartPlayMode;
        }

        private static string RequestPath =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/RtsUiCheck/puncak-capture-request.json"));

        private static void MaybeStartPlayMode()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (!File.Exists(RequestPath)) return;
            EditorApplication.isPlaying = true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Schedule()
        {
            string path = RequestPath;
            if (!File.Exists(path)) return;
            var host = new GameObject("Puncak map capture");
            DontDestroyOnLoad(host);
            var run = host.AddComponent<PuncakMapCapture>();
            run.folder = Path.GetDirectoryName(path);
            run.request = JsonUtility.FromJson<Request>(File.ReadAllText(path));
            File.Delete(path);
        }

        private IEnumerator Start()
        {
            yield return null;
            // Hide the menu UI while capturing clean RTS views.
            var ui = FindAnyObjectByType<RtsInterface>();
            if (ui != null) ui.gameObject.SetActive(false);

            var report = new List<string>();
            Faction2Match match = null;
            try
            {
                match = Faction2Match.Create(productionTest: false, connect: false, fireTest: false,
                    spectator: true, mapKey: "puncak", mapTitle: "Puncak Hijau");
                var terrain = match.GetComponent<GalanganPathTest>();
                terrain.Suspended = true;
                var camera = terrain.View;
                // Wait two frames so RtsGraphics.Awake + LateUpdate initialize tuned daylight & shadows.
                yield return null;
                yield return null;

                var lines = File.ReadAllLines(request.capture);
                int idx = 0;
                int currentFrame = -1;

                void AdvanceUntil(int targetFrame)
                {
                    while (idx < lines.Length)
                    {
                        string line = lines[idx++];
                        if (line.StartsWith("FRAME|", StringComparison.Ordinal))
                            currentFrame = int.Parse(line.Substring(6));
                        match.Receive(line);
                        if (line == "END")
                        {
                            match.Present(1f, 1f / TrackedVehicleMotion.SampleRate);
                            if (currentFrame >= targetFrame) return;
                        }
                    }
                }

                // 1. Base & overview phase (early frame with starting bases + all 20 iron deposits visible)
                AdvanceUntil(Mathf.Max(30, request.baseFrame));
                yield return null;

                // Overview (960 x 540)
                PositionCamera(terrain, camera, Vector3.zero, 445f, 55f, 0f);
                yield return null;
                Capture(camera, ShotWidth, ShotHeight, Path.Combine(folder, "puncak-overview.png"));
                report.Add("SHOT puncak-overview.png 960x540");

                // 1920 x 1080 FPS benchmark during overview with tuned graphics
                double overviewFps = 0, overviewMs = 0;
                yield return Benchmark1080p(camera, () => { }, result => (overviewFps, overviewMs) = result);
                report.Add($"FPS_OVERVIEW_1080P {overviewFps:F1} fps ({overviewMs:F2} ms/frame)");

                // Central hill (Bukit Tengah) with ramps and rocky cliffs (960 x 540)
                PositionCamera(terrain, camera, new Vector3(0f, 0f, 0f), 118f, 44f, 18f);
                yield return null;
                Capture(camera, ShotWidth, ShotHeight, Path.Combine(folder, "puncak-bukit-tengah.png"));
                report.Add("SHOT puncak-bukit-tengah.png 960x540");

                // West base with nearest glowing iron deposits (960 x 540)
                PositionCamera(terrain, camera, new Vector3(-392f, 0f, -94f), 62f, 48f, 0f);
                yield return null;
                Capture(camera, ShotWidth, ShotHeight, Path.Combine(folder, "puncak-markas-deposit.png"));
                report.Add("SHOT puncak-markas-deposit.png 960x540");

                // Building close-ups (Gudang Logistik Barat + Menara Air Utara) (960 x 540)
                PositionCamera(terrain, camera, new Vector3(-212f, 0f, 82f), 20f, 34f, -32f);
                yield return null;
                Capture(camera, ShotWidth, ShotHeight, Path.Combine(folder, "puncak-bangunan-dekat.png"));
                report.Add("SHOT puncak-bangunan-dekat.png 960x540");

                PositionCamera(terrain, camera, new Vector3(-56f, 0f, 378f), 19f, 30f, -26f);
                yield return null;
                Capture(camera, ShotWidth, ShotHeight, Path.Combine(folder, "puncak-menara-air.png"));
                report.Add("SHOT puncak-menara-air.png 960x540");

                // 2. Advance to AI vs AI slope battle!
                AdvanceUntil(request.battleFrame);
                // Step a couple of frames so particles/muzzles/tracers are live in the air
                int battleStepStart = idx;
                Vector3 focus = new Vector3(request.battleX, 0f, request.battleZ);
                PositionCamera(terrain, camera, focus, 48f, 42f, 16f);
                yield return null;
                Capture(camera, ShotWidth, ShotHeight, Path.Combine(folder, "puncak-pertempuran-lereng.png"));
                report.Add($"SHOT puncak-pertempuran-lereng.png 960x540 frame={currentFrame} focus=({focus.x:F1},{focus.z:F1})");

                // 1920 x 1080 FPS benchmark during live slope battle with tuned graphics
                int replayCursor = battleStepStart;
                double battleFps = 0, battleMs = 0;
                yield return Benchmark1080p(camera, () =>
                {
                    // Advance 1 recorded Recoil snapshot per frame during the battle benchmark (looping if needed)
                    if (replayCursor >= lines.Length) replayCursor = battleStepStart;
                    while (replayCursor < lines.Length)
                    {
                        string l = lines[replayCursor++];
                        match.Receive(l);
                        if (l == "END")
                        {
                            match.Present(1f, 1f / TrackedVehicleMotion.SampleRate);
                            break;
                        }
                    }
                }, result => (battleFps, battleMs) = result);
                report.Add($"FPS_BATTLE_1080P {battleFps:F1} fps ({battleMs:F2} ms/frame)");

                var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                if (urp != null)
                    report.Add($"GRAPHICS_TUNED msaa={urp.msaaSampleCount} shadowRes={urp.mainLightShadowmapResolution} shadowDist={urp.shadowDistance:F1}");

                report.Add("PASS");
            }
            finally
            {
                File.WriteAllLines(Path.Combine(folder, "puncak-playmode-report.txt"), report);
                if (match != null)
                {
                    match.gameObject.SetActive(false);
                    Destroy(match.gameObject);
                }
                Destroy(gameObject);
                EditorApplication.isPlaying = false;
            }
        }

        private static void PositionCamera(GalanganPathTest terrain, Camera camera, Vector3 target, float scale, float pitch, float yaw)
        {
            Vector3 focus = target;
            focus.y = terrain.SurfaceHeight(focus);
            var rot = Quaternion.Euler(pitch, yaw, 0f);
            float heightRatio = Mathf.Sin(pitch * Mathf.Deg2Rad);
            float distance = Mathf.Max(11f, scale * Mathf.Max(1.95f, 1.1f / heightRatio));
            Vector3 pos = focus - rot * Vector3.forward * distance;
            pos.y = Mathf.Max(pos.y, terrain.SurfaceHeight(pos) + 0.7f);
            camera.orthographicSize = scale;
            camera.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(focus - pos));
            // Let RtsGraphics update shadowDistance for this camera scale/pitch on the next LateUpdate
        }

        private static IEnumerator Benchmark1080p(Camera camera, Action perFrame, Action<(double fps, double ms)> done)
        {
            var prevTarget = camera.targetTexture;
            float prevAspect = camera.aspect;
            var rt = new RenderTexture(BenchWidth, BenchHeight, 24, RenderTextureFormat.DefaultHDR)
            {
                antiAliasing = 4,
                name = "Puncak1080pBench"
            };
            rt.Create();
            try
            {
                camera.targetTexture = rt;
                camera.aspect = BenchWidth / (float)BenchHeight;
                // Warm up 15 frames so shader compilation & shadow cascades settle
                for (int i = 0; i < 15; i++)
                {
                    perFrame?.Invoke();
                    yield return null;
                }
                const int Samples = 60;
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < Samples; i++)
                {
                    perFrame?.Invoke();
                    yield return null;
                }
                sw.Stop();
                double totalSec = sw.Elapsed.TotalSeconds;
                double fps = Samples / Math.Max(totalSec, 1e-6);
                double ms = (totalSec * 1000.0) / Samples;
                done((fps, ms));
            }
            finally
            {
                camera.targetTexture = prevTarget;
                camera.aspect = prevAspect;
                rt.Release();
                Destroy(rt);
            }
        }

        private static void Capture(Camera camera, int width, int height, string path)
        {
            var prevTarget = camera.targetTexture;
            float prevAspect = camera.aspect;
            var target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, 4);
            var previous = RenderTexture.active;
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = null;
                camera.aspect = width / (float)height;
                RenderPipeline.SubmitRenderRequest(camera, new UniversalRenderPipeline.SingleCameraRequest { destination = target });
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = prevTarget;
                camera.aspect = prevAspect;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                DestroyImmediate(image);
            }
        }
    }
}
#endif
