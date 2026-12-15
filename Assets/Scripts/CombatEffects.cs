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
        // Rocket Artillery T2 F1 front SMGs (fx_unity "smg_biru"): white-blue dash (user 2026-12-15).
        private static readonly Color SmgBlue = new(.78f, .9f, 1f, 1);
        private static readonly AnimationCurve TaperWidth =
            new(new Keyframe(0, .22f), new Keyframe(.13f, 1), new Keyframe(1, .015f));
        private static readonly AnimationCurve DashWidth = new(new Keyframe(0, 1), new Keyframe(1, 1));
        // Per style: length (m), halo width, core width, smoke life. Shells (cannon, small gun, artillery) are drawn as
        // one short yellowish dash (user 2026-12-11: "bentuknya - aja warna kekuningan"); only rockets keep the halo.
        private static readonly Vector4[] TracerWidths =
        {
            new(2.4f, 0, .15f, .36f), new(1.4f, 0, .075f, .18f),
            new(2.0f, 0, .13f, .26f), new(1.4f, .62f, .23f, 1.5f),
            new(1.4f, .43f, .15f, .9f),
            // roket_t2 (Rocket Artillery T2 F1): Gemini's FX5, 3D rocket body + yellow-white to orange tail exhaust
            // and a thin white-grey smoke trail that widens and fades in about 3 s.
            new(2.4f, .62f, .24f, 3f)
        };
        private static readonly (float Spacing, float Diameter, float Opacity)[] SmokeProfiles =
        {
            (.20f, .28f, .30f), (.09f, .13f, .12f), (.13f, .19f, .16f),
            (.41f, .75f, .57f), (.27f, .42f, .33f), (.44f, .42f, .36f)
        };

        private sealed class AtlasBurst
        {
            internal Transform Transform;
            internal MeshRenderer Renderer;
            internal Vector3 Origin;
            internal Vector2 Slope;
            internal float Born, Life, HalfSize, Height, Bias;
            internal int Frames;
            internal bool Artillery, GroundAnchored;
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
            internal Transform RocketTransform;
            internal MeshRenderer RocketRenderer;
            // Latest Recoil sample: position (m), travel per game frame (m), drawing settings.
            internal Vector3 Point, Step, Direction;
            internal float Length, HaloWidth, CoreWidth;
            internal int Style, Frame;    // Frame: the Recoil frame of the sample
            internal bool Dash;   // Core currently carries the flat dash width curve
            internal bool Blue;   // smg_biru: white-blue instead of the yellow shell dash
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
            internal bool Ground;
        }

        // Rocket Artillery T2 F1 launch: Gemini's volumetric effects (blender-assets/efek/peluncuran-roket-t2), baked to
        // camera-facing flipbooks from five azimuths by Tools/bake_peluncuran_roket_t2.py, plus its two orange point
        // lights frame by frame. Azimuth 0 = camera behind the tank, 90 = on its right; the left side is mirrored.
        [Serializable] private sealed class LaunchPlace { public float halfSize, right, up; }
        [Serializable] private sealed class LaunchSet { public string name; public float start, life; public LaunchPlace[] azimuths; }
        [Serializable] private sealed class LaunchCurve { public string name; public float[] color; public float radius; public float[] x, y, z, watt; }
        [Serializable] private sealed class LaunchData { public float fps, pitch; public int cols, rows, step; public LaunchSet[] sets; public LaunchCurve[] lights; }

        private sealed class LaunchFx
        {
            internal Vector3 Origin, Forward, Right;
            internal float Born;      // clock at Blender frame 1
            internal MeshRenderer[] Quads;
            internal Light[] Lamps;
            internal bool Active;
        }

        private const float RocketLaunchLead = 11f / 24f;   // the first rocket leaves at Blender frame 12
        // Blender watts to Unity intensity. The V5 ground flash rate (27000 W = 95) turned the battery pink at 2 m
        // (Gemini's lights sit right on the hull), so these run at half that.
        private const float WattToIntensity = .5f * 95f / 27000f;
        private const float LaunchFlameGlow = 1.38f;
        private const float RocketLength = 3.1f;            // matches Blender Salvo 01..15 rocket length (~3.33 m)
        private LaunchData launchData;
        private Material[][] launchPages;   // [set][azimuth]
        private readonly List<LaunchFx> launches = new();
        private Mesh rocketMesh;
        private Material[] rocketMaterials;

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
        private readonly Random dustRandom = new();
        private MaterialPropertyBlock tileValues;
        private GalanganPathTest terrain;
        private Sand[] sand;
        private Shader shader;
        private Mesh quad, shard;
        private Material tracer, groundAtlas, metalAtlas, artilleryAtlas;
        private Baked shellBlast, rocketBlast, tankBlast, buildingBlast, energyBlast;
        private readonly Material[] groundPages = new Material[4];
        private bool groundReady;
        private const int GroundFrames = 155;
        private const int GroundPageOffset = 39; // Adjacent pages share a boundary frame.
        private readonly Vector4[] flashPositions = new Vector4[MaxLaunchLights];
        private readonly float[] flashPowers = new float[MaxLaunchLights];
        private static readonly int FlashCount = Shader.PropertyToID("_GroundFlashCount");
        private static readonly int FlashPositions = Shader.PropertyToID("_GroundFlashPositions");
        private static readonly int FlashPowers = Shader.PropertyToID("_GroundFlashPowers");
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
            groundReady = true;
            for (int page = 0; page < groundPages.Length; page++)
            {
                groundPages[page] = AtlasMaterial($"ledakan-tanah-v5-{page}", 5, 8);
                Texture texture = groundPages[page].mainTexture;
                if (texture == null)
                {
                    Debug.LogError($"Missing V5 impact atlas {page}");
                    groundReady = false;
                }
                else if (texture.width != 7200 || texture.height != 6480)
                    Debug.LogWarning($"V5 impact atlas {page} loaded at {texture.width} x {texture.height}.");
            }
            var launchJson = Resources.Load<TextAsset>(Assets + "roket-t2");
            if (launchJson != null)
            {
                launchData = JsonUtility.FromJson<LaunchData>(launchJson.text);
                launchPages = new Material[launchData.sets.Length][];
                for (int s = 0; s < launchPages.Length; s++)
                {
                    var set = launchData.sets[s];
                    launchPages[s] = new Material[set.azimuths.Length];
                    for (int a = 0; a < set.azimuths.Length; a++)
                        launchPages[s][a] = AtlasMaterial($"roket-t2-{set.name}-{a * launchData.step}", launchData.cols,
                            launchData.rows);
                }
            }
            else Debug.LogError("Missing CombatFx/roket-t2 (Rocket Artillery T2 launch).");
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
            BuildRocketAsset();
        }

        // Procedural 3D artillery rocket matching F1-T2 Salvo 01..15 (metallic grey fuselage + vivid red warhead + 4 fins).
        // Local +Z points forward (nose tip at z = 0, exhaust nozzle at z = -RocketLength).
        private void BuildRocketAsset()
        {
            const int segs = 10;
            const float bodyR = .19f, tipZ = 0f, noseBaseZ = -.76f, bodyEndZ = -2.86f, nozzleEndZ = -RocketLength;
            var verts = new List<Vector3>();
            var bodyTris = new List<int>();
            var noseTris = new List<int>();
            var nozzleTris = new List<int>();

            int AddRing(float z, float r)
            {
                int start = verts.Count;
                for (int i = 0; i < segs; i++)
                {
                    float a = i * (Mathf.PI * 2f / segs);
                    verts.Add(new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, z));
                }
                return start;
            }
            void Stitch(List<int> tris, int ringA, int ringB)
            {
                for (int i = 0; i < segs; i++)
                {
                    int n = (i + 1) % segs;
                    tris.Add(ringA + i); tris.Add(ringB + i); tris.Add(ringB + n);
                    tris.Add(ringA + i); tris.Add(ringB + n); tris.Add(ringA + n);
                }
            }

            // Submesh 1: Vivid red warhead nosecone (ogive curve from tipZ to noseBaseZ)
            int tipIdx = verts.Count;
            verts.Add(new Vector3(0f, 0f, tipZ));
            int rNoseMid = AddRing(Mathf.Lerp(tipZ, noseBaseZ, .46f), bodyR * .66f);
            int rNoseBase = AddRing(noseBaseZ, bodyR);
            for (int i = 0; i < segs; i++)
            {
                int n = (i + 1) % segs;
                noseTris.Add(tipIdx); noseTris.Add(rNoseMid + i); noseTris.Add(rNoseMid + n);
            }
            Stitch(noseTris, rNoseMid, rNoseBase);

            // Submesh 0: Light steel fuselage + 4 swept stabilizing tail fins
            int rBodyFront = AddRing(noseBaseZ, bodyR);
            int rBodyBack = AddRing(bodyEndZ, bodyR);
            Stitch(bodyTris, rBodyFront, rBodyBack);
            const float finFrontZ = -2.20f, finBackZ = -2.96f, finOuterR = .44f, finThick = .024f;
            for (int f = 0; f < 4; f++)
            {
                float a = (f * 90f + 45f) * Mathf.Deg2Rad;
                Vector3 rad = new(Mathf.Cos(a), Mathf.Sin(a), 0f);
                Vector3 tan = new(-rad.y, rad.x, 0f);
                int b = verts.Count;
                Vector3 p0 = rad * (bodyR * .85f) + Vector3.forward * finFrontZ;
                Vector3 p1 = rad * finOuterR + Vector3.forward * (finFrontZ - .36f);
                Vector3 p2 = rad * finOuterR + Vector3.forward * finBackZ;
                Vector3 p3 = rad * (bodyR * .85f) + Vector3.forward * finBackZ;
                verts.Add(p0 + tan * finThick); verts.Add(p1 + tan * finThick);
                verts.Add(p2 + tan * finThick); verts.Add(p3 + tan * finThick);
                verts.Add(p0 - tan * finThick); verts.Add(p1 - tan * finThick);
                verts.Add(p2 - tan * finThick); verts.Add(p3 - tan * finThick);
                // Side +
                bodyTris.Add(b + 0); bodyTris.Add(b + 1); bodyTris.Add(b + 2);
                bodyTris.Add(b + 0); bodyTris.Add(b + 2); bodyTris.Add(b + 3);
                // Side -
                bodyTris.Add(b + 4); bodyTris.Add(b + 6); bodyTris.Add(b + 5);
                bodyTris.Add(b + 4); bodyTris.Add(b + 7); bodyTris.Add(b + 6);
                // Outer edge
                bodyTris.Add(b + 1); bodyTris.Add(b + 5); bodyTris.Add(b + 6);
                bodyTris.Add(b + 1); bodyTris.Add(b + 6); bodyTris.Add(b + 2);
            }

            // Submesh 2: Dark gunmetal exhaust nozzle
            int rNozIn = AddRing(bodyEndZ, bodyR * .74f);
            int rNozOut = AddRing(nozzleEndZ, bodyR * .90f);
            Stitch(nozzleTris, rNozIn, rNozOut);
            int backCap = verts.Count;
            verts.Add(new Vector3(0f, 0f, nozzleEndZ + .04f));
            for (int i = 0; i < segs; i++)
            {
                int n = (i + 1) % segs;
                nozzleTris.Add(backCap); nozzleTris.Add(rNozOut + n); nozzleTris.Add(rNozOut + i);
            }

            rocketMesh = Own(new Mesh { name = "Rocket T2 projectile", subMeshCount = 3 });
            rocketMesh.SetVertices(verts);
            rocketMesh.SetTriangles(bodyTris, 0);
            rocketMesh.SetTriangles(noseTris, 1);
            rocketMesh.SetTriangles(nozzleTris, 2);
            rocketMesh.RecalculateNormals();
            rocketMesh.RecalculateBounds();

            var litTemplate = Resources.Load<Material>("BuildShaders/Lit");
            Shader litShader = litTemplate != null ? litTemplate.shader : Shader.Find("Universal Render Pipeline/Lit");
            Material MakeMat(Color color, float metallic, float smoothness)
            {
                var m = litShader != null ? Own(new Material(litShader)) : MaterialOf(0);
                m.enableInstancing = true;
                m.SetColor("_BaseColor", color);
                m.SetColor("_Color", color);
                if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
                return m;
            }
            rocketMaterials = new[]
            {
                MakeMat(new Color(.68f, .71f, .75f, 1f), .52f, .55f),  // bright steel body + fins
                MakeMat(new Color(.88f, .14f, .09f, 1f), .12f, .48f),  // vivid red warhead nosecone
                MakeMat(new Color(.14f, .15f, .17f, 1f), .68f, .35f),  // dark gunmetal exhaust nozzle
            };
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

        private Material AtlasMaterial(string resource, int columns, int rows = 4)
        {
            var material = MaterialOf(3);
            material.mainTexture = Resources.Load<Texture2D>(Assets + resource);
            material.SetVector("_Grid", new Vector4(columns, rows, 0, 0));
            return material;
        }

        private Baked BakedOf(string resource, float life, float halfSize, float height, int rows = 4) =>
            new() { Material = AtlasMaterial(resource, 8, rows), Life = life, HalfSize = halfSize, Height = height };

        internal bool GroundImpact(Vector3 point, float scale)
        {
            if (!groundReady || scale <= 0) return false;
            point.y = terrain.SurfaceHeight(point);
            // The full 1440 x 810 frame spans 20.25 metres vertically and is centred 3.75 m above contact.
            Atlas(groundPages[0], point, (GroundFrames - 1) / 30f, 10.125f * scale, 3.75f * scale,
                3.75f * scale, GroundFrames, groundAnchored: true);
            Illuminate(point + Vector3.up * (1.5f * scale), scale, false, ground: true);
            EmitContactDust(point, scale);
            return true;
        }

        private void EmitContactDust(Vector3 contact, float scale)
        {
            int count = scale < .3f ? 3 : 9;
            float angleOffset = Range(dustRandom, 0, Mathf.PI * 2);
            for (int i = 0; i < count; i++)
            {
                float angle = angleOffset + i * (Mathf.PI * 2 / count);
                var outward = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                Vector3 start = contact + outward * Range(dustRandom, .3f, .95f) * scale;
                start.y = terrain.SurfaceHeight(start) + .14f * scale;
                Vector3 end = start + outward * 2f * scale;
                float slope = (terrain.SurfaceHeight(end) - terrain.SurfaceHeight(start)) / (2f * scale);
                var travel = outward + Vector3.up * (Mathf.Clamp(slope, -.75f, .75f) + .14f);
                Emit(cloud, start, travel * Range(dustRandom, 1.2f, 2.1f) * scale,
                    Range(dustRandom, .64f, 1.12f) * scale, Range(dustRandom, .36f, .76f),
                    WithAlpha(GroundDust, .54f));
            }
        }

        internal float GroundImpactScale(int id, bool small)
        {
            if (flights.TryGetValue(id, out Flight flight) && flight.Style >= 3)
                return flight.Style == 4 ? .48f : .72f;
            return small ? .16f : .55f;
        }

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
                if (traces[i].RocketRenderer != null) traces[i].RocketRenderer.enabled = false;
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
            "kecil" => 1, "artileri" => 2, "roket" => 3, "roket_kecil" => 4, "roket_t2" => 5, "smg_biru" => 1, _ => 0
        };

        internal void Projectile(Vector3 point, Vector3 velocity, int id = -1, string type = "", float scale = 1f)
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
            // Thickness follows the barrel class. Grow dash length more gently to retain its shape at RTS zoom.
            float maxLength = (type.Length == 0 ? 1.4f : settings.x) * Mathf.Sqrt(scale);
            float length = maxLength;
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
            {
                var rocketGo = new GameObject("Rocket T2 mesh");
                rocketGo.transform.SetParent(transform, false);
                rocketGo.AddComponent<MeshFilter>().sharedMesh = rocketMesh;
                var rr = rocketGo.AddComponent<MeshRenderer>();
                rr.sharedMaterials = rocketMaterials;
                rr.shadowCastingMode = ShadowCastingMode.On;
                rr.receiveShadows = false;
                rr.enabled = false;
                traces.Add(new Trace
                {
                    Halo = CreateTrace(), Core = CreateTrace(),
                    RocketTransform = rocketGo.transform, RocketRenderer = rr
                });
            }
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
            trace.MaxLength = maxLength;
            trace.HaloWidth = settings.y * widen * scale;
            trace.CoreWidth = settings.z * widen * scale;
            trace.Style = style;
            trace.Blue = type == "smg_biru";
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

        internal int TestLaunches()
        {
            int count = 0;
            foreach (var launch in launches) if (launch.Active) count++;
            return count;
        }

        internal int TestRockets()
        {
            int count = 0;
            for (int i = 0; i < traceCount; i++)
                if (traces[i].RocketRenderer != null && traces[i].RocketRenderer.enabled) count++;
            return count;
        }

        // Test hook: head of every visible tracer (MapEditorCheck "shots" stage).
        // Test hook: white-blue SMG tracers on screen, and the gun they left (Origin).
        internal int TestBlueTracers(List<Vector3> origins)
        {
            origins.Clear();
            for (int i = 0; i < traceCount; i++)
                if (traces[i].Core.enabled && traces[i].Blue) origins.Add(traces[i].Origin);
            return origins.Count;
        }

        internal int TestTracers(List<Vector3> heads)
        {
            heads.Clear();
            for (int i = 0; i < traceCount; i++)
                if (traces[i].Core.enabled) heads.Add(traces[i].Core.GetPosition(0));
            return heads.Count;
        }

        internal int TestEnlargedTracers(out Vector3 head, out float width, out float length)
        {
            head = default;
            width = length = 0f;
            int count = 0;
            for (int i = 0; i < traceCount; i++)
            {
                var trace = traces[i];
                if (!trace.Core.enabled || trace.Style > 2 || trace.MaxLength < TracerWidths[trace.Style].x * 1.4f
                    || trace.Length < trace.MaxLength * .95f) continue;
                if (count++ == 0)
                {
                    head = trace.Core.GetPosition(0);
                    width = trace.CoreWidth;
                    length = trace.Length;
                }
            }
            return count;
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
                if (flown <= .04f)
                {
                    trace.Halo.enabled = trace.Core.enabled = false;
                    if (trace.RocketRenderer != null) trace.RocketRenderer.enabled = false;
                    return;
                }
                trace.Length = Mathf.Min(trace.MaxLength, flown);
            }
            if (trace.Style <= 2)
            {
                // Shell: one flat yellowish dash, no halo.
                trace.Halo.enabled = false;
                if (trace.RocketRenderer != null) trace.RocketRenderer.enabled = false;
                if (!trace.Dash) { trace.Core.widthCurve = DashWidth; trace.Dash = true; }
                Color dash = trace.Blue ? SmgBlue : ShellYellow;
                DrawTrace(trace.Core, point, trace.Direction, trace.Length, trace.CoreWidth, dash, dash);
                return;
            }
            if (trace.Dash) { trace.Core.widthCurve = TaperWidth; trace.Dash = false; }
            if (trace.Style == 5 && trace.RocketRenderer != null)
            {
                // Actual 3D F1 T2 rocket flying at the head of the projectile, with blazing exhaust flame behind its tail!
                float zoomScale = Mathf.Lerp(1f, Mathf.Sqrt(Mathf.Max(1f, terrain.View.orthographicSize / 47f)), .45f);
                float bodyLen = RocketLength * zoomScale;
                trace.RocketTransform.SetPositionAndRotation(point, Quaternion.LookRotation(trace.Direction, Vector3.up));
                trace.RocketTransform.localScale = Vector3.one * zoomScale;
                trace.RocketRenderer.enabled = true;

                float flown = trace.FromMuzzle ? Vector3.Dot(point - trace.Origin, trace.Direction) : bodyLen + trace.MaxLength;
                float tailDist = Mathf.Min(bodyLen * .95f, Mathf.Max(0f, flown - .12f));
                Vector3 nozzle = point - trace.Direction * tailDist;
                float flameLen = Mathf.Min(trace.MaxLength * zoomScale, Mathf.Max(.35f, flown - bodyLen * .35f));
                var halo = new Color(1f, .46f, .08f, .78f);
                var core = new Color(1f, .94f, .68f, 1f);
                DrawTrace(trace.Halo, nozzle, trace.Direction, flameLen, trace.HaloWidth, halo, WithAlpha(halo, 0));
                DrawTrace(trace.Core, nozzle, trace.Direction, flameLen, trace.CoreWidth, core, WithAlpha(core, 0));
                return;
            }
            if (trace.RocketRenderer != null) trace.RocketRenderer.enabled = false;
            var rHalo = new Color(1, .55f, .17f, .62f);
            var rCore = new Color(1, .94f, .73f, 1);
            DrawTrace(trace.Halo, point, trace.Direction, trace.Length, trace.HaloWidth, rHalo, WithAlpha(rHalo, 0));
            DrawTrace(trace.Core, point, trace.Direction, trace.Length, trace.CoreWidth, rCore, WithAlpha(rCore, 0));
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
                Vector3 pFrom = from, pTo = point;
                if (state.Style == 5)
                {
                    // Emit rocket wake strictly from the tail nozzle with organic lateral curl so it widens naturally over 3 s.
                    Vector3 dir = (point - from) / length;
                    float backFrom = Mathf.Min(RocketLength * .92f, Mathf.Max(0f, Vector3.Dot(from - state.Origin, dir)));
                    float backTo = Mathf.Min(RocketLength * .92f, Mathf.Max(0f, Vector3.Dot(point - state.Origin, dir)));
                    pFrom = from - dir * backFrom;
                    pTo = point - dir * backTo;
                }
                int count = Mathf.Min(Mathf.CeilToInt(length / profile.Spacing), TrailSamplesPerSegment);
                // Cover the entire sample interval even when the particle budget reduces its density.
                float diameter = Mathf.Max(profile.Diameter, length / count * 1.45f);
                var tint = WithAlpha(WhiteSmoke, profile.Opacity);
                Vector3 drift = Wind * (state.Style == 2 ? .85f : .65f);
                for (int i = 0; i < count; i++)
                {
                    Vector3 puffVel = drift;
                    float puffSize = diameter * (state.Style <= 2 ? .5f : 1f);
                    if (state.Style == 5)
                    {
                        puffVel += new Vector3(Range(dustRandom, -.36f, .36f), Range(dustRandom, .04f, .34f), Range(dustRandom, -.36f, .36f));
                        puffSize *= Range(dustRandom, .86f, 1.22f);
                    }
                    Emit(trailSmoke, Vector3.Lerp(pFrom, pTo, (i + .5f) / count), puffVel,
                        puffSize,
                        state.Style <= 2 ? .4f : TracerWidths[state.Style].w,
                        state.Style <= 2 ? WithAlpha(GunSmoke, .1f) : tint);
                }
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
            if (type == 5) return;   // the baked launch (RocketLaunch) carries the flames, backblast and smoke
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
            if (cannon) Illuminate(point + direction * (.30f * scale), scale, artillery);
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

        /// <summary>First rocket of a Rocket Artillery T2 salvo: plays Gemini's launch at the battery (it stands still
        /// while firing, so the effect stays where it started).</summary>
        internal void RocketLaunch(Transform unit)
        {
            if (launchData == null || unit == null) return;
            LaunchFx launch = launches.Find(value => !value.Active);
            if (launch == null)
            {
                if (launches.Count >= 6) return;
                launch = new LaunchFx { Quads = new MeshRenderer[launchData.sets.Length],
                    Lamps = new Light[launchData.lights.Length] };
                for (int s = 0; s < launch.Quads.Length; s++)
                {
                    var owner = new GameObject("Rocket launch " + launchData.sets[s].name);
                    owner.transform.SetParent(transform, false);
                    owner.AddComponent<MeshFilter>().sharedMesh = quad;
                    var renderer = owner.AddComponent<MeshRenderer>();
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                    renderer.enabled = false;
                    launch.Quads[s] = renderer;
                }
                for (int l = 0; l < launch.Lamps.Length; l++)
                {
                    var curve = launchData.lights[l];
                    var lamp = new GameObject(curve.name).AddComponent<Light>();
                    lamp.transform.SetParent(transform, false);
                    lamp.type = LightType.Point;
                    lamp.shadows = LightShadows.None;
                    lamp.color = new Color(curve.color[0], curve.color[1], curve.color[2]);
                    lamp.range = 16f;
                    lamp.enabled = false;
                    launch.Lamps[l] = lamp;
                }
                launches.Add(launch);
            }
            Vector3 forward = unit.forward;
            forward.y = 0;
            launch.Forward = forward.sqrMagnitude > 1e-4f ? forward.normalized : Vector3.forward;
            launch.Right = Vector3.Cross(Vector3.up, launch.Forward);
            launch.Origin = unit.position;
            launch.Born = clock - RocketLaunchLead;
            launch.Active = true;
        }

        private void UpdateLaunches(ref int flashCount)
        {
            if (launches.Count == 0) return;
            Camera camera = terrain.View;
            Transform view = camera.transform;
            int tiles = launchData.cols * launchData.rows;
            foreach (var launch in launches)
            {
                if (!launch.Active) continue;
                float time = clock - launch.Born;
                // Camera as seen from the battery, in the bake's azimuths: 0 behind the tank, 90 on its right.
                Vector3 toCamera = -view.forward;
                float azimuth = Mathf.Atan2(Vector3.Dot(toCamera, launch.Right), -Vector3.Dot(toCamera, launch.Forward))
                    * Mathf.Rad2Deg;
                float side = azimuth < 0 ? -1f : 1f;   // left of the tank: the right-hand bake, mirrored
                bool alive = false;
                for (int s = 0; s < launch.Quads.Length; s++)
                {
                    var set = launchData.sets[s];
                    int index = Mathf.Clamp(Mathf.RoundToInt(Mathf.Abs(azimuth) / launchData.step), 0, set.azimuths.Length - 1);
                    float age = (time - set.start) / set.life;
                    var quad = launch.Quads[s];
                    quad.enabled = age >= 0 && age < 1;
                    if (age < 1) alive = true;
                    if (!quad.enabled) continue;
                    var place = set.azimuths[index];
                    // Push the camera-facing flipbook forward along the exact viewing ray so the lower half (backblast,
                    // ground dust, lower smoke) is never sliced off by the terrain depth buffer. The tank itself is
                    // baked as a Blender holdout in the atlas, and projective scaling preserves 1:1 screen alignment.
                    float bias = place.halfSize * .98f + 2.5f + (s == 0 ? .35f : 0f);
                    Vector3 offset = view.right * (place.right * side) + view.up * place.up;
                    Vector3 centre;
                    float scaleFactor = 1f;
                    if (!camera.orthographic)
                    {
                        Vector3 ray = launch.Origin - view.position;
                        float depth = Vector3.Dot(view.forward, ray);
                        if (depth > camera.nearClipPlane * 2.5f)
                            scaleFactor = 1f - Mathf.Clamp(bias / depth, 0f, .58f);
                        centre = view.position + (ray + offset) * scaleFactor;
                    }
                    else
                    {
                        centre = launch.Origin - view.forward * bias + offset;
                    }
                    quad.transform.SetPositionAndRotation(centre, view.rotation);
                    quad.transform.localScale = new Vector3(side * place.halfSize, place.halfSize, place.halfSize) * scaleFactor;
                    quad.sharedMaterial = launchPages[s][index];
                    tileValues.SetFloat("_Glow", s == 0 ? LaunchFlameGlow : 1f);
                    tileValues.SetFloat("_Tile", age * (tiles - 1));
                    quad.SetPropertyBlock(tileValues);
                }
                float frame = time * launchData.fps;    // Blender frame - 1
                for (int l = 0; l < launch.Lamps.Length; l++)
                {
                    var curve = launchData.lights[l];
                    var lamp = launch.Lamps[l];
                    int i = Mathf.FloorToInt(frame);
                    if (i < 0 || i >= curve.watt.Length - 1) { lamp.enabled = false; continue; }
                    alive = true;
                    float f = frame - i;
                    float watt = Mathf.Lerp(curve.watt[i], curve.watt[i + 1], f);
                    lamp.enabled = watt > 1f;
                    if (!lamp.enabled) continue;
                    Vector3 p = launch.Origin
                        + launch.Right * Mathf.Lerp(curve.x[i], curve.x[i + 1], f)
                        + launch.Forward * Mathf.Lerp(curve.y[i], curve.y[i + 1], f)
                        + Vector3.up * Mathf.Lerp(curve.z[i], curve.z[i + 1], f);
                    lamp.transform.position = p;
                    lamp.intensity = watt * WattToIntensity;
                    if (flashCount >= MaxLaunchLights) continue;
                    flashPositions[flashCount] = new Vector4(p.x, p.y, p.z, 1f / (lamp.range * lamp.range));
                    flashPowers[flashCount++] = lamp.intensity;
                }
                launch.Active = alive;
                if (alive) continue;
                foreach (var quad in launch.Quads) quad.enabled = false;
                foreach (var lamp in launch.Lamps) lamp.enabled = false;
            }
        }

        private void Illuminate(Vector3 position, float scale, bool artillery, bool ground = false)
        {
            LaunchLight flash = lights.Find(light => !light.Source.enabled);
            if (flash == null && lights.Count < MaxLaunchLights)
            {
                var lamp = new GameObject("Combat point light").AddComponent<Light>();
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
            flash.Born = ground ? ImpactStart : clock;
            flash.Ground = ground;
            flash.Lifetime = ground ? .2f : artillery ? .105f : .135f;
            flash.Peak = ground ? 95f * scale * scale : (artillery ? 36f : 29f) * scale;
            flash.Source.transform.position = position;
            flash.Source.range = ground ? 10f * scale : 2.1f + 7.5f * scale;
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

        // Terrain at two scales, followed by tank, building and energy effects.
        internal void TestBlast(int kind, Vector3 point)
        {
            point.y = terrain.SurfaceHeight(point);
            if (kind < 2)
            {
                if (!GroundImpact(point, kind == 0 ? 1.1f : .85f))
                    Debug.LogError("V5 ground impact atlas missing.");
            }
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
            Illuminate(chest, .95f, false);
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
            float bias, int frames, bool artillery = false, bool groundAnchored = false)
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
            burst.Born = groundAnchored ? ImpactStart : clock;
            burst.Life = life;
            burst.HalfSize = halfSize;
            burst.Height = height;
            burst.Bias = bias;
            burst.Frames = frames;
            burst.Artillery = artillery;
            burst.GroundAnchored = groundAnchored;
            if (artillery)
            {
                float dx = (terrain.SurfaceHeight(point + Vector3.right) - terrain.SurfaceHeight(point - Vector3.right)) * .5f;
                float dz = (terrain.SurfaceHeight(point + Vector3.forward) - terrain.SurfaceHeight(point - Vector3.forward)) * .5f;
                burst.Slope = new Vector2(Mathf.Clamp(dx, -.4f, .4f), Mathf.Clamp(dz, -.4f, .4f));
            }
            burst.Renderer.sharedMaterial = material;
            burst.Renderer.enabled = true;
        }

        // LateUpdate advances the clock before drawing. Keep the first flash visible even on a slow frame.
        private float ImpactStart => clock + (paused ? 0 : Mathf.Max(0, Mathf.Min(.1f, Time.unscaledDeltaTime) - 1f / 30f));

        private void LateUpdate()
        {
            if (terrain == null) return;
            if (!paused) clock += Mathf.Min(.1f, Time.unscaledDeltaTime);
            int count = 0;
            foreach (var light in lights)
            {
                if (!light.Source.enabled) continue;
                float fade = 1 - Mathf.Clamp01((clock - light.Born) / light.Lifetime);
                light.Source.enabled = fade > 0;
                float power = light.Ground ? ImpactPower((clock - light.Born) * 30f) : fade * fade;
                light.Source.intensity = light.Peak * power;
                if (!light.Ground || power <= 0) continue;
                Vector3 p = light.Source.transform.position;
                float radius = light.Source.range;
                flashPositions[count] = new Vector4(p.x, p.y, p.z, 1f / (radius * radius));
                flashPowers[count++] = light.Source.intensity;
            }
            UpdateLaunches(ref count);
            Shader.SetGlobalFloat(FlashCount, count);
            if (count > 0)
            {
                Shader.SetGlobalVectorArray(FlashPositions, flashPositions);
                Shader.SetGlobalFloatArray(FlashPowers, flashPowers);
            }
            var camera = terrain.View;
            bool hadSand = sandCount > 0;
            sandCount = 0;
            foreach (var burst in atlases)
            {
                if (!burst.Renderer.enabled) continue;
                float age = clock - burst.Born;
                if (age >= burst.Life) { burst.Renderer.enabled = false; continue; }
                PositionAtlas(burst, camera);
                float tile = age / burst.Life * (burst.Frames - 1);
                if (burst.GroundAnchored)
                {
                    int page = (int)tile / GroundPageOffset;
                    if (burst.Renderer.sharedMaterial != groundPages[page])
                        burst.Renderer.sharedMaterial = groundPages[page];
                    tile -= page * GroundPageOffset;
                }
                tileValues.SetFloat("_Glow", burst.GroundAnchored ? 1f + 3f * ImpactPower(age * 30f) : 1f);
                tileValues.SetFloat("_Tile", tile);
                burst.Renderer.SetPropertyBlock(tileValues);
                if (burst.Artillery && sand != null) SampleSand(burst, age);
            }
            if (hadSand || sandCount > 0) sandEmitter.SetParticles(sandParticles, sandCount);
        }

        // Blender V5 point light keyframes, normalized to the frame-one peak.
        private static float ImpactPower(float frame)
        {
            if (frame <= 1) return Mathf.Lerp(7600f / 27000, 1f, frame);
            if (frame <= 2) return Mathf.Lerp(1f, 14600f / 27000, frame - 1);
            if (frame <= 4) return Mathf.Lerp(14600f, 2100f, (frame - 2) * .5f) / 27000;
            return Mathf.Lerp(2100f / 27000, 0, (frame - 4) * .5f);
        }

        private void OnDisable() => Shader.SetGlobalFloat(FlashCount, 0);

        private static void PositionAtlas(AtlasBurst burst, Camera camera)
        {
            Transform view = camera.transform;
            Vector3 centre = burst.Origin - view.forward * burst.Bias;
            float perspectiveScale = 1f;
            if (burst.GroundAnchored)
            {
                if (!camera.orthographic)
                {
                    // Bias along the contact pixel's viewing ray. Moving along camera forward
                    // shifts off-centre hits in perspective, even with the correct terrain height.
                    Vector3 ray = burst.Origin - view.position;
                    float depth = Vector3.Dot(view.forward, ray);
                    if (depth > camera.nearClipPlane * 2f)
                        perspectiveScale = 1f - Mathf.Min(.25f, burst.Bias / depth);
                    centre = view.position + ray * perspectiveScale;
                }
                // Offset in the billboard plane. World up changes the projected pivot as the camera tilts.
                centre += view.up * burst.Height * perspectiveScale;
            }
            else
                centre += Vector3.up * burst.Height;
            burst.Transform.SetPositionAndRotation(centre, view.rotation);
            Vector3 aspect = burst.GroundAnchored ? new Vector3(16f / 9f, 1, 1) : Vector3.one;
            burst.Transform.localScale = aspect * (burst.HalfSize * perspectiveScale);
        }

#if UNITY_EDITOR
        internal (int Count, float MaxPixels) TestGroundPivots(Camera camera)
        {
            int count = 0;
            float maxPixels = 0f;
            foreach (var burst in atlases)
            {
                if (!burst.Renderer.enabled || !burst.GroundAnchored) continue;
                Vector3 contact = burst.Transform.TransformPoint(0, -burst.Height / burst.HalfSize, 0);
                Vector2 expected = camera.WorldToScreenPoint(burst.Origin);
                Vector2 actual = camera.WorldToScreenPoint(contact);
                maxPixels = Mathf.Max(maxPixels, Vector2.Distance(expected, actual));
                count++;
            }
            return (count, maxPixels);
        }
#endif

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
