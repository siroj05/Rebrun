#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rts.Ui
{
    internal sealed partial class MapEditorCheck
    {
        /// <summary>Films the match camera in real time, with the sound of the game: frames go to ffmpeg as they are drawn (1280 x 720,
        /// 30 a second, repeated when the game draws slower). Recoil runs on its own clock, so slowing Unity down is no option.
        /// screen: the whole Game view with the interface (UI Toolkit draws after the camera).</summary>
        private sealed class Film
        {
            private const int Rate = 30;
            private readonly int width, height;
            private readonly bool screen;
            private readonly MapEditorCheck owner;
            private readonly Camera camera;
            private readonly string name, silent;
            private readonly RenderTexture target, before;
            private readonly float aspect;
            private readonly Process ffmpeg;
            private readonly Thread writer;
            private readonly BlockingCollection<(byte[] Data, int Copies)> queue = new();
            private readonly ConcurrentBag<byte[]> spare = new();
            private readonly double began;
            private int asked, given, drawn, open;
            private bool rolling = true;
            private string failure;

            internal float Now => (float)(Time.realtimeSinceStartupAsDouble - began);

            internal Film(MapEditorCheck owner, Camera camera, string name, bool screen = false)
            {
                (this.owner, this.camera, this.name, this.screen) = (owner, camera, name, screen);
                (width, height) = screen ? (Screen.width, Screen.height) : (1280, 720);
                silent = Path.Combine(Folder, name + "-bisu.mp4");
                ffmpeg = Process.Start(new ProcessStartInfo("ffmpeg", $"-y -v error -f rawvideo -pix_fmt rgba -s {width}x{height} -r {Rate} -i - "
                    + $"-vf {(screen ? "scale=1280:720:flags=area" : "vflip")} -c:v libx264 -preset veryfast -crf 17 -threads 4 -pix_fmt yuv420p \"{silent}\"")
                    { UseShellExecute = false, RedirectStandardInput = true, CreateNoWindow = true });
                writer = new Thread(Write) { IsBackground = true };
                writer.Start();
                target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = screen ? 1 : 4 };
                target.Create();
                (before, aspect) = (camera.targetTexture, camera.aspect);
                if (!screen)
                {
                    camera.targetTexture = target;
                    camera.aspect = width / (float)height;
                }
                owner.StartMix();
                began = Time.realtimeSinceStartupAsDouble;
                owner.StartCoroutine(Roll());
            }

            private IEnumerator Roll()
            {
                var end = new WaitForEndOfFrame();
                while (rolling)
                {
                    yield return end;
                    drawn++;
                    int want = (int)(Now * Rate) + 1;
                    if (want <= asked || !rolling) continue;
                    int copies = want - asked;
                    asked = want;
                    open++;
                    if (screen) ScreenCapture.CaptureScreenshotIntoRenderTexture(target);
                    AsyncGPUReadback.Request(target, 0, TextureFormat.RGBA32, r =>
                    {
                        open--;
                        if (r.hasError) { failure = "readback"; return; }
                        if (!spare.TryTake(out var data)) data = new byte[width * height * 4];
                        r.GetData<byte>().CopyTo(data);
                        queue.Add((data, copies));
                    });
                }
            }

            private void Write()
            {
                try
                {
                    var into = ffmpeg.StandardInput.BaseStream;
                    foreach (var (data, copies) in queue.GetConsumingEnumerable())
                    {
                        for (int i = 0; i < copies; i++) into.Write(data, 0, data.Length);
                        given += copies;
                        spare.Add(data);
                    }
                    into.Close();
                }
                catch (Exception e) { failure = e.Message; }
            }

            /// <summary>Ends the film and joins picture and sound to name.mp4.</summary>
            internal IEnumerator Cut()
            {
                float length = Now;
                rolling = false;
                while (open > 0) yield return null;
                owner.SaveMix(name);
                queue.CompleteAdding();
                while (writer.IsAlive || !ffmpeg.HasExited) yield return null;
                if (!screen)
                {
                    camera.targetTexture = before;
                    camera.aspect = aspect;
                }
                target.Release();
                Destroy(target);
                string sound = Path.Combine(Folder, name + ".wav"), result = Path.Combine(Folder, name + ".mp4");
                using (var join = Process.Start(new ProcessStartInfo("ffmpeg", $"-y -v error -i \"{silent}\" -i \"{sound}\" -c:v copy -c:a aac -b:a 160k "
                    + $"-t {length.ToString("0.00", CultureInfo.InvariantCulture)} \"{result}\"") { UseShellExecute = false, CreateNoWindow = true }))
                    while (!join.HasExited) yield return null;
                File.Delete(silent);
                owner.Note($"FILM {name}.mp4 {length:0.0} s, {given} frames written, {drawn / Mathf.Max(.1f, length):0} drawn a second{(failure == null ? "" : " ERROR " + failure)}");
            }
        }
    }
}
#endif
