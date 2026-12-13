using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using Random = System.Random;

namespace Rts.Ui
{
    internal sealed class CombatEffects : MonoBehaviour
    {
        private const string Assets = "CombatFx/";
        private const int SandCapacity = 13080;
        private const int TrailSamplesPerSegment = 52;
        private const int MaxLaunchLights = 8;
        // Paket-5 explosions are baked at Blender scale (1 unit = 1 m); these only make them read from the RTS camera.
        private const float ArtilleryBlastScale = 1.5f, RocketBlastScale = .8f, SmallRocketBlastScale = .5f;
        private static readonly Vector3 Wind = new(.42f, .8f, .15f);
        private static readonly Color WhiteSmoke = new(.78f, .81f, .85f, 1);
        private static readonly Color GroundDust = new(.56f, .43f, .28f, 1);
        // Gun smoke: warm grey with a little dust in it (CoH-like), not the blue-white of rocket exhaust.
        private static readonly Color GunSmoke = new(.8f, .78f, .74f, 1);
        private static readonly Color BlackSmoke = new(.18f, .19f, .21f, 1);
        private static readonly Color Hot = new(1f, .44f, .08f, 1);
        private static readonly Color Steel = new(.18f, .16f, .13f, 1);
        // Shell dash colour. The tracer material glows above 1, so bloom keeps the dash readable from the RTS camera.
        private static readonly Color ShellYellow = new(1f, .82f, .32f, 1);
        private static readonly AnimationCurve TaperWidth =
            new(new Keyframe(0, .22f), new Keyframe(.13f, 1), new Keyframe(1, .015f));
        private static readonly AnimationCurve DashWidth = new(new Keyframe(0, 1), new Keyframe(1, 1));
        // Per style: length (m), halo width, core width, smoke life. Shells (cannon, small gun, artillery) are drawn as
        // one short yellowish dash (user 2026-12-11: "bentuknya - aja warna kekuningan"); only rockets keep the halo.
        private static readonly Vector4[] TracerWidths =
        {
            new(2.4f, 0, .15f, .36f), new(1.4f, 0, .075f, .18f),
            new(2.0f, 0, .13f, .26f), new(1.4f, .62f, .23f, 1.5f),
            new(1.4f, .43f, .15f, .9f)
        };
        private static readonly (float Spacing, float Diameter, float Opacity)[] SmokeProfiles =
        {
            (.20f, .28f, .30f), (.09f, .13f, .12f), (.13f, .19f, .16f),
            (.41f, .75f, .57f), (.27f, .42f, .33f)
        };

        private sealed class AtlasBurst
        {
            internal Transform Transform;
            internal MeshRenderer Renderer;
            internal Vector3 Origin;
            internal Vector2 Slope;
            internal float Born, Life, HalfSize, Height, Bias;
            internal int Frames;
            internal bool Artillery;
        }

        // Explosion baked from blender-assets/efek/paket-5-ledakan (Tools/bake_paket5_ledakan.py). Numbers come from
        // the bake: life (s), half size and centre height (m) at the Blender scale.
        private sealed class Baked
        {
            internal Material Material;
            internal float Life, HalfSize, Height;

            internal bool Ready => Material != null && Material.mainTexture != null;
        }

        private sealed class Trace
        {
            internal LineRenderer Halo, Core;
            // Latest Recoil sample: position (m), travel per game frame (m), drawing settings.
            internal Vector3 Point, Step, Direction;
            internal float Length, HaloWidth, CoreWidth;
            internal int Style, Frame;    // Frame: the Recoil frame of the sample
            internal bool Dash;   // Core currently carries the flat dash width curve
            internal bool FromMuzzle;     // never drawn behind Origin (the barrel)
            internal Vector3 Origin;
            internal float MaxLength;
        }

        // Tracer clock in Recoil frames. Advances smoothly with real time (30 per second) and is only steered gently
        // toward half a frame behind the newest sample. Snapshots reach Unity unevenly (two in one rendered frame, then
        // none for two), and a blend restarted at every arrival made fast rounds (4 m per frame) jump and stall
        // (user 2026-12-12, 2 vs 2 squads: "frame pelurunya patah patah"). Rounds fly straight, so drawing each one at
        // sample + velocity * (clock - sample frame) is exact.
        private float tracerClock, arrivalBlend = 1f;
        internal static bool TestArrivalTiming;
        internal static int TestDrawn, TestHeld;  // editor check: tracers drawn, and drawn held at the ahead limit   // editor check only: the old per-arrival blend, for comparison
        private int newestSample = -1;

        private sealed class LaunchLight
        {
            internal Light Source;
            internal float Born, Lifetime, Peak;
        }

        private struct Flight
        {
            internal Vector3 Previous, Origin;
            // Squad shot: drawn shifted by Offset (trooper barrel minus Recoil's muzzle), fading to the real path
            // over OffsetRange metres of flight.
            internal Vector3 Offset;
            internal float OffsetRange;
            internal int Frame, Style, Born;
            internal bool FromMuzzle, Finished;
        }

        private readonly struct Sand
        {
            internal readonly Vector4 Start, End, Form, Color;
            internal Sand(BinaryReader data)
            {
                Start = Read(data);
                End = Read(data);
                Form = Read(data);
                Color = Read(data);
            }
            private static Vector4 Read(BinaryReader data) =>
                new(data.ReadSingle(), data.ReadSingle(), data.ReadSingle(), data.ReadSingle());
        }

