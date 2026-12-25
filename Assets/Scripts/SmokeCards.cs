using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rts.Ui
{
    /// <summary>
    /// Explosions, gun fire, hits, rocket smoke and fires, recorded from our own gas simulations
    /// (blender-assets/efek/efek-tempur-3: kartu.py records, halaman.py packs into CombatFx/efek3*). Every effect is a
    /// camera-facing card that blends two recorded pictures; pictures are cropped tight, so each has its own rectangle in
    /// metres. A fire also lights the air around it: one soft disc, the halo. All cards and halos on screen go out in one
    /// sorted instanced draw and their smoke shadows in a second one: a hundred shots cost no GameObjects and two draw calls.
    /// </summary>
    internal sealed class SmokeCards : IDisposable
    {
        private const string Pages = "CombatFx/efek3";
        private const int MaxCards = 2048, MaxQuads = 3072, MaxFlashes = 128, MaxShades = 160, MaxPages = 8, CardStride = 80, ShadeStride = 80;
        // The recordings look along the camera with the sun ahead and to the left: 40 degrees, as in the default daylight
        // of the game with an unturned camera.
        private const float BakedSunYaw = -40f;

        [StructLayout(LayoutKind.Sequential)] private struct Tile { internal Vector4 Rect, Uv, Page; }
        [StructLayout(LayoutKind.Sequential)] private struct CardData { internal Vector4 Anchor, Turn, Look, Tint, More; }
        [StructLayout(LayoutKind.Sequential)] private struct ShadeData { internal Vector4 Centre, Turn, A, B, Look; }

        internal sealed class Clip
        {
            internal string Name;
            internal int Count, First, ShadeFirst;
            internal float End, Side, PeakLight;
            internal float Dark;            // its fire no longer lights anything from here on (s)
            internal float Reach, Width;    // farthest edge from the anchor and longest side of all pictures together (m)
            internal float MuzzleHeight;    // of a recorded gun above the recorded ground (m)
            internal float[] Time;
            internal Vector2[] Views;     // camera pitch, camera turned clockwise from the barrel (degrees)
            internal Vector3[] Aims;      // the recorded barrel seen by the camera: right, up, into the picture
            internal Vector3[] Shades;    // the same turn, then the centre of the shadow square: right, ahead (m)
            internal Vector4[] Light;     // heat (m3); right, ahead, up (m) from the anchor
        }

        /// <summary>How a recording is played, apart from its place, size and birth.</summary>
        internal struct Manner
        {
            internal float Smoke;             // opacity of the smoke (the flash stays full)
            internal float Halo;              // strength of the glow in the air around the fire
            internal float Pull;              // metres toward the camera, to stand in front of a hull or a wall
            internal float Life;              // seconds; 0 = the recording once, longer than the recording = it repeats
            internal float FadeIn, FadeOut;   // seconds
            internal bool Far;                // small effects grow a little when seen from high up
            internal Vector4 Tint;            // colour of the flame, strength of the tint
            internal Vector4 Glow;            // colour of the halo

            internal Manner(float halo)
            {
                this = default;
                (Smoke, Halo, Glow) = (1f, halo, new Vector4(1f, .30f, .055f));
            }
        }

        private struct Card
        {
            internal Clip Clip;
            internal Manner Manner;
            internal int View, Shade;
            internal bool Tail;                   // a piece of smoke that looks the same from both ends
            internal Vector3 Anchor, ShadeCentre;
            internal Vector3 Way;                 // of the barrel or the rocket; zero = upright on the screen
            internal float Born, Rate, Scale, Cos, Sin, Mirror, Yaw, ShadeYaw, Height, Softness;
        }

        private struct Flash
        {
            internal Vector3 Point;
            internal Vector4 Colour;
            internal float Radius, Born, Life;    // Life 0 = this frame only
        }

        private readonly Clip[] clips;
        private readonly Tile[] tiles;
        private readonly Vector4[] shadeRects;
        private readonly Card[] cards = new Card[MaxCards];
        private readonly Flash[] flashes = new Flash[MaxFlashes];
        private readonly CardData[] sorted = new CardData[MaxQuads], data = new CardData[MaxQuads];
        private readonly ShadeData[] shades = new ShadeData[MaxShades];
        private readonly float[] depths = new float[MaxQuads];
        private readonly int[] order = new int[MaxQuads];
        private readonly GraphicsBuffer tileBuffer, cardBuffer, shadeBuffer;
        private readonly Material cardMaterial, shadeMaterial;
        private int count, flashCount, quads;
        private Quaternion facing = Quaternion.identity;    // of the camera when the cards were last turned toward it
        private Vector3 standing;

        // The camera of the current draw.
        private Vector3 eye, ahead, right, up;
        private float sinPitch, cosPitch, tall, wide, near;

        internal int Alive => count;
        internal int Drawn { get; private set; }
        internal int Shaded { get; private set; }

        /// <summary>Null when the recorded pages are missing: the caller keeps the older atlases.</summary>
        internal static SmokeCards Load()
        {
            var table = Resources.Load<TextAsset>(Pages);
            var card = Resources.Load<Shader>("CombatFx/SmokeCards");
            var shade = Resources.Load<Shader>("CombatFx/SmokeShadows");
            if (table == null || card == null || shade == null || !card.isSupported || !shade.isSupported) return null;
            using var read = new BinaryReader(new MemoryStream(table.bytes));
            if (Encoding.ASCII.GetString(read.ReadBytes(4)) != "EFK2" || read.ReadInt32() != 1) return null;
            var textures = new Texture2D[read.ReadInt32()];
            for (int i = 0; i < textures.Length; i++)
                if ((textures[i] = Resources.Load<Texture2D>(Pages + "-" + i)) == null) return null;
            var shadow = Resources.Load<Texture2D>(Pages + "-bayangan");
            return textures.Length > MaxPages || shadow == null ? null : new SmokeCards(read, card, shade, textures, shadow);
        }

        private SmokeCards(BinaryReader read, Shader card, Shader shade, Texture2D[] pages, Texture2D shadow)
        {
            clips = new Clip[read.ReadInt32()];
            tiles = new Tile[read.ReadInt32()];
            for (int i = 0; i < tiles.Length; i++)
                tiles[i] = new Tile { Page = new Vector4(read.ReadSingle(), read.ReadSingle()), Uv = Four(read), Rect = Four(read) };
            shadeRects = new Vector4[read.ReadInt32()];
            for (int i = 0; i < shadeRects.Length; i++) shadeRects[i] = Four(read);
            for (int c = 0; c < clips.Length; c++)
            {
                var clip = clips[c] = new Clip { Name = Encoding.ASCII.GetString(read.ReadBytes(read.ReadInt32())) };
                clip.Count = read.ReadInt32();
                clip.End = read.ReadSingle();
                clip.Views = new Vector2[read.ReadInt32()];
                clip.First = read.ReadInt32();
                clip.Shades = new Vector3[read.ReadInt32()];
                clip.Side = read.ReadSingle();
                clip.ShadeFirst = read.ReadInt32();
                clip.MuzzleHeight = clip.Name == "roket" ? 1.9f : 2.225f;
                clip.Aims = new Vector3[clip.Views.Length];
                for (int i = 0; i < clip.Views.Length; i++)
                {
                    clip.Views[i] = new Vector2(read.ReadSingle(), read.ReadSingle());
                    float pitch = clip.Views[i].x * Mathf.Deg2Rad, turn = clip.Views[i].y * Mathf.Deg2Rad;
                    clip.Aims[i] = new Vector3(-Mathf.Sin(turn), Mathf.Cos(turn) * Mathf.Sin(pitch), Mathf.Cos(turn) * Mathf.Cos(pitch));
                }
                for (int i = 0; i < clip.Shades.Length; i++)
                    clip.Shades[i] = new Vector3(read.ReadSingle(), read.ReadSingle(), read.ReadSingle());
                clip.Time = new float[clip.Count];
                for (int i = 0; i < clip.Count; i++) clip.Time[i] = read.ReadSingle();
                clip.Light = new Vector4[clip.Count];
                for (int i = 0; i < clip.Count; i++)
                {
                    clip.Light[i] = Four(read);
                    clip.PeakLight = Mathf.Max(clip.PeakLight, clip.Light[i].x);
                }
                int lit = clip.Count;
                while (lit > 0 && clip.Light[lit - 1].x <= .004f * clip.PeakLight) lit--;
                clip.Dark = lit < clip.Count ? clip.Time[lit] : clip.End;
                Vector4 all = default;
                for (int i = 0; i < clip.Count * clip.Views.Length; i++)
                {
                    Vector4 r = tiles[clip.First + i].Rect;
                    all = new Vector4(Mathf.Min(all.x, r.x), Mathf.Min(all.y, r.y), Mathf.Max(all.z, r.z), Mathf.Max(all.w, r.w));
                }
                clip.Reach = Mathf.Max(Mathf.Max(-all.x, all.z), Mathf.Max(-all.y, all.w));
                clip.Width = Mathf.Max(all.z - all.x, all.w - all.y);
            }
            tileBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, tiles.Length, 48);
            tileBuffer.SetData(tiles);
            cardBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxQuads, CardStride);
            shadeBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxShades, ShadeStride);
            cardMaterial = new Material(card) { name = "Smoke cards" };
            for (int i = 0; i < pages.Length; i++) cardMaterial.SetTexture("_Page" + i, pages[i]);
            cardMaterial.SetBuffer("_Tiles", tileBuffer);
            cardMaterial.SetBuffer("_Cards", cardBuffer);
            shadeMaterial = new Material(shade) { name = "Smoke shadows" };
            shadeMaterial.SetTexture("_Shades", shadow);
            shadeMaterial.SetBuffer("_ShadeList", shadeBuffer);
        }

        private static Vector4 Four(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

        internal Clip Find(string name) => Array.Find(clips, c => c.Name == name);

        // Direction toward the sun, and a direction's yaw on the map.
        private static Vector3 Sun()
        {
            var sun = RenderSettings.sun;
            return sun != null ? -sun.transform.forward : new Vector3(-.478f, .669f, .569f);
        }
        private static float Yaw(Vector3 way) => Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg;

        /// <summary>1, or -1 when the sun stands on the right: the pictures are mirrored to keep their lit side.</summary>
        internal static float Mirror(Camera camera) => Mathf.DeltaAngle(camera.transform.eulerAngles.y, Yaw(Sun())) > 0f ? -1f : 1f;

        /// <summary>An explosion or a hit, upright on the screen. height: of the contact point above the ground. roll: small
        /// lean on the screen (degrees).</summary>
        internal void Explode(Clip clip, Vector3 contact, float height, float scale, float rate, float born, float roll,
            in Manner manner, Camera camera)
        {
            Transform view = camera.transform;
            float pitch = Mathf.Asin(Mathf.Clamp((view.position - contact).normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
            int best = 0;
            for (int v = 1; v < clip.Views.Length; v++)
                if (Mathf.Abs(clip.Views[v].x - pitch) < Mathf.Abs(clip.Views[best].x - pitch)) best = v;
            Add(new Card
            {
                Clip = clip, Manner = manner, View = best, Anchor = contact, Height = height, Born = born, Rate = rate, Scale = scale,
                ShadeCentre = contact + Vector3.down * height, Shade = clip.Shades.Length > 0 ? 0 : -1,
                ShadeYaw = Yaw(Sun()) - BakedSunYaw, Yaw = view.eulerAngles.y, Mirror = Mirror(camera),
                Cos = Mathf.Cos(roll * Mathf.Deg2Rad), Sin = Mathf.Sin(roll * Mathf.Deg2Rad),
                Softness = .15f + .03f * clip.Width * scale,
            });
        }

        /// <summary>A shot: the recording nearest to the barrel's direction on the screen, turned the last few degrees to match
        /// it exactly. height: of the muzzle above the ground.</summary>
        internal void Fire(Clip clip, Vector3 muzzle, Vector3 direction, float height, float scale, float rate, float born,
            in Manner manner, Camera camera)
        {
            Vector3 sun = Sun();
            float sunYaw = Yaw(sun), gunYaw = Yaw(direction);
            var card = new Card
            {
                Clip = clip, Manner = manner, Anchor = muzzle, Way = direction, Height = height, Shade = -1, Born = born, Rate = rate,
                Scale = scale, Mirror = Mirror(camera), Yaw = gunYaw, Softness = .12f + .01f * clip.Width * scale,
            };
            Face(ref card, camera.transform, true);
            if (clip.Shades.Length > 0)
            {
                float want = sunYaw - gunYaw - BakedSunYaw, miss = 999f;
                for (int s = 0; s < clip.Shades.Length; s++)
                {
                    float d = Mathf.Abs(Mathf.DeltaAngle(want, clip.Shades[s].x));
                    if (d < miss) (miss, card.Shade) = (d, s);
                }
                // The last few degrees are shared between the plume and the direction of the shadow.
                card.ShadeYaw = gunYaw + .5f * Mathf.DeltaAngle(clip.Shades[card.Shade].x, want);
                float higher = height - clip.MuzzleHeight * scale;
                card.ShadeCentre = muzzle + new Vector3(-sun.x * higher / sun.y, -height, -sun.z * higher / sun.y);
            }
            Add(card);
        }

        /// <summary>One piece of a rocket's smoke tail along its way. The pieces look the same from both ends.</summary>
        internal void Trail(Clip clip, Vector3 at, Vector3 way, float height, float scale, float born, in Manner manner, Camera camera)
        {
            var card = new Card
            {
                Clip = clip, Manner = manner, Anchor = at, Way = way, Tail = true, Height = height, Shade = -1, Born = born, Rate = 1f,
                Scale = scale, Mirror = Mirror(camera), Softness = .3f,
            };
            Face(ref card, camera.transform, true);
            Add(card);
        }

        // The way of a barrel or tail as the eye sees it: right and up on the screen, and away from the eye. Near the edge of the
        // screen a line that runs away from the camera leans toward the middle (up to 22 degrees), and shows another side.
        private static Vector3 Seen(in Card card, Transform view)
        {
            Vector3 to = card.Anchor - view.position;
            float away = Vector3.Dot(card.Way, to.normalized);
            float inward = Vector3.Dot(card.Way, view.forward) / Mathf.Max(.1f, Vector3.Dot(to, view.forward));
            var flat = new Vector2(Vector3.Dot(card.Way, view.right) - Vector3.Dot(to, view.right) * inward,
                Vector3.Dot(card.Way, view.up) - Vector3.Dot(to, view.up) * inward).normalized * Mathf.Sqrt(Mathf.Max(0f, 1f - away * away));
            return new Vector3(flat.x * card.Mirror, flat.y, away);
        }

        // Picks the recording that shows this barrel or tail best from where the camera stands (pick), and the last degrees it
        // still has to turn on the screen. A camera that only moves changes the latter: the smoke keeps its recording.
        private static void Face(ref Card card, Transform view, bool pick)
        {
            Clip clip = card.Clip;
            float roll = 0f;
            Vector3 here = Seen(card, view);
            if (card.Tail)
            {
                float best = -1f;
                for (int v = 0; pick && v < clip.Aims.Length; v++)
                {
                    float d = Mathf.Abs(Vector3.Dot(clip.Aims[v], here));
                    if (d > best) (best, card.View) = (d, v);
                }
                Vector3 aim = clip.Aims[card.View];
                if (Vector3.Dot(aim, here) < 0f) aim = -aim;
                roll = Mathf.Atan2(here.y, here.x) - Mathf.Atan2(aim.y, aim.x);
            }
            else
            {
                Vector3 to = card.Anchor - view.position;
                // Right below the camera no side shows more than another.
                float side = to.x * to.x + to.z * to.z > .03f * to.sqrMagnitude ? Yaw(to) : view.eulerAngles.y;
                float turn = (side - card.Yaw) * card.Mirror, miss = 999f;
                for (int v = 0; pick && v < clip.Views.Length; v++)
                {
                    float d = Mathf.Abs(Mathf.DeltaAngle(turn, clip.Views[v].y));
                    if (d < miss) (miss, card.View) = (d, v);
                }
                var now = new Vector2(here.x, here.y);
                if (now.magnitude >= .2f) roll = Vector2.SignedAngle(clip.Aims[card.View], now) * Mathf.Deg2Rad;
            }
            (card.Cos, card.Sin) = (Mathf.Cos(roll), Mathf.Sin(roll));
        }

        /// <summary>Glow in the air without a recording: a flash that dies within life seconds, or life 0 for this frame only.</summary>
        internal void Shine(Vector3 point, float radius, Vector4 colour, float born = 0f, float life = 0f)
        {
            if (flashCount < MaxFlashes)
                flashes[flashCount++] = new Flash { Point = point, Radius = radius, Colour = colour, Born = born, Life = life };
        }

        private void Add(in Card card)
        {
            if (count < MaxCards) { cards[count++] = card; return; }
            int spent = 0;      // the card nearest to its end makes room
            float most = -1f;
            for (int i = 0; i < count; i++)
            {
                float done = (card.Born - cards[i].Born) / Length(cards[i]);
                if (done > most) (most, spent) = (done, i);
            }
            cards[spent] = card;
        }

        private static float Length(in Card card) => card.Manner.Life > 0f ? card.Manner.Life : card.Clip.End / card.Rate;

        /// <summary>Recorded picture at time t: the two pictures, the blend between them and the fade-out after the last one.</summary>
        private static int Frame(Clip clip, float t, bool loop, out int next, out float blend, out float fade)
        {
            int last = clip.Count - 1;
            (next, blend, fade) = (last, 0f, 1f);
            if (t >= clip.Time[last])
            {
                float rest = Mathf.Clamp01((t - clip.Time[last]) / Mathf.Max(.01f, clip.End - clip.Time[last]));
                if (loop) (next, blend) = (0, rest);
                else fade = 1f - rest;
                return last;
            }
            int lo = 0, hi = last;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (clip.Time[mid] <= t) lo = mid; else hi = mid;
            }
            next = lo + 1;
            blend = Mathf.Clamp01((t - clip.Time[lo]) / (clip.Time[next] - clip.Time[lo]));
            return lo;
        }

        /// <summary>Brightness 0..1 that reaches zero smoothly at heat = least; cutting it off there shows as a flicker.</summary>
        internal static float Ease(float heat, float power, float least)
        {
            float low = Mathf.Pow(least, power);
            return heat <= least ? 0f : (Mathf.Pow(heat, power) - low) / (1f - low);
        }

        /// <summary>Heat of a recording at time t (0..1 of its peak) and where it sits in the world, measured from the anchor.</summary>
        internal static float Heat(Clip clip, float t, float yaw, float mirror, float scale, out Vector3 at)
        {
            at = Vector3.up;
            if (t < 0f || t >= clip.End || clip.PeakLight <= 0f) return 0f;
            int f = Frame(clip, t, false, out int next, out float blend, out _);
            Vector4 light = Vector4.Lerp(clip.Light[f], clip.Light[next], blend);
            at = Turned(light, yaw, mirror, scale);
            return Mathf.Max(0f, light.x) / clip.PeakLight;
        }

        private static Vector3 Turned(Vector4 light, float yaw, float mirror, float scale)
        {
            float cos = Mathf.Cos(yaw * Mathf.Deg2Rad), sin = Mathf.Sin(yaw * Mathf.Deg2Rad), side = light.y * mirror;
            return new Vector3(side * cos + light.z * sin, light.w, light.z * cos - side * sin) * scale;
        }

        internal void Draw(Camera camera, float clock)
        {
            (Drawn, Shaded, quads) = (0, 0, 0);
            if (camera == null || count + flashCount == 0) return;
            Transform view = camera.transform;
            (eye, ahead, right, up, near) = (view.position, view.forward, view.right, view.up, camera.nearClipPlane + .5f);
            sinPitch = Mathf.Max(.2f, -ahead.y);
            cosPitch = Mathf.Sqrt(1f - sinPitch * sinPitch);
            tall = Mathf.Tan(camera.fieldOfView * .5f * Mathf.Deg2Rad);
            wide = tall * camera.aspect;
            // The player can move and turn the camera while the smoke still hangs there. (!= overlooks a sixth of a degree.)
            bool turned = view.rotation != facing, moved = turned || view.position != standing;
            if (turned) facing = view.rotation;
            if (moved) standing = view.position;
            for (int i = 0; i < count;)
            {
                float age = clock - cards[i].Born;
                if (age >= Length(cards[i])) { cards[i] = cards[--count]; cards[count] = default; continue; }
                if (moved && cards[i].Way != Vector3.zero) Face(ref cards[i], view, turned);
                if (age >= 0f) Place(cards[i], age);     // smoke behind a rocket waits until the drawn rocket has passed
                i++;
            }
            for (int i = 0; i < flashCount;)
            {
                ref Flash flash = ref flashes[i];
                float left = flash.Life > 0f ? 1f - Mathf.Clamp01((clock - flash.Born) / flash.Life) : 1f;
                if (left > 0f) Halo(flash.Point, flash.Radius, flash.Colour * (left * left), .8f, 0f, 9f);
                if (left > 0f && flash.Life > 0f) i++;
                else flashes[i] = flashes[--flashCount];
            }
            var bounds = new Bounds(eye, Vector3.one * 4000f);
            if (Shaded > 0)
            {
                Vector3 sun = Sun();
                var lamp = RenderSettings.sun;
                Color sky = RenderSettings.ambientSkyColor.linear;
                Color direct = lamp != null ? lamp.color.linear * (lamp.intensity * Mathf.Max(.05f, sun.y)) : Color.white;
                float left = lamp != null ? 1f - lamp.shadowStrength : .15f;
                float Left(float s, float d) => (s + d * left) / Mathf.Max(1e-3f, s + d);
                shadeMaterial.SetVector("_ShadeColour", new Vector4(Left(sky.r, direct.r), Left(sky.g, direct.g), Left(sky.b, direct.b)));
                shadeMaterial.SetVector("_SunSlope", new Vector4(sun.x, sun.z) / Mathf.Max(.05f, sun.y));
                shadeBuffer.SetData(shades, 0, 0, Shaded);
                Graphics.RenderPrimitives(new RenderParams(shadeMaterial) { worldBounds = bounds, camera = camera },
                    MeshTopology.Triangles, 36, Shaded);
            }
            if (quads == 0) return;
            Array.Sort(depths, order, 0, quads);        // far cards first
            for (int i = 0; i < quads; i++) sorted[i] = data[order[i]];
            cardBuffer.SetData(sorted, 0, 0, quads);
            cardMaterial.SetFloat("_Haze", RenderSettings.fog ? 1f : 0f);
            Graphics.RenderPrimitives(new RenderParams(cardMaterial) { worldBounds = bounds, camera = camera },
                MeshTopology.Triangles, 6, quads);
        }

        // One card of this frame, with its halo and its shadow.
        private void Place(in Card card, float age)
        {
            Clip clip = card.Clip;
            Manner manner = card.Manner;
            float t = age * card.Rate, life = Length(card);
            bool loop = life * card.Rate > clip.End + 1e-3f;
            if (loop) t %= clip.End;
            Vector3 to = card.Anchor - eye;
            float depth = Vector3.Dot(to, ahead);
            if (depth < near) return;
            float scale = card.Scale * (manner.Far ? Mathf.Clamp(depth / 22f, 1f, 1.55f) : 1f);
            int f = Frame(clip, t, loop, out int next, out float blend, out float fade);
            if (manner.FadeIn > 0f) fade *= Mathf.Min(1f, age / manner.FadeIn);
            if (manner.FadeOut > 0f) fade *= Mathf.Min(1f, (life - age) / manner.FadeOut);
            int first = clip.First + card.View * clip.Count, a = first + f, b = first + next;
            // How far the ground under the lowest corner of the card lies in front of the anchor.
            Vector4 ra = tiles[a].Rect, rb = tiles[b].Rect;
            float x0 = Mathf.Min(ra.x, rb.x) * card.Sin, x1 = Mathf.Max(ra.z, rb.z) * card.Sin;
            float y0 = Mathf.Min(ra.y, rb.y) * card.Cos, y1 = Mathf.Max(ra.w, rb.w) * card.Cos;
            float low = (Mathf.Min(x0, x1) + Mathf.Min(y0, y1)) * scale;
            float pull = Mathf.Max(0f, (-low * cosPitch - card.Height) / sinPitch) + .12f + .1f * card.Scale + manner.Pull;
            if (manner.Halo > 0f && clip.PeakLight > 0f)
            {
                Vector4 light = Vector4.Lerp(clip.Light[f], clip.Light[next], blend);
                float power = manner.Halo * Ease(light.x / clip.PeakLight * fade, .6f, .002f);
                Vector3 at = Turned(light, card.Yaw, card.Mirror, scale);
                if (power > 0f)
                    Halo(card.Anchor + at, clip.Width * .62f * scale, manner.Glow * power, pull + .6f, manner.Pull + .6f, card.Height + at.y);
            }
            // Bright pictures are flame: the smoke setting only thins what comes after it, and the light of the flash fills most
            // of the shadow below.
            float flame = Mathf.InverseLerp(1f, 2.2f, Mathf.Lerp(tiles[a].Page.y, tiles[b].Page.y, blend));
            if (card.Shade >= 0 && Shaded < MaxShades)
                AddShade(card, f, next, blend, fade * manner.Smoke * (1f - .7f * flame), scale, to, depth);
            if (Outside(to, depth, clip.Reach * scale * (Mathf.Abs(card.Sin) > .1f ? 1.42f : 1f))) return;
            Drawn++;
            Quad(depth - manner.Pull, new CardData
            {
                Anchor = new Vector4(card.Anchor.x, card.Anchor.y, card.Anchor.z, scale),
                Turn = new Vector4(card.Cos, card.Sin, card.Mirror, Mathf.Min(pull, depth * .5f)),
                Look = new Vector4(a, b, blend, fade * Mathf.Lerp(manner.Smoke, 1f, flame)),
                Tint = manner.Tint,
                More = new Vector4(card.Softness, 0f, 0f, 0f),
            });
        }

        private bool Outside(Vector3 to, float depth, float reach) =>
            Mathf.Abs(Vector3.Dot(to, right)) > wide * depth + reach || Mathf.Abs(Vector3.Dot(to, up)) > tall * depth + reach;

        // Fire lights the dust in the air: a soft disc that only adds light. nearer: metres in front of its place when sorting.
        private void Halo(Vector3 point, float radius, Vector4 colour, float pull, float nearer, float height)
        {
            Vector3 to = point - eye;
            float depth = Vector3.Dot(to, ahead);
            if (depth < near || Outside(to, depth, radius)) return;
            // The outer half is too faint for its cut by the ground to show.
            pull = Mathf.Max(pull, (.6f * radius * cosPitch - height) / sinPitch);
            Quad(depth - nearer, new CardData
            {
                Anchor = new Vector4(point.x, point.y, point.z, radius),
                Turn = new Vector4(1f, 0f, 1f, Mathf.Min(pull, depth * .5f)),
                Look = new Vector4(-1f, 0f, 0f, 1f),
                Tint = colour,
                More = new Vector4(.3f + .2f * radius, 0f, 0f, 0f),
            });
        }

        private void Quad(float depth, in CardData quad)
        {
            if (quads >= MaxQuads) return;
            depths[quads] = -depth;
            order[quads] = quads;
            data[quads++] = quad;
        }

        private void AddShade(in Card card, int f, int next, float blend, float strength, float scale, Vector3 to, float depth)
        {
            Clip clip = card.Clip;
            float side = clip.Side * scale;
            if (Outside(to, depth, side)) return;
            float yaw = card.ShadeYaw * Mathf.Deg2Rad, cos = Mathf.Cos(yaw), sin = Mathf.Sin(yaw);
            Vector3 slide = clip.Shades[card.Shade] * scale;      // x = turn, y = right, z = ahead
            int first = clip.ShadeFirst + card.Shade * clip.Count;
            shades[Shaded++] = new ShadeData
            {
                Centre = new Vector4(card.ShadeCentre.x + slide.y * cos + slide.z * sin, card.ShadeCentre.y,
                    card.ShadeCentre.z + slide.z * cos - slide.y * sin, side),
                Turn = new Vector4(cos, sin, strength, Mathf.Max(3f, side * .35f)),
                A = shadeRects[first + f], B = shadeRects[first + next],
                Look = new Vector4(blend, 0f, 0f, 0f),
            };
        }

        public void Dispose()
        {
            tileBuffer?.Release();
            cardBuffer?.Release();
            shadeBuffer?.Release();
            UnityEngine.Object.Destroy(cardMaterial);
            UnityEngine.Object.Destroy(shadeMaterial);
        }
    }
}