        private readonly ParticleSystem.Particle[] sandParticles = new ParticleSystem.Particle[SandCapacity];
        private readonly List<AtlasBurst> atlases = new();
        private readonly List<Trace> traces = new();
        private readonly List<LaunchLight> lights = new();
        private readonly Dictionary<int, Flight> flights = new();
        private readonly List<int> expired = new();
        private readonly List<UnityEngine.Object> assets = new();
        private MaterialPropertyBlock tileValues;
        private GalanganPathTest terrain;
        private Sand[] sand;
        private Shader shader;
        private Mesh quad, shard;
        private Material tracer, groundAtlas, metalAtlas, artilleryAtlas;
        private Baked shellBlast, rocketBlast, tankBlast, buildingBlast, energyBlast;
        private ParticleSystem cloud, trailSmoke, fire, sparks, debris, sandEmitter;
        private float clock;
        private int traceCount, snapshot, sandCount, nextPrune;
        private bool paused;

        internal void Initialize(GalanganPathTest map)
        {
            terrain = map;
            tileValues = new MaterialPropertyBlock();
            shader = Resources.Load<Shader>(Assets + "CombatEffects");
            quad = MeshOf("Impact atlas", new[] { new Vector3(-1,-1,0), new Vector3(1,-1,0), new Vector3(1,1,0), new Vector3(-1,1,0) },
                new[] { 0, 2, 1, 0, 3, 2 }, new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up });
            shard = MeshOf("Ejected fragment",
                new[] { new Vector3(0,1.1f,0), new Vector3(0,-.87f,0), new Vector3(-.65f,-.035f,-.45f),
                    new Vector3(.86f,.06f,-.42f), new Vector3(.54f,.13f,.75f), new Vector3(-.74f,-.14f,.49f) },
                new[] { 0,3,2, 0,4,3, 0,5,4, 0,2,5, 1,2,3, 1,3,4, 1,4,5, 1,5,2 });
            // Hot effects go above 1 so the camera bloom picks them up against a bright daylight scene.
            tracer = MaterialOf(0);
            tracer.SetFloat("_Glow", 3.2f);
            groundAtlas = AtlasMaterial("ledakan-tanah", 8);
            metalAtlas = AtlasMaterial("benturan-baja", 4);
            artilleryAtlas = AtlasMaterial("artileri-tanah-debu", 8);
            shellBlast = BakedOf("ledakan-p5-artileri", 3.07f, 5.16f, 2.47f);
            rocketBlast = BakedOf("ledakan-p5-roket", 2.8f, 8.16f, 2.87f);
            tankBlast = BakedOf("ledakan-p5-tank", 4.27f, 9.45f, 2.87f);
            buildingBlast = BakedOf("ledakan-p5-bangunan", 4.6f, 12.89f, 2.07f);
            energyBlast = BakedOf("ledakan-p5-energi", 3.87f, 10.74f, 1.47f);
            var source = Resources.Load<TextAsset>(Assets + "artileri-tanah-pasir");
            if (source != null)
            {
                using var data = new BinaryReader(new MemoryStream(source.bytes));
                sand = new Sand[data.BaseStream.Length / 64];
                for (int i = 0; i < sand.Length; i++) sand[i] = new Sand(data);
            }

            var sphereObject = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var sphere = sphereObject.GetComponent<MeshFilter>().sharedMesh;
            sphereObject.SetActive(false);
            Destroy(sphereObject);
            cloud = Emitter("Smoke and dust", MaterialOf(1), 4000, null, 0, 2.4f);
            trailSmoke = Emitter("Continuous projectile smoke", cloud.GetComponent<ParticleSystemRenderer>().sharedMaterial,
                6400, null, 0, 2.4f);
            fire = Emitter("Volumetric fire", Glowing(MaterialOf(2), 2.4f), 260, sphere, -.03f, 1.35f, cooling: true);
            sparks = Emitter("Burning sparks", Glowing(MaterialOf(0), 2.6f), 22000, shard, .85f, .62f);
            debris = Emitter("Debris", MaterialOf(0), 24000, shard, 1f, .82f);
            sandEmitter = Emitter("Baked artillery sand", MaterialOf(0), SandCapacity, shard, 0, 1);
            sandEmitter.Pause();
        }

        private Mesh MeshOf(string name, Vector3[] vertices, int[] triangles, Vector2[] uv = null)
        {
            var mesh = Own(new Mesh { name = name, vertices = vertices, triangles = triangles });
            if (uv != null) mesh.uv = uv;
            var colors = new Color[vertices.Length];
            Array.Fill(colors, Color.white);
            mesh.colors = colors;
            mesh.RecalculateNormals();
            return mesh;
        }

        private T Own<T>(T asset) where T : UnityEngine.Object
        {
            assets.Add(asset);
            return asset;
        }

        private Material MaterialOf(float mode)
        {
            var material = Own(new Material(shader));
            material.SetFloat("_Mode", mode);
            return material;
        }

        private static Material Glowing(Material material, float glow)
        {
            material.SetFloat("_Glow", glow);
            return material;
        }

        private Material AtlasMaterial(string resource, int columns)
        {
            var material = MaterialOf(3);
            material.mainTexture = Resources.Load<Texture2D>(Assets + resource);
            material.SetVector("_Grid", new Vector4(columns, 4, 0, 0));
            return material;
        }

        private Baked BakedOf(string resource, float life, float halfSize, float height) =>
            new() { Material = AtlasMaterial(resource, 8), Life = life, HalfSize = halfSize, Height = height };

        // Billboard pushed toward the camera by most of its size so the lower half is not cut by the terrain.
        private bool Blast(Baked fx, Vector3 point, float scale)
        {
            if (fx == null || !fx.Ready) return false;
            Atlas(fx.Material, point, fx.Life, fx.HalfSize * scale, fx.Height * scale, fx.HalfSize * scale * .6f, 32);
            return true;
        }

        private ParticleSystem Emitter(string name, Material material, int maximum, Mesh mesh,
            float gravity, float endSize, bool cooling = false)
        {
            var owner = new GameObject(name);
            owner.transform.SetParent(transform, false);
            var system = owner.AddComponent<ParticleSystem>();
            system.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = system.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.useUnscaledTime = true;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            main.maxParticles = maximum;
            main.gravityModifier = gravity;
            main.startSize3D = mesh != null;
            main.startRotation3D = mesh != null;
            main.playOnAwake = false;
            main.loop = true;
            var emission = system.emission;
            emission.enabled = false;
            var shape = system.shape;
            shape.enabled = false;
            var size = system.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1, endSize > 1.01f
                ? new AnimationCurve(new Keyframe(0, 1), new Keyframe(.16f, Mathf.Lerp(1, endSize, .55f)), new Keyframe(1, endSize))
                : AnimationCurve.Linear(0, 1, 1, endSize));
            var fade = system.colorOverLifetime;
            fade.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(cooling
                    ? new[] { new GradientColorKey(new Color(1, .98f, .86f), 0), new GradientColorKey(new Color(1, .59f, .37f), .24f),
                              new GradientColorKey(new Color(.9f, .26f, .095f), .53f), new GradientColorKey(new Color(.22f, .23f, .26f), .88f) }
                    : new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(1, .19f), new GradientAlphaKey(0, 1) });
            fade.color = gradient;
            var renderer = system.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sortMode = ParticleSystemSortMode.Distance;
            renderer.renderMode = mesh != null ? ParticleSystemRenderMode.Mesh : ParticleSystemRenderMode.Billboard;
            renderer.mesh = mesh;
            renderer.SetActiveVertexStreams(new List<ParticleSystemVertexStream>
            {
                ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Normal,
                ParticleSystemVertexStream.Color, ParticleSystemVertexStream.UV
            });
            system.Play();
            return system;
        }

        internal void Pause(bool value)
        {
            paused = value;
            foreach (var particles in new[] { cloud, trailSmoke, fire, sparks, debris })
            {
                if (value) particles.Pause();
                else particles.Play();
            }
        }

        internal void BeginSnapshot(int frame)
        {
            snapshot = frame;
            newestSample = frame;
            traceCount = 0;
        }

        internal void EndSnapshot()
        {
            for (int i = traceCount; i < traces.Count; i++)
            {
                traces[i].Halo.enabled = false;
                traces[i].Core.enabled = false;
            }
            if (snapshot < nextPrune) return;
            nextPrune = snapshot + 30;
            expired.Clear();
            foreach (var pair in flights)
                if (snapshot - pair.Value.Frame > 20) expired.Add(pair.Key);
            foreach (var id in expired) flights.Remove(id);
        }

        private static int Style(string type) => type switch
        {
            "kecil" => 1, "artileri" => 2, "roket" => 3, "roket_kecil" => 4, _ => 0
        };

        internal void Projectile(Vector3 point, Vector3 velocity, int id = -1, string type = "")
        {
            int style = Style(type);
            var settings = TracerWidths[style];
            Vector3 direction = velocity.normalized;
            if (id >= 0 && flights.TryGetValue(id, out Flight shifted) && shifted.OffsetRange > 0f)
            {
                float flown = Vector3.Distance(point, shifted.Origin - shifted.Offset);
                point += shifted.Offset * Mathf.Clamp01(1f - flown / shifted.OffsetRange);
                // While it closes the gap the round flies the straight line from the barrel (Origin): its tail points
                // back at the barrel, not along Recoil's own line a little beside it (user 2026-12-12: "peluru keluar
                // belum pas di larasnya").
                if (flown < shifted.OffsetRange && (point - shifted.Origin).sqrMagnitude > .01f)
                    direction = (point - shifted.Origin).normalized;
            }
            float length = type.Length == 0 ? 1.4f : settings.x;
            if (id >= 0)
            {
                if (!flights.TryGetValue(id, out Flight state))
                    state = new Flight { Origin = point, Previous = point, Style = style };
                if (state.Finished) return;
                AdvanceTrail(ref state, point);
                flights[id] = state;
                if (state.FromMuzzle)
                    length = Mathf.Min(length, Mathf.Max(0, Vector3.Dot(point - state.Origin, direction)));
            }
            if (length < .04f || velocity.sqrMagnitude < .0001f) return;
            if (traceCount == traces.Count)
                traces.Add(new Trace { Halo = CreateTrace(), Core = CreateTrace() });
            var trace = traces[traceCount++];
            // Keep tracers readable when the RTS camera zooms out (47 is the default view size).
            float widen = Mathf.Sqrt(Mathf.Max(1f, terrain.View.orthographicSize / 47f));
            trace.Point = point;
            trace.Step = velocity / 8f;   // Recoil velocity is elmos per game frame
            trace.Direction = direction;
            trace.Length = length;
            trace.Frame = snapshot;
            Flight drawn = default;
            trace.FromMuzzle = id >= 0 && flights.TryGetValue(id, out drawn) && drawn.FromMuzzle;
            trace.Origin = trace.FromMuzzle ? drawn.Origin : point;
            trace.MaxLength = type.Length == 0 ? 1.4f : settings.x;
            trace.HaloWidth = settings.y * widen;
            trace.CoreWidth = settings.z * widen;
            trace.Style = style;
            Draw(trace);
        }

        /// <summary>A squad trooper fired this projectile from offset (metres) beside Recoil's single muzzle.</summary>
        internal void OffsetProjectile(int id, Vector3 offset, float range)
        {
            if (id < 0 || !flights.TryGetValue(id, out Flight flight)) return;
            flight.Offset = offset;
            flight.OffsetRange = range;
            flights[id] = flight;
        }

        // Test hook: head of every visible tracer (MapEditorCheck "shots" stage).
        internal int TestTracers(List<Vector3> heads)
        {
            heads.Clear();
            for (int i = 0; i < traceCount; i++)
                if (traces[i].Core.enabled) heads.Add(traces[i].Core.GetPosition(0));
            return heads.Count;
        }

        // Called every rendered frame: moves the tracers smoothly between the 30 Hz Recoil samples.
        internal void Present(float blend)
        {
            arrivalBlend = Mathf.Clamp01(blend);
            if (newestSample >= 0)
            {
                float target = newestSample - .5f, dt = Mathf.Min(.1f, Time.unscaledDeltaTime);
                if (Mathf.Abs(target - tracerClock) > 4f) tracerClock = target;   // first sample, pause or long stall
                else tracerClock += dt * 30f + (target - tracerClock) * Mathf.Min(1f, dt * 3f);
            }
            for (int i = 0; i < traceCount; i++) Draw(traces[i]);
        }

        private void Draw(Trace trace)
        {
            float ahead = TestArrivalTiming ? arrivalBlend - 1f : Mathf.Clamp(tracerClock - trace.Frame, -1.5f, 1.5f);
            TestDrawn++;
            if (!TestArrivalTiming && tracerClock - trace.Frame > 1.5f) TestHeld++;
            Vector3 point = trace.Point + trace.Step * ahead;
            if (trace.FromMuzzle)
            {
                // Out of the barrel: the tail never reaches behind it, the head never behind it either.
                float flown = Vector3.Dot(point - trace.Origin, trace.Direction);
                if (flown <= .04f) { trace.Halo.enabled = trace.Core.enabled = false; return; }
                trace.Length = Mathf.Min(trace.MaxLength, flown);
            }
            if (trace.Style <= 2)
            {
                // Shell: one flat yellowish dash, no halo.
                trace.Halo.enabled = false;
                if (!trace.Dash) { trace.Core.widthCurve = DashWidth; trace.Dash = true; }
                DrawTrace(trace.Core, point, trace.Direction, trace.Length, trace.CoreWidth, ShellYellow, ShellYellow);
                return;
            }
            if (trace.Dash) { trace.Core.widthCurve = TaperWidth; trace.Dash = false; }
            var halo = new Color(1, .55f, .17f, .62f);
            var core = new Color(1, .94f, .73f, 1);
            DrawTrace(trace.Halo, point, trace.Direction, trace.Length, trace.HaloWidth, halo, WithAlpha(halo, 0));
            DrawTrace(trace.Core, point, trace.Direction, trace.Length, trace.CoreWidth, core, WithAlpha(core, 0));
        }

        private LineRenderer CreateTrace()
        {
            var line = new GameObject("Projectile tracer").AddComponent<LineRenderer>();
            line.transform.SetParent(transform, false);
            line.sharedMaterial = tracer;
            line.positionCount = 3;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.widthCurve = TaperWidth;
            return line;
        }

        private static void DrawTrace(LineRenderer line, Vector3 point, Vector3 direction, float length, float width,
            Color head, Color tail)
        {
            line.enabled = true;
            line.widthMultiplier = width;
            line.startColor = head;
            line.endColor = tail;
            line.SetPosition(0, point);
            line.SetPosition(1, point - direction * length * .13f);
            line.SetPosition(2, point - direction * length);
        }

        internal void FinishProjectile(int id, Vector3 impact)
        {
            if (id < 0 || !flights.TryGetValue(id, out Flight flight) || flight.Finished) return;
            AdvanceTrail(ref flight, impact);
            flight.Finished = true;
            flights[id] = flight;
        }

        private void AdvanceTrail(ref Flight state, Vector3 point)
        {
            state.Frame = snapshot;
            // Shells (cannon, small gun, artillery) leave a thin, faint smoke line from the gun to the target that
            // vanishes in about half a second. Rockets keep their thicker, longer trail.
            Vector3 from = state.Previous;
            float length = Vector3.Distance(from, point);
            if (length > .001f && length < 46f)
            {
                var profile = SmokeProfiles[state.Style];
                int count = Mathf.Min(Mathf.CeilToInt(length / profile.Spacing), TrailSamplesPerSegment);
                // Cover the entire sample interval even when the particle budget reduces its density.
                float diameter = Mathf.Max(profile.Diameter, length / count * 1.5f);
                var tint = WithAlpha(WhiteSmoke, profile.Opacity);
                Vector3 drift = Wind * (state.Style == 2 ? .85f : .65f);
                for (int i = 0; i < count; i++)
                    Emit(trailSmoke, Vector3.Lerp(from, point, (i + .5f) / count), drift,
                        diameter * (state.Style <= 2 ? .5f : 1f),
                        state.Style <= 2 ? .4f : TracerWidths[state.Style].w,
                        state.Style <= 2 ? WithAlpha(GunSmoke, .1f) : tint);
            }
            state.Previous = point;
        }

        // smoke < 1: lighter gun smoke (squad troopers: six small guns firing in turn).
        internal void Muzzle(int id, Vector3 point, Vector3 direction, float scale, string style, int seed, float smoke = 1f)
        {
            int type = Style(style);
            if (id >= 0)
                flights[id] = new Flight { Origin = point, Previous = point, Frame = snapshot, Born = snapshot,
                    Style = type, FromMuzzle = true };
            bool artillery = type == 2;
            bool cannon = type <= 2;
            bool small = type == 1;
            float muzzleSize = cannon ? Mathf.Max(.42f, scale) : scale;
            var r = new Random(seed);
            int lobes = artillery || small ? 3 : 5;
            for (int j = 0; j < lobes; j++)
            {
                float size = cannon ? (j == 0 ? 1.6f : 1.4f - j * .16f) : .55f + j * .06f;
                float length = (cannon ? .42f : .18f) * j;
                float life = small ? .16f : cannon ? .20f - .01f * j : .14f;
                float speed = artillery ? .95f : cannon ? 2.2f : 3f;
                Emit(fire, point + direction * (length * muzzleSize), direction * (speed * muzzleSize),
                    size * muzzleSize, life, Color.white);
            }
            if (cannon) IlluminateMuzzle(point + direction * (.30f * scale), scale, artillery);
            if (cannon)
            {
                // Gun smoke left hanging at the muzzle (CoH-like): a broad billow pushed out of the barrel that
                // spreads sideways, stays low and drifts for several seconds. The shell itself leaves no trail.
                Vector3 side = Vector3.Cross(Vector3.up, direction).normalized;
                int hang = Mathf.RoundToInt((small ? 10 : artillery ? 30 : 24) * smoke);
                for (int i = 0; i < hang; i++)
                {
                    float push = Range(r, .3f, artillery ? 5f : 4f);
                    float wide = Range(r, -1f, 1f) * (.4f + push * .35f);
                    Vector3 at = point + (direction * push + side * wide + Vector3.up * Range(r, -.2f, .4f)) * muzzleSize;
                    Vector3 drift = (direction * Range(r, .15f, .7f) + side * (wide * .25f) + Vector3.up * .08f) * muzzleSize
                        + Wind * .4f;
                    Emit(cloud, at, drift, Range(r, 1.7f, 3.2f) * muzzleSize * (artillery ? 1.5f : 1f) * Mathf.Sqrt(smoke),
                        Range(r, small ? .7f : 1.1f, small ? 1.2f : 2.1f), WithAlpha(GunSmoke, small ? .45f : .66f));
                }
                // Blast dust: the muzzle blast lifts soil off the ground under and in front of the gun.
                if (!small)
                {
                    float ground = terrain.SurfaceHeight(point);
                    if (point.y - ground < 4.5f)
                    {
                        int dust = artillery ? 22 : 16;
                        for (int i = 0; i < dust; i++)
                        {
                            float a = Range(r, -1.3f, 1.3f);
                            Vector3 out_ = (direction * Mathf.Cos(a) + side * Mathf.Sin(a));
                            out_.y = 0;
                            out_.Normalize();
                            Vector3 at = point + direction * (1.2f * muzzleSize) + out_ * Range(r, .3f, 2.4f) * muzzleSize;
                            at.y = terrain.SurfaceHeight(at) + .25f;
                            Emit(cloud, at, out_ * Range(r, 1.2f, 3.2f) * muzzleSize + Vector3.up * Range(r, .2f, .7f),
                                Range(r, 1.1f, 2.2f) * muzzleSize, Range(r, .9f, 1.7f), WithAlpha(GroundDust, .55f));
                        }
                    }
                }
            }
            int puffs = small ? 5 : cannon ? 8 : type == 4 ? 3 : 11;
            for (int i = 0; i < puffs; i++)
            {
                Vector3 spread = Direction(r, -.15f) * Range(r, .1f, .55f);
                float life = small ? Range(r, .28f, .48f) : cannon ? Range(r, .40f, .72f) : Range(r, .55f, 1.4f);
                Emit(cloud, point + (direction * Range(r, .12f, .55f) + spread) * muzzleSize,
                    (direction * Range(r, .5f, 1.8f) + Vector3.up * .5f + spread) * muzzleSize,
                    Range(r, .45f, .9f) * muzzleSize, life, WithAlpha(cannon ? GunSmoke : WhiteSmoke, small ? .42f : .5f));
            }
        }

        private void IlluminateMuzzle(Vector3 position, float scale, bool artillery)
        {
            LaunchLight flash = lights.Find(light => !light.Source.enabled);
            if (flash == null && lights.Count < MaxLaunchLights)
            {
                var lamp = new GameObject("Muzzle point light").AddComponent<Light>();
                lamp.transform.SetParent(transform, false);
                lamp.type = LightType.Point;
                lamp.shadows = LightShadows.None;
                lamp.color = new Color(1f, .75f, .42f);
                flash = new LaunchLight { Source = lamp };
                lights.Add(flash);
            }
            if (flash == null)
            {
                flash = lights[0];
                foreach (var light in lights)
                    if (light.Source.intensity < flash.Source.intensity) flash = light;
            }
            flash.Born = clock;
            flash.Lifetime = artillery ? .105f : .135f;
            flash.Peak = (artillery ? 36f : 29f) * scale;
            flash.Source.transform.position = position;
            flash.Source.range = 2.1f + 7.5f * scale;
            flash.Source.intensity = flash.Peak;
            flash.Source.enabled = true;
        }

        internal void Impact(string style, Vector3 point, Vector3 incoming, float scale, int seed)
        {
            var r = new Random(seed);
            if (style == "artileri")
            {
                // Paket-5 artillery blast (user 2026-12-12); the older dust atlas + baked sand stays as fallback.
                if (!Blast(shellBlast, point, ArtilleryBlastScale))
                    Atlas(artilleryAtlas, point, 3f, 17f, 3.6f, 6.75f, 32, true);
                Emit(fire, point + Vector3.up * .34f, Vector3.zero, 2.5f, .125f, Color.white);
                return;
            }
            if (style == "baja")
            {
                scale *= .86f;
                Atlas(metalAtlas, point, .95f, 5f * scale, .55f * scale, .75f * scale, 16);
                Spray(sparks, r, point, 34, 2.2f, 8f, .036f, .08f, .14f, .58f, Hot,
                    -incoming.normalized, .1f, 1.1f, 4f);
                Spray(debris, r, point, 11, 1.5f, 5f, .055f, .14f, .22f, .7f, Steel, -incoming.normalized, .1f, .7f);
                return;
            }
            scale *= 1.45f;
            Atlas(groundAtlas, point, 49f / 24, 6f * scale, 2f * scale, 2.875f * scale, 32);
            Spray(debris, r, point, 168, 3.8f * scale, 11.5f * scale, .06f, .27f, .55f, 1.4f, GroundDust, Vector3.up, .25f, .65f);
            Spray(sparks, r, point, 24, 4f * scale, 12f * scale, .035f, .08f, .2f, .55f, Hot, Vector3.up, .2f, .7f, 3f);
        }

        internal void FallbackImpact(Vector3 point, bool small, bool ground, int seed)
        {
            var r = new Random(seed);
            Emit(fire, point, Vector3.up * .4f, small ? .54f : 1.55f, small ? .30f : .49f, Color.white);
            Color smoke = ground ? GroundDust : BlackSmoke;
            for (int i = 0; i < (small ? 5 : 10); i++)
                Emit(cloud, point, Direction(r, .18f) * Range(r, .35f, 1.8f), Range(r, .45f, 1.1f),
                    Range(r, .45f, .95f), WithAlpha(smoke, .58f));
            Spray(sparks, r, point, small ? 14 : 28, 1.3f, small ? 4.2f : 6.2f,
                .04f, .09f, .15f, .5f, Hot, Vector3.up, .2f, .3f, 3.5f);
        }

        // Test hook (MapEditorCheck "ledakan" stage): 0 artillery, 1 rocket, 2 tank, 3 building, 4 F1 energy.
        internal void TestBlast(int kind, Vector3 point)
        {
            point.y = terrain.SurfaceHeight(point);
            if (kind == 0) Impact("artileri", point, Vector3.down, 1, 7);
            else if (kind == 1) Blast(rocketBlast, point, RocketBlastScale);
            else Death(point, kind == 3 ? 6f : 3.8f, kind == 3, 7, kind == 4);
        }

        // Rocket landing (v2_impact carries no weapon style, so the tracked flight tells). False = not a rocket.
        internal bool RocketImpact(int id, Vector3 point, int seed)
        {
            if (id < 0 || !flights.TryGetValue(id, out Flight flight) || flight.Style < 3) return false;
            bool small = flight.Style == 4;
            if (!Blast(rocketBlast, point, small ? SmallRocketBlastScale : RocketBlastScale)) return false;
            var r = new Random(seed);
            Spray(sparks, r, point, small ? 18 : 36, 2f, small ? 6f : 9f, .035f, .08f, .2f, .6f, Hot, Vector3.up, .2f, .4f, 3f);
            return true;
        }

        internal void ArtilleryUnitImpact(Vector3 point, Vector3 normal, Vector3 incoming, int seed)
        {
            var r = new Random(seed);
            Vector3 reflection = Vector3.Reflect(incoming.normalized, normal.normalized);
            Flash(r, point + normal * .35f, 1.1f, .45f, 3, .50f);
            Spray(sparks, r, point, 650, 6, 34, .025f, .052f, .35f, 1.4f, Hot,
                reflection * .45f + normal * .35f, -.95f, 1, 5);
            Spray(sparks, r, point, 180, 15, 45, .025f, .043f, .15f, .5f, Hot, reflection, -.95f, 1.8f, 6);
            Spray(debris, r, point, 105, 2, 14, .025f, .07f, .35f, 1f, Steel, normal, -.4f, .6f);
            for (var i = 0; i < 4; i++)
                Emit(cloud, point + normal * .4f, Wind, 1.12f, Range(r, 2.4f, 4.5f), WithAlpha(BlackSmoke, .8f));
        }

        // energy = Faction 1 T2 machine (secret energy core): teal blast instead of the fuel fire.
        internal void Death(Vector3 point, float radius, bool building, int seed, bool energy = false)
        {
            var r = new Random(seed);
            point.y = terrain.SurfaceHeight(point);
            // Paket-5 blasts replace the procedural fireball and smoke; 3D sparks and debris stay on top.
            // Reference sizes: a light tank dies with radius 3.8, the building blast matches a ~11 m footprint.
            bool baked = building
                ? Blast(buildingBlast, point, Mathf.Clamp(radius / 6f, .7f, 2.2f))
                : Blast(energy ? energyBlast : tankBlast, point, Mathf.Clamp(radius / 3.8f, .6f, 2.2f));
            if (!baked)
                DeathCloud(r, point, radius, building);
            int multiplier = building ? 2 : 1;
            float size = building ? 1.6f : 1f;
            var origin = point + Vector3.up * radius * .44f;
            Spray(sparks, r, origin, 2200 * multiplier, 8, 30 * (building ? 1.32f : 1f),
                .02f * size, .043f * size, .5f, 1.7f, Hot, Vector3.zero, -.1f, 0, 4.5f);
            Spray(debris, r, origin, 1400 * multiplier, 4, 22, .05f * size, .22f * size, .55f, 1.9f, Steel, Vector3.zero, 0, 0);
            Spray(debris, r, point + Vector3.up * .24f, 700 * multiplier, 2, 9, .06f * size, .2f * size,
                .55f, 1.8f, GroundDust, Vector3.zero, .5f, 0);
            Spray(debris, r, origin, 28 * multiplier, 5, 13, .25f, building ? 1f : .6f,
                1.0f, 2.5f, Steel, Vector3.zero, .35f, 0);
            if (building)
                Spray(debris, r, origin, 900, 3, 15, .08f, .35f, .6f, 2.1f,
                    new Color(.36f,.34f,.29f), Vector3.zero, .30f, 0);
        }

        // Small fiery burst for one armoured squad trooper exploding into pieces (lighter than a vehicle Death).
        internal void TrooperDeath(Vector3 point, int seed)
        {
            var r = new Random(seed);
            point.y = terrain.SurfaceHeight(point);
            var chest = point + Vector3.up * 1.15f;
            if (!Blast(rocketBlast, point, SmallRocketBlastScale * .58f))
                Flash(r, chest, .95f, .38f, 4, .45f);
            IlluminateMuzzle(chest, .95f, false);
            Spray(sparks, r, chest, 55, 2.5f, 9.5f, .025f, .06f, .18f, .55f, Hot, Vector3.up, .15f, .35f, 3.8f);
            for (int i = 0; i < 5; i++)
                Emit(cloud, chest + Direction(r, .05f) * .35f, Direction(r, .2f) * Range(r, .6f, 1.8f) + Wind * .4f,
                    Range(r, .7f, 1.25f), Range(r, .7f, 1.35f), WithAlpha(BlackSmoke, .55f));
        }

        // Procedural death fireball and smoke, used when the paket-5 atlases are missing.
        private void DeathCloud(Random r, Vector3 point, float radius, bool building)
        {
            Flash(r, point + Vector3.up * (.45f * radius), radius, building ? 1.5f : 1.15f,
                building ? 11 : 7, building ? .75f : .55f);
            for (int i = 0; i < 22; i++)
            {
                float a = i / 22f * Mathf.PI * 2;
                var outward = new Vector3(Mathf.Cos(a), .10f, Mathf.Sin(a));
                Emit(cloud, point + outward * (.48f * radius) + Vector3.up * (.28f * radius),
                    outward * (radius * 1.3f), radius, Range(r, 2.1f, building ? 5.8f : 4f), WithAlpha(GroundDust, .9f));
            }
            for (int i = 0; i < (building ? 14 : 8); i++)
                Emit(cloud, point + Vector3.up * (.68f * radius) + Direction(r, .1f) * (.36f * radius),
                    Wind * 1.4f, radius * 1.22f, Range(r, 4, building ? 11 : 7.5f), WithAlpha(BlackSmoke, .94f));
        }

        private void Flash(Random r, Vector3 center, float radius, float life, int lobes, float spread)
        {
            Emit(fire, center, Vector3.up * (radius * .35f), radius * 2, life, Color.white);
            for (int i = 0; i < lobes; i++)
            {
                float a = (i / (float)lobes + Range(r, -.045f, .045f)) * Mathf.PI * 2;
                Vector3 outward = new Vector3(Mathf.Cos(a), Range(r, .12f, .64f), Mathf.Sin(a)).normalized;
                Emit(fire, center + outward * (radius * spread * .64f),
                    Vector3.up * (.35f * radius) + outward * (.53f * radius),
                    radius * Range(r, 1.1f, 1.4f), life * Range(r, .85f, 1.15f), Color.white);
            }
        }

        private void Atlas(Material material, Vector3 point, float life, float halfSize, float height,
            float bias, int frames, bool artillery = false)
        {
            if (material.mainTexture == null) return;
            AtlasBurst burst = atlases.Find(value => !value.Renderer.enabled);
            if (burst == null && atlases.Count >= 64) return;   // rocket salvos land many at once
            if (burst == null)
            {
                var owner = new GameObject("Baked impact");
                owner.transform.SetParent(transform, false);
                owner.AddComponent<MeshFilter>().sharedMesh = quad;
                var renderer = owner.AddComponent<MeshRenderer>();
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                burst = new AtlasBurst { Transform = owner.transform, Renderer = renderer };
                atlases.Add(burst);
            }
            burst.Origin = point;
            burst.Born = clock;
            burst.Life = life;
            burst.HalfSize = halfSize;
            burst.Height = height;
            burst.Bias = bias;
            burst.Frames = frames;
            burst.Artillery = artillery;
            if (artillery)
            {
                float dx = (terrain.SurfaceHeight(point + Vector3.right) - terrain.SurfaceHeight(point - Vector3.right)) * .5f;
                float dz = (terrain.SurfaceHeight(point + Vector3.forward) - terrain.SurfaceHeight(point - Vector3.forward)) * .5f;
                burst.Slope = new Vector2(Mathf.Clamp(dx, -.4f, .4f), Mathf.Clamp(dz, -.4f, .4f));
            }
            burst.Renderer.sharedMaterial = material;
            burst.Renderer.enabled = true;
        }

        private void LateUpdate()
        {
            if (terrain == null) return;
            if (!paused) clock += Mathf.Min(.1f, Time.unscaledDeltaTime);
            foreach (var light in lights)
            {
                if (!light.Source.enabled) continue;
                float fade = 1 - Mathf.Clamp01((clock - light.Born) / light.Lifetime);
                light.Source.intensity = light.Peak * fade * fade;
                light.Source.enabled = fade > 0;
            }
            var camera = terrain.View;
            bool hadSand = sandCount > 0;
            sandCount = 0;
            foreach (var burst in atlases)
            {
                if (!burst.Renderer.enabled) continue;
                float age = clock - burst.Born;
                if (age >= burst.Life) { burst.Renderer.enabled = false; continue; }
                burst.Transform.SetPositionAndRotation(
                    burst.Origin + Vector3.up * burst.Height - camera.transform.forward * burst.Bias, camera.transform.rotation);
                burst.Transform.localScale = Vector3.one * burst.HalfSize;
                tileValues.SetFloat("_Tile", age / burst.Life * (burst.Frames - 1));
                burst.Renderer.SetPropertyBlock(tileValues);
                if (burst.Artillery && sand != null) SampleSand(burst, age);
            }
            if (hadSand || sandCount > 0) sandEmitter.SetParticles(sandParticles, sandCount);
        }

        private void SampleSand(AtlasBurst burst, float time)
        {
            for (int i = 0; i < sand.Length && sandCount < sandParticles.Length; i++)
            {
                ref readonly Sand sample = ref sand[i];
                float age = time - sample.Start.w;
                if (age < 0) continue;
                float ratio = Mathf.Clamp01(age / sample.End.w);
                float fade = 1 - Mathf.Max(0, age - sample.End.w) / Mathf.Lerp(.65f, .17f, sample.Form.z);
                if (fade <= 0) continue;
                var point = Vector3.Lerp(sample.Start, sample.End, 1 - Mathf.Pow(1 - ratio, 1.36f));
                point.y = Mathf.Lerp(sample.Start.y, sample.End.y, ratio) + sample.Form.x * 4 * ratio * (1 - ratio)
                    + point.x * burst.Slope.x + point.z * burst.Slope.y;
                float angle = (i * 2.39996f + ratio * 8) * Mathf.Rad2Deg;
                var shape = new Vector3(1, Mathf.Lerp(1.2f, 1.25f + .85f * (1 - ratio), sample.Form.z), .71f);
                float size = sample.Form.y * fade * Mathf.Lerp(1, 1.22f, sample.Form.z);
                sandParticles[sandCount++] = new ParticleSystem.Particle
                {
                    // The baked trajectory and fragment size use Recoil's eight elmo per meter.
                    position = burst.Origin + point / 8f,
                    rotation3D = new Vector3(angle, angle, 0),
                    startSize3D = shape * (size / 8f),
                    startColor = new Color(sample.Color.x, sample.Color.y, sample.Color.z, 1),
                    startLifetime = 1,
                    remainingLifetime = 1
                };
            }
        }

        private static void Spray(ParticleSystem system, Random r, Vector3 point, int count, float minSpeed,
            float maxSpeed, float minSize, float maxSize, float minLife, float maxLife, Color tint,
            Vector3 bias, float minRise, float influence, float stretch = 1)
        {
            int available = system.main.maxParticles - system.particleCount;
            count = Mathf.Min(count, available);
            for (int i = 0; i < count; i++)
            {
                Vector3 direction = (Direction(r, minRise) + bias * influence).normalized;
                float speed = Mathf.Lerp(minSpeed, maxSpeed, Mathf.Pow(Range(r, 0, 1), 1.8f));
                float size = Range(r, minSize, maxSize);
                Vector3 start = point + Direction(r, -.4f) * Range(r, .01f, .16f);
                var shaded = tint * Range(r, .72f, 1.25f);
                shaded.a = tint.a;
                Emit(system, start, direction * speed, size, Range(r, minLife, maxLife), shaded, stretch,
                    Quaternion.FromToRotation(Vector3.up, direction).eulerAngles);
            }
        }

        private static void Emit(ParticleSystem system, Vector3 point, Vector3 velocity, float size, float life,
            Color color, float stretch = 1, Vector3 rotation = default)
        {
            var particle = new ParticleSystem.EmitParams
            {
                position = point, velocity = velocity, startLifetime = life, startColor = color,
                startSize = size, startSize3D = new Vector3(size, size * stretch, size), rotation3D = rotation
            };
            system.Emit(particle, 1);
        }

        private static Vector3 Direction(Random r, float minRise)
        {
            float a = Range(r, 0, Mathf.PI * 2), y = Range(r, minRise, 1);
            float flat = Mathf.Sqrt(1 - y * y);
            return new Vector3(Mathf.Cos(a) * flat, y, Mathf.Sin(a) * flat);
        }
        private static float Range(Random r, float a, float b) => Mathf.Lerp(a, b, (float)r.NextDouble());
        private static Color WithAlpha(Color color, float alpha) => new(color.r, color.g, color.b, alpha);
        private void OnDestroy()
        {
            foreach (var asset in assets) Destroy(asset);
        }
    }
}
