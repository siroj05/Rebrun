using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using Random = System.Random;

namespace Rts.Ui
{
    internal sealed partial class CombatEffects : MonoBehaviour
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
        // Elite Raider Squad F1 SMGs (fx_unity "smg_merah"): glowing red dash (user 2026-12-20: "warna merah menyala").
        private static readonly Color SmgRed = new(1f, .14f, .06f, 1);
        private static readonly AnimationCurve TaperWidth =
            new(new Keyframe(0, .22f), new Keyframe(.13f, 1), new Keyframe(1, .015f));
        private static readonly AnimationCurve DashWidth = new(new Keyframe(0, 1), new Keyframe(1, 1));
        // Grenade (fx_unity "granat", Elite F1 launchers): a round glowing ball, not a dash (user 2026-12-20: "tracernya
        // bentuk bola jangan panjang"). The camera-facing line is as long as it is wide with a circular width profile.
        private static readonly AnimationCurve BallWidth = new(new Keyframe(0, .05f), new Keyframe(.07f, .51f),
            new Keyframe(.18f, .77f), new Keyframe(.33f, .94f), new Keyframe(.5f, 1), new Keyframe(.67f, .94f),
            new Keyframe(.82f, .77f), new Keyframe(.93f, .51f), new Keyframe(1, .05f));
        private const float GrenadeBall = .42f;   // ball diameter (m) at the default zoom
        private static readonly Color GrenadeGlow = new(1f, .62f, .22f, 1);
        // Per style: length (m), halo width, core width, smoke life. Shells (cannon, small gun, artillery) are drawn as
        // one short yellowish dash (user 2026-12-11: "bentuknya - aja warna kekuningan"); only rockets keep the halo.
        private static readonly Vector4[] TracerWidths =
        {
            new(2.4f, 0, .15f, .36f), new(1.4f, 0, .075f, .18f),
            new(2.0f, 0, .13f, .26f), new(1.4f, .62f, .23f, 1.5f),
            new(1.4f, .43f, .15f, .9f),
            // roket_t2 (Rocket Artillery T2 F1): Gemini's FX5, 3D rocket body + yellow-white to orange tail exhaust
            // and a thin white-grey smoke trail that widens and fades in about 3 s.
            new(2.4f, .62f, .24f, 3f),
            // bazooka (Anti-Armour Squad F1/F2): 3D red-tipped anti-tank rocket + blazing golden-orange tail flame
            // + graceful thin white-grey continuous curling smoke ribbon (~1.55 s).
            new(1.55f, .44f, .16f, 1.55f),
            // roket_pod (Robot & Tank Pod/Rail Homing Missiles): 3D homing missile + blazing tail flame
            // + sleek continuous curving white-grey smoke ribbon (~1.65 s).
            new(1.75f, .46f, .18f, 1.65f),
            // artileri_roket_f2 (Faction 2 Rocket Artillery Walker): 3D F2 artillery barrage rocket + blazing motor jet
            // + silky continuous high-arcing white-grey barrage smoke ribbon (~2.25 s).
            new(2.05f, .52f, .21f, 2.25f),
            // roket_t2_f2 (Rocket Artillery T2 F2): dedicated 3D F2 MLRS rocket + blazing golden-orange motor jet
            // + silky continuous unbroken white-grey smoke ribbon (~2.80 s).
            new(2.25f, .56f, .22f, 2.80f)
        };
        private static readonly (float Spacing, float Diameter, float Opacity)[] SmokeProfiles =
        {
            (.20f, .28f, .30f), (.09f, .13f, .12f), (.13f, .19f, .16f),
            (.41f, .75f, .57f), (.27f, .42f, .33f), (.44f, .42f, .36f),
            (.19f, .32f, .34f), (.19f, .33f, .35f), (.18f, .38f, .38f),
            (.20f, .38f, .36f)
        };

        private sealed class AtlasBurst
        {
            internal Transform Transform;
            internal MeshRenderer Renderer;
            internal Vector3 Origin;
            internal Vector2 Slope;
            internal float Born, Life, HalfSize, Height, Bias;
            internal int Frames;
            internal bool Artillery, GroundAnchored, Scout;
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
            internal Transform RocketTransform, BazookaTransform, PodMissileTransform, ArtF2RocketTransform, F2T2RocketTransform;
            internal MeshRenderer RocketRenderer, BazookaRenderer, PodMissileRenderer, ArtF2RocketRenderer, F2T2RocketRenderer;
            // Latest Recoil sample: position (m), travel per game frame (m), drawing settings.
            internal Vector3 Point, Step, Direction;
            internal float Length, HaloWidth, CoreWidth, MeshScale;
            internal int Style, Frame;    // Frame: the Recoil frame of the sample
            internal bool Dash;   // Core currently carries the flat dash width curve
            internal bool Blue;   // smg_biru: white-blue instead of the yellow shell dash
            internal bool Red;    // smg_merah: glowing red instead of the yellow shell dash
            internal bool Ball, BallCurve;   // granat: drawn as a round ball; BallCurve: Core carries BallWidth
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
            internal bool Ground, TerrainGlow;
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
            internal LaunchData Data;
            internal Material[][] Pages;
            internal MeshRenderer[] Quads;
            internal Light[] Lamps;
            internal bool Active;
        }

        private const float RocketLaunchLead = 11f / 24f;     // F1 T2: first rocket leaves at Blender frame 12 (24 fps)
        private const float RocketLaunchLeadF2 = 11f / 30f;   // F2 T2: first rocket leaves at Blender frame 12 (30 fps)
        // Blender watts to Unity intensity. The V5 ground flash rate (27000 W = 95) turned the battery pink at 2 m
        // (Gemini's lights sit right on the hull), so these run at half that.
        private const float WattToIntensity = .5f * 95f / 27000f;
        private const float LaunchFlameGlow = 1.44f;
        private const float RocketLength = 3.1f;              // matches Blender F1 Salvo 01..15 rocket length (~3.33 m)
        private const float F2T2RocketLength = 2.65f;         // matches Blender F2 Salvo_F2_01..10 MLRS rocket length
        private LaunchData launchData, launchF2Data;
        private Material[][] launchPages, launchF2Pages;      // [set][azimuth]
        private readonly List<LaunchFx> launches = new();
        private Mesh rocketMesh, f2T2RocketMesh;
        private Material[] rocketMaterials, f2T2RocketMaterials;

        // Rifle / small-arms firing VFX (blender-assets/efek/efek-tembakan/efek-tembakan-senapan.blend, baked by
        // Tools/bake_efek_senapan.py): 4 randomized sculpted star-prong muzzle flashes + sunlit volumetric gunsmoke
        // from 5 azimuths, paired with instanced 3D tumbling metallic brass shell casings.
        [Serializable] private sealed class RifleData
        {
            public float fps, pitch, apiLife, asapLife;
            public int cols, rows, step;
            public LaunchPlace[] api, asap;
        }
        private sealed class RifleFx
        {
            internal Vector3 Origin, Forward, Right;
            internal float Born, Scale, SmokeAlpha;
            internal int Variation;
            internal Color Tint;
            internal MeshRenderer ApiQuad, AsapQuad;
            internal bool Active;
        }
        private struct ShellCasing
        {
            internal Vector3 Position, Velocity, Spin;
            internal Quaternion Rotation;
            internal float Born, Life, Scale;
            internal int Bounces;
            internal bool Active;
        }
        private const int MaxRifleFx = 48, MaxCasings = 128;
        private const float RifleFlameGlow = 1.55f;
        private static readonly Color RifleFlameTint = new(1f, .78f, .38f, 1f);
        // Elite Raider F1 SMGs (smg_merah): red muzzle flash, light and sparks (user 2026-12-20: "efek nembaknya merah").
        private static readonly Color RifleRedTint = new(1f, .2f, .1f, 1f);
        private static readonly Color RifleRedLight = new(1f, .16f, .07f);
        private static readonly Color RedSpark = new(1f, .12f, .05f, 1);
        private RifleData rifleData;
        private Material[] rifleApiPages, rifleAsapPages;
        private readonly List<RifleFx> rifleEffects = new();
        private MaterialPropertyBlock rifleTileValues;
        private Mesh casingMesh;
        private Material casingMaterial;
        private readonly ShellCasing[] casings = new ShellCasing[MaxCasings];
        private readonly Matrix4x4[] casingMatrices = new Matrix4x4[MaxCasings];
        private int nextCasing, testRifleShots;

        // Bazooka firing VFX (blender-assets/efek/efek-tembakan/efek-tembakan-bazooka.blend, baked by
        // Tools/bake_efek_bazooka.py): front ignition + violent fiery rear backblast + airy smoke/dust from 5 azimuths,
        // 3D anti-tank bazooka rocket with blazing tail, plus surface-illuminating ground & point lights (backblast,
        // muzzle, and moving rocket-motor light sweeping across the terrain beneath the flying rocket).
        [Serializable] private sealed class BazookaData
        {
            public float fps, pitch, tubeLength, apiLife, asapLife;
            public int step, apiCols, apiRows, asapCols, asapRows;
            public LaunchPlace[] api, asap;
        }
        private sealed class BazookaFx
        {
            internal Vector3 Origin, Forward, Right;
            internal float Born, Scale;
            internal MeshRenderer ApiQuad, AsapQuad;
            internal bool Active;
        }
        private const int MaxBazookaFx = 24, MaxRocketFlightLights = 6;
        private const float BazookaFlameGlow = 1.65f, BazookaRocketLength = .95f;
        private BazookaData bazookaData;
        private Material[] bazookaApiPages, bazookaAsapPages;
        private readonly List<BazookaFx> bazookaEffects = new();
        private Mesh bazookaRocketMesh;
        private Material[] bazookaRocketMaterials;
        private readonly List<Light> bazookaFlightLights = new();
        private int testBazookaShots, testLastGroundFlashes;

        // Robot & Tank Pod/Rail Homing Rocket VFX (blender-assets/efek/efek-tembakan/efek-tembakan-roket-pod.blend,
        // baked by Tools/bake_efek_roket_pod.py): crisp front starburst + compact rear vent flash + airy launch smoke
        // from 5 azimuths, 3D homing pod missile + blazing tail + curving smoke ribbon + surface-illuminating lights.
        [Serializable] private sealed class PodRocketData
        {
            public float fps, pitch, apiLife, asapLife;
            public int step, apiCols, apiRows, asapCols, asapRows;
            public LaunchPlace[] api, asap;
        }
        private sealed class PodRocketFx
        {
            internal Vector3 Origin, Forward, Right;
            internal float Born, Scale;
            internal MeshRenderer ApiQuad, AsapQuad;
            internal bool Active;
        }
        private const int MaxPodRocketFx = 36;
        private const float PodRocketFlameGlow = 1.60f, PodMissileLength = 1.12f;
        private PodRocketData podRocketData;
        private Material[] podRocketApiPages, podRocketAsapPages;
        private readonly List<PodRocketFx> podRocketEffects = new();
        private Mesh podMissileMesh;
        private Material[] podMissileMaterials;
        private int testPodRocketShots;

        // Faction 2 Rocket Artillery Walker firing VFX (efek-tembakan-artileri-roket-f2.blend, baked by
        // Tools/bake_efek_artileri_roket_f2.py): 42-deg elevated ignition + downward -42-deg ground-slam backblast +
        // rolling dust from 5 azimuths, 3D F2 artillery barrage rockets + continuous smoke ribbons + surface lights.
        private const int MaxArtF2Fx = 32;
        private const float ArtF2FlameGlow = 1.62f, ArtF2RocketLength = 1.32f;
        private PodRocketData artF2Data;
        private Material[] artF2ApiPages, artF2AsapPages;
        private readonly List<PodRocketFx> artF2Effects = new();
        private Mesh artF2RocketMesh;
        private Material[] artF2RocketMaterials;
        private int testArtF2Shots;

        // 4-tier Tank Cannon Firing VFX (efek-tembakan-meriam-bertingkat.blend, baked by Tools/bake_efek_meriam.py):
        // T1 Light (tight snappy dart), T2 Medium (horizontal T-brake), T3 Heavy/Destroyer (long spear + V-wings + dust),
        // T4 Tech 2 MBT / Siege Howitzer (massive 5.2 m fireball + wide V-wings + airy sunlit smoke + ground dust ring).
        [Serializable] private sealed class CannonTierData
        {
            public string name;
            public float apiLife, asapLife;
            public LaunchPlace[] api, asap;
        }
        [Serializable] private sealed class CannonData
        {
            public float fps, pitch;
            public int step, apiCols, apiRows, asapCols, asapRows;
            public CannonTierData[] tiers;
        }
        private sealed class CannonFx
        {
            internal Vector3 Origin, Forward, Right;
            internal float Born, Scale, SmokeAlpha;
            internal int Tier;
            internal MeshRenderer ApiQuad, AsapQuad;
            internal bool Active;
        }
        private const int MaxCannonFx = 48;
        private static readonly float[] CannonFlameGlows = { 1.52f, 1.58f, 1.64f, 1.72f };
        private static readonly float[] CannonSmokeAlphas = { .68f, .72f, .76f, .80f };
        private CannonData cannonData;
        private Material[][] cannonApiPages, cannonAsapPages;
        private readonly List<CannonFx> cannonEffects = new();
        private readonly int[] testCannonShots = new int[4];

        // 4-class unit & building impact VFX (efek-benturan-{senapan,meriam,roket,artileri}.blend, baked by
        // Tools/bake_efek_benturan.py): blazing soot-rimmed volumetric fireballs + dark steel / warm concrete smoke
        // columns + directional 3D golden sparks & tumbling chunks + terrain-hugging artillery shockwave dust +
        // dynamic surface & GroundFlash terrain illumination.
        internal enum ImpactClass { Senapan = 0, Meriam = 1, Roket = 2, Artileri = 3 }
        [Serializable] private sealed class ImpactClassData
        {
            public string name;
            public int apiCols, apiRows, asapCols, asapRows;
            public float apiLife, asapLife;
            public LaunchPlace api, asap, asapBgn;
        }
        [Serializable] private sealed class ImpactData
        {
            public float fps, pitch;
            public ImpactClassData[] classes;
        }
        private sealed class ImpactFx
        {
            internal Vector3 Origin;
            internal float Born, Scale, Side;
            internal int Kind;
            internal bool Building, Active;
            internal MeshRenderer ApiQuad, AsapQuad;
        }
        private const int MaxImpactFx = 48;
        private static readonly Color ConcreteDebris = new(.42f, .38f, .32f, 1f);
        private static readonly float[] ImpactGlows = { 2.15f, 1.66f, 1.68f, 1.74f };
        private static readonly float[] ImpactSmokeAlphas = { .76f, .88f, .92f, .95f };
        private ImpactData impactData;
        private Material[] impactApi, impactAsap, impactAsapBgn;
        private readonly List<ImpactFx> impactEffects = new();
        private readonly int[] testImpactCounts = new int[4];
        private int testImpactUnitHits, testImpactBuildingHits;

        private struct Flight
        {
            internal Vector3 Previous, Origin, Incoming;
            // Squad shot: drawn shifted by Offset (trooper barrel minus Recoil's muzzle), fading to the real path
            // over OffsetRange metres of flight.
            internal Vector3 Offset;
            internal float OffsetRange, Scale;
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
            rifleTileValues = new MaterialPropertyBlock();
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
            var launchF2Json = Resources.Load<TextAsset>(Assets + "roket-t2-f2");
            if (launchF2Json != null)
            {
                launchF2Data = JsonUtility.FromJson<LaunchData>(launchF2Json.text);
                launchF2Pages = new Material[launchF2Data.sets.Length][];
                for (int s = 0; s < launchF2Pages.Length; s++)
                {
                    var set = launchF2Data.sets[s];
                    launchF2Pages[s] = new Material[set.azimuths.Length];
                    for (int a = 0; a < set.azimuths.Length; a++)
                        launchF2Pages[s][a] = AtlasMaterial($"roket-t2-f2-{set.name}-{a * launchF2Data.step}",
                            launchF2Data.cols, launchF2Data.rows);
                }
            }
            else Debug.LogWarning("Missing CombatFx/roket-t2-f2 (Rocket Artillery T2 F2 launch).");
            var rifleJson = Resources.Load<TextAsset>(Assets + "senapan");
            if (rifleJson != null)
            {
                rifleData = JsonUtility.FromJson<RifleData>(rifleJson.text);
                rifleApiPages = new Material[rifleData.api.Length];
                rifleAsapPages = new Material[rifleData.asap.Length];
                for (int a = 0; a < rifleApiPages.Length; a++)
                {
                    int az = a * rifleData.step;
                    rifleApiPages[a] = AtlasMaterial($"senapan-api-{az}", rifleData.cols, rifleData.rows);
                    rifleAsapPages[a] = AtlasMaterial($"senapan-asap-{az}", rifleData.cols, rifleData.rows);
                }
            }
            else Debug.LogWarning("Missing CombatFx/senapan (Rifle firing VFX).");
            var bazookaJson = Resources.Load<TextAsset>(Assets + "bazooka");
            if (bazookaJson != null)
            {
                bazookaData = JsonUtility.FromJson<BazookaData>(bazookaJson.text);
                bazookaApiPages = new Material[bazookaData.api.Length];
                bazookaAsapPages = new Material[bazookaData.asap.Length];
                for (int a = 0; a < bazookaApiPages.Length; a++)
                {
                    int az = a * bazookaData.step;
                    bazookaApiPages[a] = AtlasMaterial($"bazooka-api-{az}", bazookaData.apiCols, bazookaData.apiRows);
                    bazookaAsapPages[a] = AtlasMaterial($"bazooka-asap-{az}", bazookaData.asapCols, bazookaData.asapRows);
                }
            }
            else Debug.LogWarning("Missing CombatFx/bazooka (Bazooka firing VFX).");
            var podRocketJson = Resources.Load<TextAsset>(Assets + "roket-pod");
            if (podRocketJson != null)
            {
                podRocketData = JsonUtility.FromJson<PodRocketData>(podRocketJson.text);
                podRocketApiPages = new Material[podRocketData.api.Length];
                podRocketAsapPages = new Material[podRocketData.asap.Length];
                for (int a = 0; a < podRocketApiPages.Length; a++)
                {
                    int az = a * podRocketData.step;
                    podRocketApiPages[a] = AtlasMaterial($"roket-pod-api-{az}", podRocketData.apiCols, podRocketData.apiRows);
                    podRocketAsapPages[a] = AtlasMaterial($"roket-pod-asap-{az}", podRocketData.asapCols, podRocketData.asapRows);
                }
            }
            else Debug.LogWarning("Missing CombatFx/roket-pod (Robot & Tank pod rocket VFX).");
            var artF2Json = Resources.Load<TextAsset>(Assets + "artileri-f2");
            if (artF2Json != null)
            {
                artF2Data = JsonUtility.FromJson<PodRocketData>(artF2Json.text);
                artF2ApiPages = new Material[artF2Data.api.Length];
                artF2AsapPages = new Material[artF2Data.asap.Length];
                for (int a = 0; a < artF2ApiPages.Length; a++)
                {
                    int az = a * artF2Data.step;
                    artF2ApiPages[a] = AtlasMaterial($"artileri-f2-api-{az}", artF2Data.apiCols, artF2Data.apiRows);
                    artF2AsapPages[a] = AtlasMaterial($"artileri-f2-asap-{az}", artF2Data.asapCols, artF2Data.asapRows);
                }
            }
            else Debug.LogWarning("Missing CombatFx/artileri-f2 (F2 Rocket Artillery VFX).");
            var cannonJson = Resources.Load<TextAsset>(Assets + "meriam");
            if (cannonJson != null)
            {
                cannonData = JsonUtility.FromJson<CannonData>(cannonJson.text);
                int tn = cannonData.tiers != null ? cannonData.tiers.Length : 0;
                cannonApiPages = new Material[tn][];
                cannonAsapPages = new Material[tn][];
                for (int t = 0; t < tn; t++)
                {
                    var td = cannonData.tiers[t];
                    cannonApiPages[t] = new Material[td.api.Length];
                    cannonAsapPages[t] = new Material[td.asap.Length];
                    for (int a = 0; a < td.api.Length; a++)
                    {
                        int az = a * cannonData.step;
                        cannonApiPages[t][a] = AtlasMaterial($"meriam-{td.name}-api-{az}", cannonData.apiCols, cannonData.apiRows);
                        cannonAsapPages[t][a] = AtlasMaterial($"meriam-{td.name}-asap-{az}", cannonData.asapCols, cannonData.asapRows);
                    }
                }
            }
            else Debug.LogWarning("Missing CombatFx/meriam (4-tier tank cannon VFX).");
            var impactJson = Resources.Load<TextAsset>(Assets + "benturan");
            if (impactJson != null)
            {
                impactData = JsonUtility.FromJson<ImpactData>(impactJson.text);
                int n = impactData.classes != null ? impactData.classes.Length : 0;
                impactApi = new Material[n];
                impactAsap = new Material[n];
                impactAsapBgn = new Material[n];
                for (int k = 0; k < n; k++)
                {
                    var c = impactData.classes[k];
                    impactApi[k] = AtlasMaterial($"benturan-{c.name}-api", c.apiCols, c.apiRows);
                    impactAsap[k] = AtlasMaterial($"benturan-{c.name}-asap", c.asapCols, c.asapRows);
                    impactAsapBgn[k] = AtlasMaterial($"benturan-{c.name}-asap-bgn", c.asapCols, c.asapRows);
                }
            }
            else Debug.LogWarning("Missing CombatFx/benturan (4-class unit/building impact VFX).");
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
            InitializeScoutFx();
            debris = Emitter("Debris", MaterialOf(0), 24000, shard, 1f, .82f);
            sandEmitter = Emitter("Baked artillery sand", MaterialOf(0), SandCapacity, shard, 0, 1);
            sandEmitter.Pause();
            BuildRocketAsset();
            BuildF2T2RocketAsset();
            BuildBazookaRocketAsset();
            BuildPodMissileAsset();
            BuildArtF2RocketAsset();
            BuildCasingAsset();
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

        // Procedural 3D F2 T2 MLRS rocket matching Salvo_F2_01..10 in peluncuran-roket-t2-f2.blend:
        // olive-gunmetal fuselage + 4 swept clipped-delta tail fins, crimson-orange HE warhead, yellow-gold band,
        // and flared dark steel exhaust nozzle. Local +Z forward (nose tip at z = 0, nozzle at z = -F2T2RocketLength).
        private void BuildF2T2RocketAsset()
        {
            const int segs = 12;
            const float len = F2T2RocketLength, rBody = .145f;
            var verts = new List<Vector3>();
            var bodyTris = new List<int>();
            var noseTris = new List<int>();
            var bandTris = new List<int>();
            var nozTris = new List<int>();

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
            void Stitch(List<int> tris, int a, int b)
            {
                for (int i = 0; i < segs; i++)
                {
                    int n = (i + 1) % segs;
                    tris.Add(a + i); tris.Add(b + i); tris.Add(b + n);
                    tris.Add(a + i); tris.Add(b + n); tris.Add(a + n);
                }
            }

            int tip = verts.Count; verts.Add(Vector3.zero);
            int rTip = AddRing(-.08f * len, rBody * .42f);
            int rCone = AddRing(-.22f * len, rBody);
            int rBand = AddRing(-.30f * len, rBody * 1.02f);
            int rBodyEnd = AddRing(-.88f * len, rBody * .98f);
            int rNeck = AddRing(-.94f * len, rBody * .74f);
            int rNoz = AddRing(-len, rBody * .90f);
            int backCap = verts.Count; verts.Add(new Vector3(0f, 0f, -len + .04f));

            for (int i = 0; i < segs; i++)
            {
                int n = (i + 1) % segs;
                noseTris.Add(tip); noseTris.Add(rTip + i); noseTris.Add(rTip + n);
                nozTris.Add(backCap); nozTris.Add(rNoz + n); nozTris.Add(rNoz + i);
            }
            Stitch(noseTris, rTip, rCone);
            Stitch(bandTris, rCone, rBand);
            Stitch(bodyTris, rBand, rBodyEnd);
            Stitch(nozTris, rBodyEnd, rNeck);
            Stitch(nozTris, rNeck, rNoz);

            for (int f = 0; f < 4; f++)
            {
                float a = (f * 90f + 45f) * Mathf.Deg2Rad;
                Vector3 rad = new(Mathf.Cos(a), Mathf.Sin(a), 0f);
                Vector3 tan = new(-rad.y, rad.x, 0f);
                int b = verts.Count;
                Vector3 p0 = rad * (rBody * .88f) + Vector3.forward * (-.68f * len);
                Vector3 p1 = rad * (rBody * 2.15f) + Vector3.forward * (-.80f * len);
                Vector3 p2 = rad * (rBody * 2.15f) + Vector3.forward * (-.97f * len);
                Vector3 p3 = rad * (rBody * .88f) + Vector3.forward * (-.97f * len);
                verts.Add(p0 + tan * .016f); verts.Add(p1 + tan * .016f); verts.Add(p2 + tan * .016f); verts.Add(p3 + tan * .016f);
                verts.Add(p0 - tan * .016f); verts.Add(p1 - tan * .016f); verts.Add(p2 - tan * .016f); verts.Add(p3 - tan * .016f);
                bodyTris.Add(b + 0); bodyTris.Add(b + 1); bodyTris.Add(b + 2);
                bodyTris.Add(b + 0); bodyTris.Add(b + 2); bodyTris.Add(b + 3);
                bodyTris.Add(b + 4); bodyTris.Add(b + 6); bodyTris.Add(b + 5);
                bodyTris.Add(b + 4); bodyTris.Add(b + 7); bodyTris.Add(b + 6);
                bodyTris.Add(b + 1); bodyTris.Add(b + 5); bodyTris.Add(b + 6);
                bodyTris.Add(b + 1); bodyTris.Add(b + 6); bodyTris.Add(b + 2);
            }

            f2T2RocketMesh = Own(new Mesh { name = "Rocket T2 F2 MLRS", subMeshCount = 4 });
            f2T2RocketMesh.SetVertices(verts);
            f2T2RocketMesh.SetTriangles(bodyTris, 0);
            f2T2RocketMesh.SetTriangles(noseTris, 1);
            f2T2RocketMesh.SetTriangles(bandTris, 2);
            f2T2RocketMesh.SetTriangles(nozTris, 3);
            f2T2RocketMesh.RecalculateNormals();
            f2T2RocketMesh.RecalculateBounds();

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
            f2T2RocketMaterials = new[]
            {
                MakeMat(new Color(.42f, .46f, .39f, 1f), .45f, .52f),  // F2 olive-steel MLRS body & fins
                MakeMat(new Color(.90f, .18f, .07f, 1f), .16f, .52f),  // vivid crimson-orange HE warhead
                MakeMat(new Color(.96f, .74f, .16f, 1f), .58f, .60f),  // tactical yellow-gold ring
                MakeMat(new Color(.13f, .14f, .16f, 1f), .80f, .36f),  // dark steel flared nozzle
            };
        }

        // Procedural 3D F1/F2 anti-tank bazooka rocket matching FX4_BazookaRocket from efek-tembakan-bazooka.blend.
        // Local +Z points forward (brass nose tip at z = 0, tail nozzle at z = -BazookaRocketLength).
        private void BuildBazookaRocketAsset()
        {
            const int segs = 10;
            const float len = BazookaRocketLength;
            var verts = new List<Vector3>();
            var steelTris = new List<int>();
            var redTris = new List<int>();
            var brassTris = new List<int>();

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
            void Stitch(List<int> tris, int a, int b)
            {
                for (int i = 0; i < segs; i++)
                {
                    int n = (i + 1) % segs;
                    tris.Add(a + i); tris.Add(b + i); tris.Add(b + n);
                    tris.Add(a + i); tris.Add(b + n); tris.Add(a + n);
                }
            }

            // Nosecone (z = 0 -> -0.35 * len): brass contact tip -> crimson warhead -> brass fuze collar
            int tip = verts.Count; verts.Add(Vector3.zero);
            int rTip = AddRing(-.05f * len, .016f);
            int rCone = AddRing(-.17f * len, .054f);
            int rBand = AddRing(-.24f * len, .084f);
            int rWar = AddRing(-.36f * len, .088f);
            int rNeck = AddRing(-.44f * len, .048f);
            int rTail = AddRing(-.90f * len, .042f);
            int rNoz = AddRing(-len, .052f);
            int backCap = verts.Count; verts.Add(new Vector3(0f, 0f, -len));

            for (int i = 0; i < segs; i++)
            {
                int n = (i + 1) % segs;
                brassTris.Add(tip); brassTris.Add(rTip + i); brassTris.Add(rTip + n);
                steelTris.Add(backCap); steelTris.Add(rNoz + n); steelTris.Add(rNoz + i);
            }
            Stitch(redTris, rTip, rCone);
            Stitch(brassTris, rCone, rBand);
            Stitch(redTris, rBand, rWar);
            Stitch(steelTris, rWar, rNeck);
            Stitch(steelTris, rNeck, rTail);
            Stitch(steelTris, rTail, rNoz);

            // 4 swept stabilizing tail fins
            float finF = -.70f * len, finB = -.98f * len, finR = .145f, finT = .010f;
            for (int f = 0; f < 4; f++)
            {
                float a = (f * 90f + 45f) * Mathf.Deg2Rad;
                Vector3 rad = new(Mathf.Cos(a), Mathf.Sin(a), 0f);
                Vector3 tan = new(-rad.y, rad.x, 0f);
                int b = verts.Count;
                Vector3 p0 = rad * .038f + Vector3.forward * finF;
                Vector3 p1 = rad * finR + Vector3.forward * (finF - .10f * len);
                Vector3 p2 = rad * finR + Vector3.forward * finB;
                Vector3 p3 = rad * .038f + Vector3.forward * finB;
                verts.Add(p0 + tan * finT); verts.Add(p1 + tan * finT); verts.Add(p2 + tan * finT); verts.Add(p3 + tan * finT);
                verts.Add(p0 - tan * finT); verts.Add(p1 - tan * finT); verts.Add(p2 - tan * finT); verts.Add(p3 - tan * finT);
                steelTris.Add(b + 0); steelTris.Add(b + 1); steelTris.Add(b + 2);
                steelTris.Add(b + 0); steelTris.Add(b + 2); steelTris.Add(b + 3);
                steelTris.Add(b + 4); steelTris.Add(b + 6); steelTris.Add(b + 5);
                steelTris.Add(b + 4); steelTris.Add(b + 7); steelTris.Add(b + 6);
                steelTris.Add(b + 1); steelTris.Add(b + 5); steelTris.Add(b + 6);
                steelTris.Add(b + 1); steelTris.Add(b + 6); steelTris.Add(b + 2);
            }

            bazookaRocketMesh = Own(new Mesh { name = "Bazooka 3D rocket", subMeshCount = 3 });
            bazookaRocketMesh.SetVertices(verts);
            bazookaRocketMesh.SetTriangles(steelTris, 0);
            bazookaRocketMesh.SetTriangles(redTris, 1);
            bazookaRocketMesh.SetTriangles(brassTris, 2);
            bazookaRocketMesh.RecalculateNormals();
            bazookaRocketMesh.RecalculateBounds();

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
            bazookaRocketMaterials = new[]
            {
                MakeMat(new Color(.34f, .36f, .39f, 1f), .62f, .52f),  // gunmetal body + fins
                MakeMat(new Color(.88f, .14f, .09f, 1f), .16f, .50f),  // vivid red shaped-charge warhead
                MakeMat(new Color(.96f, .74f, .24f, 1f), .92f, .78f),  // polished brass fuze band & tip
            };
        }

        // Procedural 3D homing pod/rail missile matching FX3_Missile from efek-tembakan-roket-pod.blend:
        // sleek military grey body with 4 swept rear fins & 4 forward guidance canards, crimson-orange seeker cone,
        // yellow tactical band, and dark gunmetal exhaust nozzle. Local +Z forward (tip at z = 0, nozzle at -PodMissileLength).
        private void BuildPodMissileAsset()
        {
            const int segs = 10;
            const float len = PodMissileLength, rBody = .068f;
            var verts = new List<Vector3>();
            var bodyTris = new List<int>();
            var noseTris = new List<int>();
            var bandTris = new List<int>();
            var nozTris = new List<int>();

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
            void Stitch(List<int> tris, int a, int b)
            {
                for (int i = 0; i < segs; i++)
                {
                    int n = (i + 1) % segs;
                    tris.Add(a + i); tris.Add(b + i); tris.Add(b + n);
                    tris.Add(a + i); tris.Add(b + n); tris.Add(a + n);
                }
            }
            void AddFinSet(float zFront, float zBack, float rOuter, float zSweep, float halfThick)
            {
                for (int f = 0; f < 4; f++)
                {
                    float a = (f * 90f + 45f) * Mathf.Deg2Rad;
                    Vector3 rad = new(Mathf.Cos(a), Mathf.Sin(a), 0f);
                    Vector3 tan = new(-rad.y, rad.x, 0f);
                    int b = verts.Count;
                    Vector3 p0 = rad * (rBody * .88f) + Vector3.forward * zFront;
                    Vector3 p1 = rad * rOuter + Vector3.forward * (zFront - zSweep);
                    Vector3 p2 = rad * rOuter + Vector3.forward * zBack;
                    Vector3 p3 = rad * (rBody * .88f) + Vector3.forward * zBack;
                    verts.Add(p0 + tan * halfThick); verts.Add(p1 + tan * halfThick); verts.Add(p2 + tan * halfThick); verts.Add(p3 + tan * halfThick);
                    verts.Add(p0 - tan * halfThick); verts.Add(p1 - tan * halfThick); verts.Add(p2 - tan * halfThick); verts.Add(p3 - tan * halfThick);
                    bodyTris.Add(b + 0); bodyTris.Add(b + 1); bodyTris.Add(b + 2);
                    bodyTris.Add(b + 0); bodyTris.Add(b + 2); bodyTris.Add(b + 3);
                    bodyTris.Add(b + 4); bodyTris.Add(b + 6); bodyTris.Add(b + 5);
                    bodyTris.Add(b + 4); bodyTris.Add(b + 7); bodyTris.Add(b + 6);
                    bodyTris.Add(b + 1); bodyTris.Add(b + 5); bodyTris.Add(b + 6);
                    bodyTris.Add(b + 1); bodyTris.Add(b + 6); bodyTris.Add(b + 2);
                }
            }

            int tip = verts.Count; verts.Add(Vector3.zero);
            int rNoseMid = AddRing(-.12f * len, rBody * .66f);
            int rNoseEnd = AddRing(-.24f * len, rBody);
            int rBandStart = AddRing(-.34f * len, rBody * 1.02f);
            int rBandEnd = AddRing(-.44f * len, rBody * 1.02f);
            int rTail = AddRing(-.90f * len, rBody * .96f);
            int rNoz = AddRing(-len, rBody * .78f);
            int backCap = verts.Count; verts.Add(new Vector3(0f, 0f, -len));

            for (int i = 0; i < segs; i++)
            {
                int n = (i + 1) % segs;
                noseTris.Add(tip); noseTris.Add(rNoseMid + i); noseTris.Add(rNoseMid + n);
                nozTris.Add(backCap); nozTris.Add(rNoz + n); nozTris.Add(rNoz + i);
            }
            Stitch(noseTris, rNoseMid, rNoseEnd);
            Stitch(bodyTris, rNoseEnd, rBandStart);
            Stitch(bandTris, rBandStart, rBandEnd);
            Stitch(bodyTris, rBandEnd, rTail);
            Stitch(nozTris, rTail, rNoz);

            // 4 forward guidance canards + 4 broad swept rear cruciform stabilizing fins
            AddFinSet(-.25f * len, -.36f * len, .145f, .05f * len, .009f);
            AddFinSet(-.68f * len, -.96f * len, .215f, .12f * len, .011f);

            podMissileMesh = Own(new Mesh { name = "Pod homing missile", subMeshCount = 4 });
            podMissileMesh.SetVertices(verts);
            podMissileMesh.SetTriangles(bodyTris, 0);
            podMissileMesh.SetTriangles(noseTris, 1);
            podMissileMesh.SetTriangles(bandTris, 2);
            podMissileMesh.SetTriangles(nozTris, 3);
            podMissileMesh.RecalculateNormals();
            podMissileMesh.RecalculateBounds();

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
            podMissileMaterials = new[]
            {
                MakeMat(new Color(.66f, .68f, .71f, 1f), .46f, .56f),  // light military grey fuselage & fins
                MakeMat(new Color(.92f, .20f, .08f, 1f), .14f, .55f),  // crimson-orange homing seeker nosecone
                MakeMat(new Color(.96f, .76f, .16f, 1f), .35f, .55f),  // yellow-gold tactical band
                MakeMat(new Color(.14f, .15f, .17f, 1f), .75f, .35f),  // dark gunmetal exhaust nozzle
            };
        }

        // Procedural 3D F2 artillery barrage rocket matching Mesh_ArtF2Rocket from efek-tembakan-artileri-roket-f2.blend:
        // rugged olive-gunmetal fuselage + 4 clipped-delta fins, crimson-orange HE warhead, yellow stripe, flared nozzle.
        // Local +Z points forward (nose tip at z = 0, nozzle at z = -ArtF2RocketLength).
        private void BuildArtF2RocketAsset()
        {
            const int segs = 10;
            const float len = ArtF2RocketLength, rBody = .094f;
            var verts = new List<Vector3>();
            var bodyTris = new List<int>();
            var noseTris = new List<int>();
            var bandTris = new List<int>();
            var nozTris = new List<int>();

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
            void Stitch(List<int> tris, int a, int b)
            {
                for (int i = 0; i < segs; i++)
                {
                    int n = (i + 1) % segs;
                    tris.Add(a + i); tris.Add(b + i); tris.Add(b + n);
                    tris.Add(a + i); tris.Add(b + n); tris.Add(a + n);
                }
            }

            int tip = verts.Count; verts.Add(Vector3.zero);
            int rNoseMid = AddRing(-.14f * len, rBody * .70f);
            int rNoseEnd = AddRing(-.26f * len, rBody);
            int rBandEnd = AddRing(-.34f * len, rBody * 1.02f);
            int rTail = AddRing(-.88f * len, rBody * .96f);
            int rNeck = AddRing(-.94f * len, rBody * .74f);
            int rNoz = AddRing(-len, rBody * .90f);
            int backCap = verts.Count; verts.Add(new Vector3(0f, 0f, -len));

            for (int i = 0; i < segs; i++)
            {
                int n = (i + 1) % segs;
                noseTris.Add(tip); noseTris.Add(rNoseMid + i); noseTris.Add(rNoseMid + n);
                nozTris.Add(backCap); nozTris.Add(rNoz + n); nozTris.Add(rNoz + i);
            }
            Stitch(noseTris, rNoseMid, rNoseEnd);
            Stitch(bandTris, rNoseEnd, rBandEnd);
            Stitch(bodyTris, rBandEnd, rTail);
            Stitch(nozTris, rTail, rNeck);
            Stitch(nozTris, rNeck, rNoz);

            // 4 sturdy clipped-delta artillery stabilizing fins
            for (int f = 0; f < 4; f++)
            {
                float a = (f * 90f + 45f) * Mathf.Deg2Rad;
                Vector3 rad = new(Mathf.Cos(a), Mathf.Sin(a), 0f);
                Vector3 tan = new(-rad.y, rad.x, 0f);
                int b = verts.Count;
                Vector3 p0 = rad * (rBody * .88f) + Vector3.forward * (-.66f * len);
                Vector3 p1 = rad * .24f + Vector3.forward * (-.76f * len);
                Vector3 p2 = rad * .24f + Vector3.forward * (-.96f * len);
                Vector3 p3 = rad * (rBody * .88f) + Vector3.forward * (-.96f * len);
                verts.Add(p0 + tan * .013f); verts.Add(p1 + tan * .013f); verts.Add(p2 + tan * .013f); verts.Add(p3 + tan * .013f);
                verts.Add(p0 - tan * .013f); verts.Add(p1 - tan * .013f); verts.Add(p2 - tan * .013f); verts.Add(p3 - tan * .013f);
                bodyTris.Add(b + 0); bodyTris.Add(b + 1); bodyTris.Add(b + 2);
                bodyTris.Add(b + 0); bodyTris.Add(b + 2); bodyTris.Add(b + 3);
                bodyTris.Add(b + 4); bodyTris.Add(b + 6); bodyTris.Add(b + 5);
                bodyTris.Add(b + 4); bodyTris.Add(b + 7); bodyTris.Add(b + 6);
                bodyTris.Add(b + 1); bodyTris.Add(b + 5); bodyTris.Add(b + 6);
                bodyTris.Add(b + 1); bodyTris.Add(b + 6); bodyTris.Add(b + 2);
            }

            artF2RocketMesh = Own(new Mesh { name = "Artillery F2 3D rocket", subMeshCount = 4 });
            artF2RocketMesh.SetVertices(verts);
            artF2RocketMesh.SetTriangles(bodyTris, 0);
            artF2RocketMesh.SetTriangles(noseTris, 1);
            artF2RocketMesh.SetTriangles(bandTris, 2);
            artF2RocketMesh.SetTriangles(nozTris, 3);
            artF2RocketMesh.RecalculateNormals();
            artF2RocketMesh.RecalculateBounds();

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
            artF2RocketMaterials = new[]
            {
                MakeMat(new Color(.36f, .39f, .34f, 1f), .54f, .48f),  // rugged F2 olive-gunmetal fuselage & fins
                MakeMat(new Color(.90f, .18f, .07f, 1f), .16f, .52f),  // vivid crimson-orange HE artillery warhead
                MakeMat(new Color(.96f, .74f, .16f, 1f), .68f, .60f),  // yellow tactical artillery ring
                MakeMat(new Color(.14f, .15f, .17f, 1f), .76f, .35f),  // dark steel flared nozzle
            };
        }

        // 3D metallic brass shell casing matching Mat_Senapan_Brass from efek-tembakan-senapan.blend.
        private void BuildCasingAsset()
        {
            const int segs = 8;
            const float halfLen = .044f, r1 = .015f, r2 = .0125f;
            var verts = new List<Vector3>();
            var tris = new List<int>();
            int cBack = 0; verts.Add(new Vector3(0f, 0f, -halfLen));
            int cFront = 1; verts.Add(new Vector3(0f, 0f, halfLen));
            int ringA = verts.Count;
            for (int i = 0; i < segs; i++)
            {
                float a = i * (Mathf.PI * 2f / segs);
                verts.Add(new Vector3(Mathf.Cos(a) * r1, Mathf.Sin(a) * r1, -halfLen));
            }
            int ringB = verts.Count;
            for (int i = 0; i < segs; i++)
            {
                float a = i * (Mathf.PI * 2f / segs);
                verts.Add(new Vector3(Mathf.Cos(a) * r2, Mathf.Sin(a) * r2, halfLen));
            }
            for (int i = 0; i < segs; i++)
            {
                int n = (i + 1) % segs;
                tris.Add(ringA + i); tris.Add(ringB + i); tris.Add(ringB + n);
                tris.Add(ringA + i); tris.Add(ringB + n); tris.Add(ringA + n);
                tris.Add(cBack); tris.Add(ringA + n); tris.Add(ringA + i);
                tris.Add(cFront); tris.Add(ringB + i); tris.Add(ringB + n);
            }
            casingMesh = Own(new Mesh { name = "Brass shell casing" });
            casingMesh.SetVertices(verts);
            casingMesh.SetTriangles(tris, 0);
            casingMesh.RecalculateNormals();
            casingMesh.RecalculateBounds();

            var litTemplate = Resources.Load<Material>("BuildShaders/Lit");
            Shader litShader = litTemplate != null ? litTemplate.shader : Shader.Find("Universal Render Pipeline/Lit");
            casingMaterial = litShader != null ? Own(new Material(litShader)) : MaterialOf(0);
            casingMaterial.enableInstancing = true;
            var brass = new Color(1.0f, .78f, .28f, 1f);
            casingMaterial.SetColor("_BaseColor", brass);
            casingMaterial.SetColor("_Color", brass);
            if (casingMaterial.HasProperty("_Metallic")) casingMaterial.SetFloat("_Metallic", .92f);
            if (casingMaterial.HasProperty("_Smoothness")) casingMaterial.SetFloat("_Smoothness", .82f);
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
                return flight.Style is 4 or 8 ? .52f : flight.Style == 7 && flight.Scale < 1f ? .54f : .72f;
            return small ? .16f : .55f;
        }

        // Billboard pushed toward the camera by most of its size so the lower half is not cut by the terrain.
        // Teal energy-core flash on top of the unit death (Faction 1 Tech 2 machines).
        private void EnergyFlash(Vector3 point, float scale) => Blast(energyBlast, point, Mathf.Clamp(scale, .6f, 2.2f));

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
                if (traces[i].BazookaRenderer != null) traces[i].BazookaRenderer.enabled = false;
                if (traces[i].PodMissileRenderer != null) traces[i].PodMissileRenderer.enabled = false;
                if (traces[i].ArtF2RocketRenderer != null) traces[i].ArtF2RocketRenderer.enabled = false;
                if (traces[i].F2T2RocketRenderer != null) traces[i].F2T2RocketRenderer.enabled = false;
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
            "kecil" => 1, "artileri" => 2, "roket" => 3, "roket_kecil" => 4, "roket_t2" => 5, "bazooka" => 6, "roket_pod" => 7, "artileri_roket_f2" => 8, "roket_t2_f2" => 9, "smg_biru" => 1, "smg_merah" => 1, "granat" => 0, _ => 0
        };

        internal void Projectile(Vector3 point, Vector3 velocity, int id = -1, string type = "", float scale = 1f)
        {
            int style = Style(type);
            float meshScale = 1f;
            if (id >= 0 && flights.TryGetValue(id, out Flight tagged) && tagged.Style is 6 or 7 or 8 or 9)
            {
                style = tagged.Style;   // preserve bazooka / pod-rocket / artileri-f2 / roket-t2-f2 flight tagged at Muzzle
                if (tagged.Style == 7 && tagged.Scale > .1f) meshScale = tagged.Scale;
            }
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
                var bazGo = new GameObject("Bazooka rocket mesh");
                bazGo.transform.SetParent(transform, false);
                bazGo.AddComponent<MeshFilter>().sharedMesh = bazookaRocketMesh;
                var br = bazGo.AddComponent<MeshRenderer>();
                br.sharedMaterials = bazookaRocketMaterials;
                br.shadowCastingMode = ShadowCastingMode.On;
                br.receiveShadows = false;
                br.enabled = false;
                var podGo = new GameObject("Pod missile mesh");
                podGo.transform.SetParent(transform, false);
                podGo.AddComponent<MeshFilter>().sharedMesh = podMissileMesh;
                var pr = podGo.AddComponent<MeshRenderer>();
                pr.sharedMaterials = podMissileMaterials;
                pr.shadowCastingMode = ShadowCastingMode.On;
                pr.receiveShadows = false;
                pr.enabled = false;
                var artGo = new GameObject("Artillery F2 rocket mesh");
                artGo.transform.SetParent(transform, false);
                artGo.AddComponent<MeshFilter>().sharedMesh = artF2RocketMesh;
                var ar = artGo.AddComponent<MeshRenderer>();
                ar.sharedMaterials = artF2RocketMaterials;
                ar.shadowCastingMode = ShadowCastingMode.On;
                ar.receiveShadows = false;
                ar.enabled = false;
                var f2T2Go = new GameObject("Rocket T2 F2 mesh");
                f2T2Go.transform.SetParent(transform, false);
                f2T2Go.AddComponent<MeshFilter>().sharedMesh = f2T2RocketMesh;
                var f2r = f2T2Go.AddComponent<MeshRenderer>();
                f2r.sharedMaterials = f2T2RocketMaterials;
                f2r.shadowCastingMode = ShadowCastingMode.On;
                f2r.receiveShadows = false;
                f2r.enabled = false;
                traces.Add(new Trace
                {
                    Halo = CreateTrace(), Core = CreateTrace(),
                    RocketTransform = rocketGo.transform, RocketRenderer = rr,
                    BazookaTransform = bazGo.transform, BazookaRenderer = br,
                    PodMissileTransform = podGo.transform, PodMissileRenderer = pr,
                    ArtF2RocketTransform = artGo.transform, ArtF2RocketRenderer = ar,
                    F2T2RocketTransform = f2T2Go.transform, F2T2RocketRenderer = f2r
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
            trace.MeshScale = meshScale;
            trace.Style = style;
            trace.Blue = type == "smg_biru";
            trace.Red = type == "smg_merah";
            trace.Ball = type == "granat";
            if (trace.Ball)
            {
                trace.MaxLength = trace.Length = GrenadeBall * widen;
                trace.CoreWidth = GrenadeBall * widen;
                trace.FromMuzzle = false;   // the whole ball shows as soon as it leaves the barrel
            }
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
                if ((traces[i].RocketRenderer != null && traces[i].RocketRenderer.enabled) ||
                    (traces[i].F2T2RocketRenderer != null && traces[i].F2T2RocketRenderer.enabled)) count++;
            return count;
        }

        internal (int TotalShots, int ActiveFlashes, int ActiveSmokes, int ActiveCasings) TestRifleFx()
        {
            int flashes = 0, smokes = 0, activeCasings = 0;
            foreach (var fx in rifleEffects)
            {
                if (!fx.Active) continue;
                if (fx.ApiQuad.enabled) flashes++;
                if (fx.AsapQuad.enabled) smokes++;
            }
            for (int i = 0; i < casings.Length; i++) if (casings[i].Active) activeCasings++;
            return (testRifleShots, flashes, smokes, activeCasings);
        }

        internal (int TotalShots, int ActiveBlasts, int ActiveSmokes, int FlyingRockets, int GroundFlashes) TestBazookaFx()
        {
            int blasts = 0, smokes = 0, flying = 0;
            foreach (var fx in bazookaEffects)
            {
                if (!fx.Active) continue;
                if (fx.ApiQuad.enabled) blasts++;
                if (fx.AsapQuad.enabled) smokes++;
            }
            for (int i = 0; i < traceCount; i++)
                if (traces[i].BazookaRenderer != null && traces[i].BazookaRenderer.enabled) flying++;
            return (testBazookaShots, blasts, smokes, flying, testLastGroundFlashes);
        }

        internal (int TotalShots, int ActiveBlasts, int ActiveSmokes, int FlyingMissiles, int GroundFlashes) TestPodRocketFx()
        {
            int blasts = 0, smokes = 0, flying = 0;
            foreach (var fx in podRocketEffects)
            {
                if (!fx.Active) continue;
                if (fx.ApiQuad.enabled) blasts++;
                if (fx.AsapQuad.enabled) smokes++;
            }
            for (int i = 0; i < traceCount; i++)
                if (traces[i].PodMissileRenderer != null && traces[i].PodMissileRenderer.enabled) flying++;
            return (testPodRocketShots, blasts, smokes, flying, testLastGroundFlashes);
        }

        internal (int TotalShots, int ActiveBlasts, int ActiveSmokes, int FlyingRockets, int GroundFlashes) TestArtF2Fx()
        {
            int blasts = 0, smokes = 0, flying = 0;
            foreach (var fx in artF2Effects)
            {
                if (!fx.Active) continue;
                if (fx.ApiQuad.enabled) blasts++;
                if (fx.AsapQuad.enabled) smokes++;
            }
            for (int i = 0; i < traceCount; i++)
                if (traces[i].ArtF2RocketRenderer != null && traces[i].ArtF2RocketRenderer.enabled) flying++;
            return (testArtF2Shots, blasts, smokes, flying, testLastGroundFlashes);
        }

        internal (int T1, int T2, int T3, int T4, int ActiveApi, int ActiveAsap, int GroundFlashes) TestCannonFx()
        {
            int activeApi = 0, activeAsap = 0;
            foreach (var fx in cannonEffects)
            {
                if (!fx.Active) continue;
                if (fx.ApiQuad.enabled) activeApi++;
                if (fx.AsapQuad.enabled) activeAsap++;
            }
            return (testCannonShots[0], testCannonShots[1], testCannonShots[2], testCannonShots[3],
                activeApi, activeAsap, testLastGroundFlashes);
        }

        internal (int Senapan, int Meriam, int Roket, int Artileri, int UnitHits, int BuildingHits, int ActiveApi, int ActiveAsap, int GroundFlashes) TestImpactFx()
        {
            int activeApi = 0, activeAsap = 0;
            foreach (var fx in impactEffects)
            {
                if (!fx.Active) continue;
                if (fx.ApiQuad.enabled) activeApi++;
                if (fx.AsapQuad.enabled) activeAsap++;
            }
            return (testImpactCounts[0], testImpactCounts[1], testImpactCounts[2], testImpactCounts[3],
                testImpactUnitHits, testImpactBuildingHits, activeApi, activeAsap, testLastGroundFlashes);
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
                    if (trace.BazookaRenderer != null) trace.BazookaRenderer.enabled = false;
                    if (trace.PodMissileRenderer != null) trace.PodMissileRenderer.enabled = false;
                    if (trace.ArtF2RocketRenderer != null) trace.ArtF2RocketRenderer.enabled = false;
                    if (trace.F2T2RocketRenderer != null) trace.F2T2RocketRenderer.enabled = false;
                    return;
                }
                trace.Length = Mathf.Min(trace.MaxLength, flown);
            }
            if (trace.Style <= 2)
            {
                // Shell: one flat yellowish dash, no halo.
                trace.Halo.enabled = false;
                if (trace.RocketRenderer != null) trace.RocketRenderer.enabled = false;
                if (trace.BazookaRenderer != null) trace.BazookaRenderer.enabled = false;
                if (trace.PodMissileRenderer != null) trace.PodMissileRenderer.enabled = false;
                if (trace.ArtF2RocketRenderer != null) trace.ArtF2RocketRenderer.enabled = false;
                if (trace.F2T2RocketRenderer != null) trace.F2T2RocketRenderer.enabled = false;
                if (!trace.Dash || trace.BallCurve != trace.Ball)
                {
                    trace.Core.widthCurve = trace.Ball ? BallWidth : DashWidth;
                    trace.Dash = true;
                    trace.BallCurve = trace.Ball;
                }
                if (trace.Ball)
                {
                    // Centred on the round: half the ball ahead of the sample point, half behind.
                    DrawTrace(trace.Core, point + trace.Direction * trace.Length * .5f, trace.Direction, trace.Length,
                        trace.CoreWidth, GrenadeGlow, GrenadeGlow);
                    return;
                }
                Color dash = trace.Blue ? SmgBlue : trace.Red ? SmgRed : ShellYellow;
                DrawTrace(trace.Core, point, trace.Direction, trace.Length, trace.CoreWidth, dash, dash);
                return;
            }
            if (trace.Dash) { trace.Core.widthCurve = TaperWidth; trace.Dash = false; trace.BallCurve = false; }
            if (trace.Style == 5 && trace.RocketRenderer != null)
            {
                if (trace.BazookaRenderer != null) trace.BazookaRenderer.enabled = false;
                if (trace.PodMissileRenderer != null) trace.PodMissileRenderer.enabled = false;
                if (trace.ArtF2RocketRenderer != null) trace.ArtF2RocketRenderer.enabled = false;
                if (trace.F2T2RocketRenderer != null) trace.F2T2RocketRenderer.enabled = false;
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
            if (trace.Style == 6 && trace.BazookaRenderer != null)
            {
                if (trace.RocketRenderer != null) trace.RocketRenderer.enabled = false;
                if (trace.PodMissileRenderer != null) trace.PodMissileRenderer.enabled = false;
                if (trace.ArtF2RocketRenderer != null) trace.ArtF2RocketRenderer.enabled = false;
                if (trace.F2T2RocketRenderer != null) trace.F2T2RocketRenderer.enabled = false;
                // 3D anti-tank bazooka rocket with blazing golden-orange solid-fuel motor exhaust behind tail nozzle!
                float zoomScale = Mathf.Lerp(1f, Mathf.Sqrt(Mathf.Max(1f, terrain.View.orthographicSize / 47f)), .40f);
                float bodyLen = BazookaRocketLength * zoomScale;
                trace.BazookaTransform.SetPositionAndRotation(point, Quaternion.LookRotation(trace.Direction, Vector3.up));
                trace.BazookaTransform.localScale = Vector3.one * zoomScale;
                trace.BazookaRenderer.enabled = true;

                float flown = trace.FromMuzzle ? Vector3.Dot(point - trace.Origin, trace.Direction) : bodyLen + trace.MaxLength;
                float tailDist = Mathf.Min(bodyLen * .94f, Mathf.Max(0f, flown - .08f));
                Vector3 nozzle = point - trace.Direction * tailDist;
                float flameLen = Mathf.Min(trace.MaxLength * zoomScale, Mathf.Max(.30f, flown - bodyLen * .30f));
                var bHalo = new Color(1f, .48f, .08f, .82f);
                var bCore = new Color(1f, .95f, .72f, 1f);
                DrawTrace(trace.Halo, nozzle, trace.Direction, flameLen, trace.HaloWidth, bHalo, WithAlpha(bHalo, 0));
                DrawTrace(trace.Core, nozzle, trace.Direction, flameLen, trace.CoreWidth, bCore, WithAlpha(bCore, 0));
                return;
            }
            if (trace.Style == 7 && trace.PodMissileRenderer != null)
            {
                if (trace.RocketRenderer != null) trace.RocketRenderer.enabled = false;
                if (trace.BazookaRenderer != null) trace.BazookaRenderer.enabled = false;
                if (trace.ArtF2RocketRenderer != null) trace.ArtF2RocketRenderer.enabled = false;
                if (trace.F2T2RocketRenderer != null) trace.F2T2RocketRenderer.enabled = false;
                // 3D homing pod/rail missile with blazing golden-orange exhaust strictly behind its tail nozzle!
                float unitMul = trace.MeshScale > .1f ? trace.MeshScale : 1f;
                float zoomScale = Mathf.Lerp(1f, Mathf.Sqrt(Mathf.Max(1f, terrain.View.orthographicSize / 47f)), .42f) * unitMul;
                float bodyLen = PodMissileLength * zoomScale;
                trace.PodMissileTransform.SetPositionAndRotation(point, Quaternion.LookRotation(trace.Direction, Vector3.up));
                trace.PodMissileTransform.localScale = Vector3.one * zoomScale;
                trace.PodMissileRenderer.enabled = true;

                float flown = trace.FromMuzzle ? Vector3.Dot(point - trace.Origin, trace.Direction) : bodyLen + trace.MaxLength;
                float tailDist = Mathf.Min(bodyLen * .94f, Mathf.Max(0f, flown - .08f));
                Vector3 nozzle = point - trace.Direction * tailDist;
                float flameLen = Mathf.Min(trace.MaxLength * zoomScale, Mathf.Max(.34f, flown - bodyLen * .28f));
                var pHalo = new Color(1f, .47f, .08f, .84f);
                var pCore = new Color(1f, .95f, .74f, 1f);
                DrawTrace(trace.Halo, nozzle, trace.Direction, flameLen, trace.HaloWidth * unitMul, pHalo, WithAlpha(pHalo, 0));
                DrawTrace(trace.Core, nozzle, trace.Direction, flameLen, trace.CoreWidth * unitMul, pCore, WithAlpha(pCore, 0));
                return;
            }
            if (trace.Style == 8 && trace.ArtF2RocketRenderer != null)
            {
                if (trace.RocketRenderer != null) trace.RocketRenderer.enabled = false;
                if (trace.BazookaRenderer != null) trace.BazookaRenderer.enabled = false;
                if (trace.PodMissileRenderer != null) trace.PodMissileRenderer.enabled = false;
                if (trace.F2T2RocketRenderer != null) trace.F2T2RocketRenderer.enabled = false;
                // 3D F2 artillery barrage rocket arcing along indirect trajectory with blazing motor flame behind nozzle!
                float zoomScale = Mathf.Lerp(1f, Mathf.Sqrt(Mathf.Max(1f, terrain.View.orthographicSize / 47f)), .44f);
                float bodyLen = ArtF2RocketLength * zoomScale;
                trace.ArtF2RocketTransform.SetPositionAndRotation(point, Quaternion.LookRotation(trace.Direction, Vector3.up));
                trace.ArtF2RocketTransform.localScale = Vector3.one * zoomScale;
                trace.ArtF2RocketRenderer.enabled = true;

                float flown = trace.FromMuzzle ? Vector3.Dot(point - trace.Origin, trace.Direction) : bodyLen + trace.MaxLength;
                float tailDist = Mathf.Min(bodyLen * .94f, Mathf.Max(0f, flown - .10f));
                Vector3 nozzle = point - trace.Direction * tailDist;
                float flameLen = Mathf.Min(trace.MaxLength * zoomScale, Mathf.Max(.38f, flown - bodyLen * .25f));
                var aHalo = new Color(1f, .48f, .08f, .86f);
                var aCore = new Color(1f, .96f, .74f, 1f);
                DrawTrace(trace.Halo, nozzle, trace.Direction, flameLen, trace.HaloWidth, aHalo, WithAlpha(aHalo, 0));
                DrawTrace(trace.Core, nozzle, trace.Direction, flameLen, trace.CoreWidth, aCore, WithAlpha(aCore, 0));
                return;
            }
            if (trace.Style == 9 && trace.F2T2RocketRenderer != null)
            {
                if (trace.RocketRenderer != null) trace.RocketRenderer.enabled = false;
                if (trace.BazookaRenderer != null) trace.BazookaRenderer.enabled = false;
                if (trace.PodMissileRenderer != null) trace.PodMissileRenderer.enabled = false;
                if (trace.ArtF2RocketRenderer != null) trace.ArtF2RocketRenderer.enabled = false;
                // 3D F2 T2 MLRS rocket physically roaring straight out of its tube with blazing motor jet behind nozzle!
                float zoomScale = Mathf.Lerp(1f, Mathf.Sqrt(Mathf.Max(1f, terrain.View.orthographicSize / 47f)), .44f);
                float bodyLen = F2T2RocketLength * zoomScale;
                trace.F2T2RocketTransform.SetPositionAndRotation(point, Quaternion.LookRotation(trace.Direction, Vector3.up));
                trace.F2T2RocketTransform.localScale = Vector3.one * zoomScale;
                trace.F2T2RocketRenderer.enabled = true;

                float flown = trace.FromMuzzle ? Vector3.Dot(point - trace.Origin, trace.Direction) : bodyLen + trace.MaxLength;
                float tailDist = Mathf.Min(bodyLen * .94f, Mathf.Max(0f, flown - .10f));
                Vector3 nozzle = point - trace.Direction * tailDist;
                float flameLen = Mathf.Min(trace.MaxLength * zoomScale, Mathf.Max(.42f, flown - bodyLen * .25f));
                var fHalo = new Color(1f, .46f, .07f, .88f);
                var fCore = new Color(1f, .95f, .72f, 1f);
                DrawTrace(trace.Halo, nozzle, trace.Direction, flameLen, trace.HaloWidth, fHalo, WithAlpha(fHalo, 0));
                DrawTrace(trace.Core, nozzle, trace.Direction, flameLen, trace.CoreWidth, fCore, WithAlpha(fCore, 0));
                return;
            }
            if (trace.RocketRenderer != null) trace.RocketRenderer.enabled = false;
            if (trace.BazookaRenderer != null) trace.BazookaRenderer.enabled = false;
            if (trace.PodMissileRenderer != null) trace.PodMissileRenderer.enabled = false;
            if (trace.ArtF2RocketRenderer != null) trace.ArtF2RocketRenderer.enabled = false;
            if (trace.F2T2RocketRenderer != null) trace.F2T2RocketRenderer.enabled = false;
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
            Vector3 seg = impact - flight.Previous;
            if (seg.sqrMagnitude < .0004f) seg = impact - flight.Origin;
            if (seg.sqrMagnitude > .0001f) flight.Incoming = seg.normalized;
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
                if (state.Style is 5 or 6 or 7 or 8 or 9)
                {
                    // Emit rocket wake strictly from the tail nozzle with organic lateral curl so it widens naturally.
                    float rLen = state.Style == 6 ? BazookaRocketLength
                        : state.Style == 7 ? PodMissileLength * (state.Scale > .1f ? state.Scale : 1f)
                        : state.Style == 8 ? ArtF2RocketLength
                        : state.Style == 9 ? F2T2RocketLength
                        : RocketLength;
                    Vector3 dir = (point - from) / length;
                    float backFrom = Mathf.Min(rLen * .92f, Mathf.Max(0f, Vector3.Dot(from - state.Origin, dir)));
                    float backTo = Mathf.Min(rLen * .92f, Mathf.Max(0f, Vector3.Dot(point - state.Origin, dir)));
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
                    if (state.Style is 5 or 6 or 7 or 8 or 9)
                    {
                        float curl = state.Style == 6 ? .22f : state.Style == 7 ? .25f : state.Style == 8 ? .28f : state.Style == 9 ? .30f : .36f;
                        puffVel += new Vector3(Range(dustRandom, -curl, curl), Range(dustRandom, .04f, .26f), Range(dustRandom, -curl, curl));
                        puffSize *= Range(dustRandom, .86f, 1.20f);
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
        // cannonTier: 1..4 selects baked 4-tier tank cannon VFX (0 = auto by style/scale).
        internal void Muzzle(int id, Vector3 point, Vector3 direction, float scale, string style, int seed,
            float smoke = 1f, int cannonTier = 0)
        {
            int type = Style(style);
            if (id >= 0)
                flights[id] = new Flight { Origin = point, Previous = point, Frame = snapshot, Born = snapshot,
                    Style = type, Scale = scale, FromMuzzle = true };
            if (type is 5 or 9) return;   // the baked launch (RocketLaunch) carries the flames, backblast and smoke
            if (type == 8 && artF2Data != null)
            {
                // Baked Blender F2 Rocket Artillery Walker VFX: 42-deg front tube ignition + downward -42-deg rear backblast
                // slamming into the ground + ground fire splash & rolling earthen dust + dual surface-illuminating lights!
                var ar = new Random(seed);
                Vector3 launchDir = direction.sqrMagnitude > 1e-4f ? direction.normalized : (Vector3.forward + Vector3.up).normalized;
                Vector3 flatDir = new(launchDir.x, 0f, launchDir.z);
                flatDir = flatDir.sqrMagnitude > 1e-4f ? flatDir.normalized : Vector3.forward;

                SpawnArtF2Fx(point, flatDir, 1f);
                // Pod front amber flash lighting the twin pixel-camo pods & team bands
                IlluminateBazooka(point + launchDir * .65f, 26f, 7.6f, .16f, new Color(1f, .58f, .14f));
                // Strong golden-orange ground backblast bounce behind the rear feet (feeds GroundFlash.hlsl!)
                Vector3 gndBack = point - flatDir * 2.4f;
                gndBack.y = terrain.SurfaceHeight(gndBack) + .95f;
                IlluminateBazooka(gndBack, 42f, 9.6f, .20f, new Color(1f, .46f, .08f));
                // 3D glowing sparks blasting up along launch tube AND down-and-back onto the dirt!
                Spray(sparks, ar, point + launchDir * .16f, 10, 5.5f, 14.5f, .024f, .048f, .09f, .22f, Hot, launchDir, -.10f, 2.5f, 4.8f);
                Vector3 rearVent = point - launchDir * 2.15f;
                Spray(sparks, ar, rearVent, 10, 4.2f, 12.0f, .022f, .046f, .09f, .22f, Hot, -launchDir, -.35f, 2.3f, 4.6f);
                return;
            }
            if (type == 7 && podRocketData != null)
            {
                // Baked Blender robot/tank pod & roof-rail missile launch VFX: crisp front starburst + compact rear vent
                // + airy backlit launch smoke + 3D sparks + warm pod/armor & GroundFlash terrain illumination!
                var pr = new Random(seed);
                Vector3 flatDir = new(direction.x, 0f, direction.z);
                flatDir = flatDir.sqrMagnitude > 1e-4f ? flatDir.normalized : Vector3.forward;
                float podScale = Mathf.Clamp(scale, .75f, 1.25f);

                SpawnPodRocketFx(point, flatDir, podScale);
                IlluminateBazooka(point + flatDir * (.55f * podScale), 30f * podScale, 8.8f * podScale, .16f,
                    new Color(1f, .56f, .12f));
                Spray(sparks, pr, point + flatDir * .16f, 8, 5.2f, 13.5f,
                    .022f * podScale, .046f * podScale, .08f, .20f, Hot, flatDir, -.12f, 2.5f, 4.6f);
                Spray(sparks, pr, point - flatDir * (1.20f * podScale), 5, 3.2f, 8.8f,
                    .018f * podScale, .036f * podScale, .07f, .16f, Hot, -flatDir, -.15f, 2.2f, 4.2f);
                return;
            }
            if (type == 6 && bazookaData != null)
            {
                // Baked Blender bazooka launch VFX: front ignition + violent fiery rear backblast + airy smoke/dust,
                // 3D rear backblast sparks, and surface-illuminating ground & armor lights (both backblast & muzzle).
                var br = new Random(seed);
                Vector3 flatDir = new(direction.x, 0f, direction.z);
                flatDir = flatDir.sqrMagnitude > 1e-4f ? flatDir.normalized : Vector3.forward;
                float tubeLen = bazookaData.tubeLength > .5f ? bazookaData.tubeLength : 2.08f;
                Vector3 backVenturi = point - flatDir * tubeLen;

                SpawnBazookaFx(point, flatDir, 1.05f);
                // Rear backblast light (strong warm orange lighting trooper's back & terrain surface behind!)
                IlluminateBazooka(backVenturi - flatDir * .85f, 44f, 9.2f, .22f, new Color(1f, .52f, .10f));
                // Front muzzle ignition light (lights launcher front & terrain ahead)
                IlluminateBazooka(point + flatDir * .45f, 20f, 5.6f, .14f, new Color(1f, .58f, .14f));
                // 3D hot sparks blasting backward out of rear venturi + forward ignition sparks
                Spray(sparks, br, backVenturi, 14, 4.5f, 13.5f, .026f, .052f, .10f, .24f, Hot, -flatDir, -.20f, 2.2f, 4.8f);
                Spray(sparks, br, point + flatDir * .12f, 5, 4.2f, 10.5f, .022f, .042f, .07f, .16f, Hot, flatDir, -.12f, 2.5f, 4.5f);
                return;
            }
            if (type == 1 && rifleData != null)
            {
                // Baked Blender rifle VFX (star-prong muzzle flash, sunlit volumetric gunsmoke, amber light, 3D casings).
                bool blueSmg = style is "smg_biru" or "smg_merah";
                float rifleScale = blueSmg ? .95f : Mathf.Clamp(Mathf.Max(.42f, scale) / .42f * 1.15f, 1.05f, 1.65f);
                var rr = new Random(seed);
                bool redSmg = style == "smg_merah";
                SpawnRifleFx(point, direction, rifleScale, seed, smoke, redSmg ? RifleRedTint : RifleFlameTint);
                IlluminateRifle(point + direction * (.25f * rifleScale), rifleScale, redSmg ? RifleRedLight : new Color(1f, .60f, .16f));
                Spray(sparks, rr, point + direction * (.08f * rifleScale), 5, 4.8f, 12.0f,
                    .018f * rifleScale, .034f * rifleScale, .06f, .15f, redSmg ? RedSpark : Hot, direction, -.12f, 2.8f, 4.6f);
                SpawnCasing(point, direction, rifleScale, rr);
                return;
            }
            if ((type == 0 || type == 2) && cannonData != null && cannonData.tiers != null && cannonData.tiers.Length >= 4)
            {
                // Baked 4-tier natural Blender tank cannon firing VFX: organic turbulent muzzle blast + airy sunlit
                // post-fire gunsmoke + lingering barrel wisp + 3D golden embers + surface & GroundFlash terrain lighting!
                int tierIdx = cannonTier is >= 1 and <= 4
                    ? cannonTier - 1
                    : type == 2 ? 2 : scale < .78f ? 0 : scale > 1.25f ? 2 : 1;
                var cr = new Random(seed);
                Vector3 aimDir = direction.sqrMagnitude > 1e-4f ? direction.normalized : Vector3.forward;
                Vector3 flatDir = new(aimDir.x, 0f, aimDir.z);
                flatDir = flatDir.sqrMagnitude > 1e-4f ? flatDir.normalized : Vector3.forward;
                float fxScale = tierIdx switch { 0 => 1.00f, 1 => 1.02f, 2 => 1.04f, _ => 1.06f };

                SpawnCannonFx(tierIdx, point, flatDir, fxScale, smoke);

                float lightPeak = tierIdx switch { 0 => 20f, 1 => 34f, 2 => 50f, _ => 70f };
                float lightRange = tierIdx switch { 0 => 7.0f, 1 => 10.0f, 2 => 13.5f, _ => 18.0f };
                float lightLife = tierIdx switch { 0 => .11f, 1 => .14f, 2 => .18f, _ => .23f };
                Color lightCol = tierIdx switch
                {
                    0 => new Color(1f, .70f, .24f),
                    1 => new Color(1f, .60f, .16f),
                    2 => new Color(1f, .54f, .12f),
                    _ => new Color(1f, .48f, .10f),
                };
                IlluminateBazooka(point + flatDir * (.65f + tierIdx * .35f), lightPeak, lightRange, lightLife, lightCol);

                int emberCount = tierIdx switch { 0 => 6, 1 => 10, 2 => 14, _ => 20 };
                float minSpd = 6.5f + tierIdx * 2.2f, maxSpd = 14.5f + tierIdx * 4.0f;
                float eMin = .018f + tierIdx * .003f, eMax = .034f + tierIdx * .005f;
                Spray(sparks, cr, point + aimDir * (.18f + tierIdx * .06f), emberCount, minSpd, maxSpd,
                    eMin, eMax, .12f, .28f + tierIdx * .06f, Hot, aimDir, -.12f, 2.6f, 4.8f);
                if (tierIdx >= 1)
                {
                    Vector3 rightSide = Vector3.Cross(Vector3.up, flatDir);
                    int sideCount = tierIdx == 1 ? 3 : tierIdx == 2 ? 5 : 7;
                    Vector3 sideBack = -flatDir * (tierIdx == 1 ? .06f : .20f);
                    Spray(sparks, cr, point + flatDir * (.14f + tierIdx * .04f) + rightSide * .18f, sideCount,
                        4.2f + tierIdx * 1.4f, 9.8f + tierIdx * 2.5f, eMin, eMax * .9f, .10f, .24f + tierIdx * .05f,
                        Hot, (rightSide + sideBack).normalized, -.15f, 2.2f, 4.4f);
                    Spray(sparks, cr, point + flatDir * (.14f + tierIdx * .04f) - rightSide * .18f, sideCount,
                        4.2f + tierIdx * 1.4f, 9.8f + tierIdx * 2.5f, eMin, eMax * .9f, .10f, .24f + tierIdx * .05f,
                        Hot, (-rightSide + sideBack).normalized, -.15f, 2.2f, 4.4f);
                }
                return;
            }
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

        /// <summary>First rocket of a Rocket Artillery T2 salvo: plays the dedicated F1 (15-tube) or F2 (10-tube)
        /// baked launch at the battery (it stands still while firing, so the effect stays where it started).</summary>
        internal void RocketLaunch(Transform unit, bool f2 = false)
        {
            LaunchData data = f2 && launchF2Data != null ? launchF2Data : launchData;
            Material[][] pages = f2 && launchF2Pages != null ? launchF2Pages : launchPages;
            if (data == null || pages == null || unit == null) return;
            LaunchFx launch = launches.Find(value => !value.Active);
            if (launch == null)
            {
                if (launches.Count >= 6) return;
                launch = new LaunchFx { Quads = new MeshRenderer[data.sets.Length],
                    Lamps = new Light[data.lights.Length] };
                for (int s = 0; s < launch.Quads.Length; s++)
                {
                    var owner = new GameObject("Rocket launch " + data.sets[s].name);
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
                    var curve = data.lights[l];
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
            for (int l = 0; l < launch.Lamps.Length && l < data.lights.Length; l++)
            {
                var c = data.lights[l].color;
                launch.Lamps[l].color = new Color(c[0], c[1], c[2]);
            }
            launch.Data = data;
            launch.Pages = pages;
            Vector3 forward = unit.forward;
            forward.y = 0;
            launch.Forward = forward.sqrMagnitude > 1e-4f ? forward.normalized : Vector3.forward;
            launch.Right = Vector3.Cross(Vector3.up, launch.Forward);
            launch.Origin = unit.position;
            launch.Born = clock - (f2 && launchF2Data != null ? RocketLaunchLeadF2 : RocketLaunchLead);
            launch.Active = true;
        }

        private void UpdateLaunches(ref int flashCount)
        {
            if (launches.Count == 0) return;
            Camera camera = terrain.View;
            Transform view = camera.transform;
            foreach (var launch in launches)
            {
                if (!launch.Active || launch.Data == null || launch.Pages == null) continue;
                var data = launch.Data;
                var pages = launch.Pages;
                int tiles = data.cols * data.rows;
                float time = clock - launch.Born;
                // Camera as seen from the battery, in the bake's azimuths: 0 behind the tank, 90 on its right.
                Vector3 toCamera = -view.forward;
                float azimuth = Mathf.Atan2(Vector3.Dot(toCamera, launch.Right), -Vector3.Dot(toCamera, launch.Forward))
                    * Mathf.Rad2Deg;
                float side = azimuth < 0 ? -1f : 1f;   // left of the tank: the right-hand bake, mirrored
                bool alive = false;
                float maxHalf = 0f;
                for (int s = 0; s < launch.Quads.Length && s < data.sets.Length; s++)
                {
                    int idx = Mathf.Clamp(Mathf.RoundToInt(Mathf.Abs(azimuth) / data.step), 0, data.sets[s].azimuths.Length - 1);
                    maxHalf = Mathf.Max(maxHalf, data.sets[s].azimuths[idx].halfSize);
                }
                for (int s = 0; s < launch.Quads.Length && s < data.sets.Length; s++)
                {
                    var set = data.sets[s];
                    int index = Mathf.Clamp(Mathf.RoundToInt(Mathf.Abs(azimuth) / data.step), 0, set.azimuths.Length - 1);
                    float age = (time - set.start) / set.life;
                    var quad = launch.Quads[s];
                    quad.enabled = age >= 0 && age < 1 && pages[s][index].mainTexture != null;
                    if (age < 1) alive = true;
                    if (!quad.enabled) continue;
                    var place = set.azimuths[index];
                    // Push the camera-facing flipbook forward along the exact viewing ray so the lower half (backblast,
                    // ground dust, lower smoke) is never sliced off by the terrain depth buffer, while keeping Api (s=0)
                    // strictly in front of Asap (s=1) so blazing launch flames are never hidden behind the smoke cloud!
                    float bias = maxHalf * .96f + 2.4f + (s == 0 ? .65f : 0f);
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
                    quad.sharedMaterial = pages[s][index];
                    tileValues.SetColor("_Color", Color.white);
                    tileValues.SetFloat("_Glow", s == 0 ? LaunchFlameGlow : 1f);
                    tileValues.SetFloat("_Tile", age * (tiles - 1));
                    quad.SetPropertyBlock(tileValues);
                }
                float frame = time * data.fps;    // Blender frame - 1
                for (int l = 0; l < launch.Lamps.Length && l < data.lights.Length; l++)
                {
                    var curve = data.lights[l];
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
            flash.TerrainGlow = false;
            flash.Lifetime = ground ? .2f : artillery ? .105f : .135f;
            flash.Peak = ground ? 95f * scale * scale : (artillery ? 36f : 29f) * scale;
            flash.Source.color = new Color(1f, .75f, .42f);
            flash.Source.transform.position = position;
            flash.Source.range = ground ? 10f * scale : 2.1f + 7.5f * scale;
            flash.Source.intensity = flash.Peak;
            flash.Source.enabled = true;
        }

        private void IlluminateRifle(Vector3 position, float rifleScale, Color colour)
        {
            LaunchLight flash = lights.Find(light => !light.Source.enabled);
            if (flash == null && lights.Count < MaxLaunchLights)
            {
                var lamp = new GameObject("Combat point light").AddComponent<Light>();
                lamp.transform.SetParent(transform, false);
                lamp.type = LightType.Point;
                lamp.shadows = LightShadows.None;
                lamp.color = new Color(1f, .62f, .18f);
                flash = new LaunchLight { Source = lamp };
                lights.Add(flash);
            }
            if (flash == null)
            {
                flash = lights[0];
                foreach (var light in lights)
                    if (light.Source.intensity < flash.Source.intensity) flash = light;
            }
            flash.Born = ImpactStart;
            flash.Ground = false;
            flash.TerrainGlow = true;
            flash.Lifetime = .12f;
            flash.Peak = 22f * rifleScale;
            flash.Source.color = colour;
            flash.Source.transform.position = position;
            flash.Source.range = 6.0f * rifleScale;
            flash.Source.intensity = flash.Peak;
            flash.Source.enabled = true;
        }

        private void SpawnRifleFx(Vector3 point, Vector3 direction, float rifleScale, int seed, float smoke, Color tint)
        {
            testRifleShots++;
            RifleFx fx = rifleEffects.Find(v => !v.Active);
            if (fx == null && rifleEffects.Count < MaxRifleFx)
            {
                MeshRenderer MakeQuad(string label)
                {
                    var go = new GameObject(label);
                    go.transform.SetParent(transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = quad;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.enabled = false;
                    return mr;
                }
                fx = new RifleFx { ApiQuad = MakeQuad("Rifle flash"), AsapQuad = MakeQuad("Rifle smoke") };
                rifleEffects.Add(fx);
            }
            if (fx == null)
            {
                // Recycle the oldest active rifle effect when more than 48 shots overlap at once.
                fx = rifleEffects[0];
                foreach (var item in rifleEffects)
                    if (item.Born < fx.Born) fx = item;
            }
            Vector3 fwd = new(direction.x, 0f, direction.z);
            fx.Forward = fwd.sqrMagnitude > 1e-4f ? fwd.normalized : Vector3.forward;
            fx.Right = Vector3.Cross(Vector3.up, fx.Forward);
            fx.Origin = point;
            fx.Born = ImpactStart;
            fx.Scale = rifleScale;
            fx.SmokeAlpha = Mathf.Clamp(.76f + smoke * .24f, .76f, .96f);
            fx.Variation = Math.Abs(seed) % rifleData.rows;
            fx.Tint = tint;
            fx.Active = true;
        }

        private void UpdateRifleFx(Camera camera)
        {
            if (rifleEffects.Count == 0 || rifleData == null) return;
            Transform view = camera.transform;
            Vector3 toCamera = -view.forward;
            int asapTiles = rifleData.cols * rifleData.rows;
            foreach (var fx in rifleEffects)
            {
                if (!fx.Active) continue;
                float time = clock - fx.Born;
                float azimuth = Mathf.Atan2(Vector3.Dot(toCamera, fx.Right), -Vector3.Dot(toCamera, fx.Forward))
                    * Mathf.Rad2Deg;
                float side = azimuth < 0f ? -1f : 1f;
                int index = Mathf.Clamp(Mathf.RoundToInt(Mathf.Abs(azimuth) / rifleData.step), 0, rifleApiPages.Length - 1);

                bool alive = false;
                float camDist = Vector3.Distance(view.position, fx.Origin);
                float zoomBoost = camera.orthographic
                    ? Mathf.Clamp(Mathf.Sqrt(Mathf.Max(1f, camera.orthographicSize / 22f)), 1f, 1.65f)
                    : Mathf.Clamp(camDist / 22f, 1f, 1.55f);
                float drawScale = fx.Scale * zoomBoost;

                // 1) Blazing star-prong muzzle flash (1 row of 4 tiles, tile 3 is empty)
                float apiAge = time / rifleData.apiLife;
                fx.ApiQuad.enabled = apiAge >= 0f && apiAge < 1f && rifleApiPages[index].mainTexture != null;
                if (fx.ApiQuad.enabled)
                {
                    alive = true;
                    PositionRifleQuad(fx.ApiQuad, camera, fx.Origin, rifleData.api[index], side, drawScale, .45f);
                    fx.ApiQuad.sharedMaterial = rifleApiPages[index];
                    rifleTileValues.SetColor("_Color", fx.Tint);
                    rifleTileValues.SetFloat("_TintRgb", fx.Tint == RifleRedTint ? 1f : 0f);
                    rifleTileValues.SetFloat("_Glow", RifleFlameGlow);
                    rifleTileValues.SetFloat("_Tile", fx.Variation * rifleData.cols + apiAge * (rifleData.cols - 1));
                    fx.ApiQuad.SetPropertyBlock(rifleTileValues);
                }

                // 2) Delicate backlit volumetric gunsmoke puff (16 tiles, tile 15 is empty)
                float asapAge = time / rifleData.asapLife;
                fx.AsapQuad.enabled = asapAge >= 0f && asapAge < 1f && rifleAsapPages[index].mainTexture != null;
                if (fx.AsapQuad.enabled)
                {
                    alive = true;
                    PositionRifleQuad(fx.AsapQuad, camera, fx.Origin, rifleData.asap[index], side, fx.Scale * Mathf.Lerp(1f, zoomBoost, .5f), .32f);
                    fx.AsapQuad.sharedMaterial = rifleAsapPages[index];
                    rifleTileValues.SetColor("_Color", new Color(1f, 1f, 1f, fx.SmokeAlpha));
                    rifleTileValues.SetFloat("_TintRgb", 0f);
                    rifleTileValues.SetFloat("_Glow", 1.48f);
                    rifleTileValues.SetFloat("_Tile", asapAge * (asapTiles - 1));
                    fx.AsapQuad.SetPropertyBlock(rifleTileValues);
                }

                fx.Active = alive;
                if (!alive) { fx.ApiQuad.enabled = false; fx.AsapQuad.enabled = false; }
            }
        }

        private static void PositionRifleQuad(MeshRenderer renderer, Camera camera, Vector3 origin, LaunchPlace place,
            float side, float scale, float extraBias)
        {
            Transform view = camera.transform;
            float half = place.halfSize * scale;
            float bias = half * .55f + extraBias;
            Vector3 offset = (view.right * (place.right * side) + view.up * place.up) * scale;
            Vector3 centre;
            float scaleFactor = 1f;
            if (!camera.orthographic)
            {
                Vector3 ray = origin - view.position;
                float depth = Vector3.Dot(view.forward, ray);
                if (depth > camera.nearClipPlane * 2.2f)
                    scaleFactor = 1f - Mathf.Clamp(bias / depth, 0f, .45f);
                centre = view.position + (ray + offset) * scaleFactor;
            }
            else
            {
                centre = origin - view.forward * bias + offset;
            }
            renderer.transform.SetPositionAndRotation(centre, view.rotation);
            renderer.transform.localScale = new Vector3(side * half, half, half) * scaleFactor;
        }

        private void SpawnCasing(Vector3 muzzle, Vector3 direction, float rifleScale, Random r)
        {
            if (casingMesh == null) return;
            Vector3 flat = new(direction.x, 0f, direction.z);
            flat = flat.sqrMagnitude > 1e-4f ? flat.normalized : Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, flat);
            Vector3 breech = muzzle - flat * (.42f * rifleScale) + right * (.09f * rifleScale);
            casings[nextCasing] = new ShellCasing
            {
                Position = breech,
                Velocity = right * Range(r, 1.45f, 2.25f) + flat * Range(r, -.55f, .15f) + Vector3.up * Range(r, 1.35f, 2.0f),
                Spin = new Vector3(Range(r, 14f, 23f), Range(r, 10f, 18f), Range(r, 8f, 15f)),
                Rotation = Quaternion.Euler(Range(r, 0f, 360f), Range(r, 0f, 360f), Range(r, 0f, 360f)),
                Born = clock,
                Life = Range(r, 1.8f, 2.5f),
                Scale = Mathf.Clamp(rifleScale * 1.05f, 1.25f, 1.75f),
                Bounces = 0,
                Active = true
            };
            nextCasing = (nextCasing + 1) % MaxCasings;
        }

        private void UpdateCasings(float dt)
        {
            if (casingMesh == null || casingMaterial == null) return;
            int drawCount = 0;
            for (int i = 0; i < MaxCasings; i++)
            {
                if (!casings[i].Active) continue;
                ref ShellCasing c = ref casings[i];
                float age = clock - c.Born;
                if (age >= c.Life) { c.Active = false; continue; }
                if (!paused && dt > 0f)
                {
                    if (c.Bounces <= 2)
                    {
                        c.Velocity.y -= 9.81f * dt;
                        c.Position += c.Velocity * dt;
                        float floor = terrain.SurfaceHeight(c.Position) + .018f * c.Scale;
                        if (c.Position.y <= floor)
                        {
                            c.Position.y = floor;
                            c.Bounces++;
                            if (c.Bounces <= 2)
                            {
                                c.Velocity.y = -c.Velocity.y * .34f;
                                c.Velocity.x *= .54f;
                                c.Velocity.z *= .54f;
                                c.Spin *= .45f;
                            }
                            else
                            {
                                c.Velocity = Vector3.zero;
                                c.Spin = Vector3.zero;
                                Vector3 e = c.Rotation.eulerAngles;
                                c.Rotation = Quaternion.Euler(0f, e.y, 0f);
                            }
                        }
                        if (c.Spin.sqrMagnitude > .01f)
                            // Normalized: repeated products drift below unit length and TRS asserts (heavytank test 2026-12-18).
                            c.Rotation = Quaternion.Normalize(Quaternion.Euler(c.Spin * (dt * Mathf.Rad2Deg)) * c.Rotation);
                    }
                }
                float fade = Mathf.Clamp01((c.Life - age) / .25f);
                casingMatrices[drawCount++] = Matrix4x4.TRS(c.Position, c.Rotation, Vector3.one * (c.Scale * fade));
            }
            if (drawCount > 0)
                Graphics.DrawMeshInstanced(casingMesh, 0, casingMaterial, casingMatrices, drawCount,
                    null, ShadowCastingMode.Off, false);
        }

        private void IlluminateBazooka(Vector3 position, float peak, float range, float lifetime, Color color)
        {
            LaunchLight flash = lights.Find(light => !light.Source.enabled);
            if (flash == null && lights.Count < MaxLaunchLights)
            {
                var lamp = new GameObject("Combat point light").AddComponent<Light>();
                lamp.transform.SetParent(transform, false);
                lamp.type = LightType.Point;
                lamp.shadows = LightShadows.None;
                flash = new LaunchLight { Source = lamp };
                lights.Add(flash);
            }
            if (flash == null)
            {
                flash = lights[0];
                foreach (var light in lights)
                    if (light.Source.intensity < flash.Source.intensity) flash = light;
            }
            flash.Born = ImpactStart;
            flash.Ground = false;
            flash.TerrainGlow = true;   // feeds directly into GroundFlash.hlsl to illuminate the terrain surface!
            flash.Lifetime = lifetime;
            flash.Peak = peak;
            flash.Source.color = color;
            flash.Source.transform.position = position;
            flash.Source.range = range;
            flash.Source.intensity = peak;
            flash.Source.enabled = true;
        }

        private void SpawnBazookaFx(Vector3 point, Vector3 forward, float scale)
        {
            testBazookaShots++;
            BazookaFx fx = bazookaEffects.Find(v => !v.Active);
            if (fx == null && bazookaEffects.Count < MaxBazookaFx)
            {
                MeshRenderer MakeQuad(string label)
                {
                    var go = new GameObject(label);
                    go.transform.SetParent(transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = quad;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.enabled = false;
                    return mr;
                }
                fx = new BazookaFx { ApiQuad = MakeQuad("Bazooka blast"), AsapQuad = MakeQuad("Bazooka smoke") };
                bazookaEffects.Add(fx);
            }
            if (fx == null)
            {
                fx = bazookaEffects[0];
                foreach (var item in bazookaEffects)
                    if (item.Born < fx.Born) fx = item;
            }
            fx.Forward = forward;
            fx.Right = Vector3.Cross(Vector3.up, forward);
            fx.Origin = point;
            fx.Born = ImpactStart;
            fx.Scale = scale;
            fx.Active = true;
        }

        private void UpdateBazookaFx(Camera camera)
        {
            if (bazookaEffects.Count == 0 || bazookaData == null) return;
            Transform view = camera.transform;
            Vector3 toCamera = -view.forward;
            int apiTiles = bazookaData.apiCols * bazookaData.apiRows;
            int asapTiles = bazookaData.asapCols * bazookaData.asapRows;
            foreach (var fx in bazookaEffects)
            {
                if (!fx.Active) continue;
                float time = clock - fx.Born;
                float azimuth = Mathf.Atan2(Vector3.Dot(toCamera, fx.Right), -Vector3.Dot(toCamera, fx.Forward))
                    * Mathf.Rad2Deg;
                float side = azimuth < 0f ? -1f : 1f;
                int index = Mathf.Clamp(Mathf.RoundToInt(Mathf.Abs(azimuth) / bazookaData.step), 0, bazookaApiPages.Length - 1);

                bool alive = false;
                float apiAge = time / bazookaData.apiLife;
                fx.ApiQuad.enabled = apiAge >= 0f && apiAge < 1f && bazookaApiPages[index].mainTexture != null;
                if (fx.ApiQuad.enabled)
                {
                    alive = true;
                    PositionRifleQuad(fx.ApiQuad, camera, fx.Origin, bazookaData.api[index], side, fx.Scale, .55f);
                    fx.ApiQuad.sharedMaterial = bazookaApiPages[index];
                    rifleTileValues.SetColor("_Color", Color.white);
                    rifleTileValues.SetFloat("_Glow", BazookaFlameGlow);
                    rifleTileValues.SetFloat("_Tile", apiAge * (apiTiles - 1));
                    fx.ApiQuad.SetPropertyBlock(rifleTileValues);
                }

                float asapAge = time / bazookaData.asapLife;
                fx.AsapQuad.enabled = asapAge >= 0f && asapAge < 1f && bazookaAsapPages[index].mainTexture != null;
                if (fx.AsapQuad.enabled)
                {
                    alive = true;
                    PositionRifleQuad(fx.AsapQuad, camera, fx.Origin, bazookaData.asap[index], side, fx.Scale, .38f);
                    fx.AsapQuad.sharedMaterial = bazookaAsapPages[index];
                    rifleTileValues.SetColor("_Color", new Color(1f, 1f, 1f, .86f));
                    rifleTileValues.SetFloat("_Glow", 1f);
                    rifleTileValues.SetFloat("_Tile", asapAge * (asapTiles - 1));
                    fx.AsapQuad.SetPropertyBlock(rifleTileValues);
                }

                fx.Active = alive;
                if (!alive) { fx.ApiQuad.enabled = false; fx.AsapQuad.enabled = false; }
            }
        }

        private void SpawnPodRocketFx(Vector3 point, Vector3 forward, float scale)
        {
            testPodRocketShots++;
            PodRocketFx fx = podRocketEffects.Find(v => !v.Active);
            if (fx == null && podRocketEffects.Count < MaxPodRocketFx)
            {
                MeshRenderer MakeQuad(string label)
                {
                    var go = new GameObject(label);
                    go.transform.SetParent(transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = quad;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.enabled = false;
                    return mr;
                }
                fx = new PodRocketFx { ApiQuad = MakeQuad("Pod rocket ignition"), AsapQuad = MakeQuad("Pod rocket smoke") };
                podRocketEffects.Add(fx);
            }
            if (fx == null)
            {
                fx = podRocketEffects[0];
                foreach (var item in podRocketEffects)
                    if (item.Born < fx.Born) fx = item;
            }
            fx.Forward = forward;
            fx.Right = Vector3.Cross(Vector3.up, forward);
            fx.Origin = point;
            fx.Born = ImpactStart;
            fx.Scale = scale;
            fx.Active = true;
        }

        private void UpdatePodRocketFx(Camera camera)
        {
            if (podRocketEffects.Count == 0 || podRocketData == null) return;
            Transform view = camera.transform;
            Vector3 toCamera = -view.forward;
            int apiTiles = podRocketData.apiCols * podRocketData.apiRows;
            int asapTiles = podRocketData.asapCols * podRocketData.asapRows;
            foreach (var fx in podRocketEffects)
            {
                if (!fx.Active) continue;
                float time = clock - fx.Born;
                float azimuth = Mathf.Atan2(Vector3.Dot(toCamera, fx.Right), -Vector3.Dot(toCamera, fx.Forward))
                    * Mathf.Rad2Deg;
                float side = azimuth < 0f ? -1f : 1f;
                int index = Mathf.Clamp(Mathf.RoundToInt(Mathf.Abs(azimuth) / podRocketData.step), 0, podRocketApiPages.Length - 1);

                bool alive = false;
                float apiAge = time / podRocketData.apiLife;
                fx.ApiQuad.enabled = apiAge >= 0f && apiAge < 1f && podRocketApiPages[index].mainTexture != null;
                if (fx.ApiQuad.enabled)
                {
                    alive = true;
                    PositionRifleQuad(fx.ApiQuad, camera, fx.Origin, podRocketData.api[index], side, fx.Scale, .55f);
                    fx.ApiQuad.sharedMaterial = podRocketApiPages[index];
                    rifleTileValues.SetColor("_Color", Color.white);
                    rifleTileValues.SetFloat("_Glow", PodRocketFlameGlow);
                    rifleTileValues.SetFloat("_Tile", apiAge * (apiTiles - 1));
                    fx.ApiQuad.SetPropertyBlock(rifleTileValues);
                }

                float asapAge = time / podRocketData.asapLife;
                fx.AsapQuad.enabled = asapAge >= 0f && asapAge < 1f && podRocketAsapPages[index].mainTexture != null;
                if (fx.AsapQuad.enabled)
                {
                    alive = true;
                    PositionRifleQuad(fx.AsapQuad, camera, fx.Origin, podRocketData.asap[index], side, fx.Scale, .38f);
                    fx.AsapQuad.sharedMaterial = podRocketAsapPages[index];
                    rifleTileValues.SetColor("_Color", new Color(1f, 1f, 1f, .85f));
                    rifleTileValues.SetFloat("_Glow", 1f);
                    rifleTileValues.SetFloat("_Tile", asapAge * (asapTiles - 1));
                    fx.AsapQuad.SetPropertyBlock(rifleTileValues);
                }

                fx.Active = alive;
                if (!alive) { fx.ApiQuad.enabled = false; fx.AsapQuad.enabled = false; }
            }
        }

        private void SpawnArtF2Fx(Vector3 point, Vector3 forward, float scale)
        {
            testArtF2Shots++;
            PodRocketFx fx = artF2Effects.Find(v => !v.Active);
            if (fx == null && artF2Effects.Count < MaxArtF2Fx)
            {
                MeshRenderer MakeQuad(string label)
                {
                    var go = new GameObject(label);
                    go.transform.SetParent(transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = quad;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.enabled = false;
                    return mr;
                }
                fx = new PodRocketFx { ApiQuad = MakeQuad("ArtF2 rocket blast"), AsapQuad = MakeQuad("ArtF2 rocket dust") };
                artF2Effects.Add(fx);
            }
            if (fx == null)
            {
                fx = artF2Effects[0];
                foreach (var item in artF2Effects)
                    if (item.Born < fx.Born) fx = item;
            }
            fx.Forward = forward;
            fx.Right = Vector3.Cross(Vector3.up, forward);
            fx.Origin = point;
            fx.Born = ImpactStart;
            fx.Scale = scale;
            fx.Active = true;
        }

        private void UpdateArtF2Fx(Camera camera)
        {
            if (artF2Effects.Count == 0 || artF2Data == null) return;
            Transform view = camera.transform;
            Vector3 toCamera = -view.forward;
            int apiTiles = artF2Data.apiCols * artF2Data.apiRows;
            int asapTiles = artF2Data.asapCols * artF2Data.asapRows;
            foreach (var fx in artF2Effects)
            {
                if (!fx.Active) continue;
                float time = clock - fx.Born;
                float azimuth = Mathf.Atan2(Vector3.Dot(toCamera, fx.Right), -Vector3.Dot(toCamera, fx.Forward))
                    * Mathf.Rad2Deg;
                float side = azimuth < 0f ? -1f : 1f;
                int index = Mathf.Clamp(Mathf.RoundToInt(Mathf.Abs(azimuth) / artF2Data.step), 0, artF2ApiPages.Length - 1);

                bool alive = false;
                float apiAge = time / artF2Data.apiLife;
                fx.ApiQuad.enabled = apiAge >= 0f && apiAge < 1f && artF2ApiPages[index].mainTexture != null;
                if (fx.ApiQuad.enabled)
                {
                    alive = true;
                    PositionRifleQuad(fx.ApiQuad, camera, fx.Origin, artF2Data.api[index], side, fx.Scale, .62f);
                    fx.ApiQuad.sharedMaterial = artF2ApiPages[index];
                    rifleTileValues.SetColor("_Color", Color.white);
                    rifleTileValues.SetFloat("_Glow", ArtF2FlameGlow);
                    rifleTileValues.SetFloat("_Tile", apiAge * (apiTiles - 1));
                    fx.ApiQuad.SetPropertyBlock(rifleTileValues);
                }

                float asapAge = time / artF2Data.asapLife;
                fx.AsapQuad.enabled = asapAge >= 0f && asapAge < 1f && artF2AsapPages[index].mainTexture != null;
                if (fx.AsapQuad.enabled)
                {
                    alive = true;
                    PositionRifleQuad(fx.AsapQuad, camera, fx.Origin, artF2Data.asap[index], side, fx.Scale, .44f);
                    fx.AsapQuad.sharedMaterial = artF2AsapPages[index];
                    rifleTileValues.SetColor("_Color", new Color(1f, 1f, 1f, .86f));
                    rifleTileValues.SetFloat("_Glow", 1f);
                    rifleTileValues.SetFloat("_Tile", asapAge * (asapTiles - 1));
                    fx.AsapQuad.SetPropertyBlock(rifleTileValues);
                }

                fx.Active = alive;
                if (!alive) { fx.ApiQuad.enabled = false; fx.AsapQuad.enabled = false; }
            }
        }

        private void SpawnCannonFx(int tierIdx, Vector3 point, Vector3 forward, float scale, float smoke)
        {
            testCannonShots[tierIdx]++;
            CannonFx fx = cannonEffects.Find(v => !v.Active);
            if (fx == null && cannonEffects.Count < MaxCannonFx)
            {
                MeshRenderer MakeQuad(string label)
                {
                    var go = new GameObject(label);
                    go.transform.SetParent(transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = quad;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.enabled = false;
                    return mr;
                }
                fx = new CannonFx { ApiQuad = MakeQuad("Cannon muzzle flash"), AsapQuad = MakeQuad("Cannon gunsmoke") };
                cannonEffects.Add(fx);
            }
            if (fx == null)
            {
                fx = cannonEffects[0];
                foreach (var item in cannonEffects)
                    if (item.Born < fx.Born) fx = item;
            }
            fx.Tier = tierIdx;
            fx.Forward = forward;
            fx.Right = Vector3.Cross(Vector3.up, forward);
            fx.Origin = point;
            fx.Born = ImpactStart;
            fx.Scale = scale;
            fx.SmokeAlpha = Mathf.Clamp(CannonSmokeAlphas[tierIdx] * (.55f + .45f * smoke), .45f, .92f);
            fx.Active = true;
        }

        private void UpdateCannonFx(Camera camera)
        {
            if (cannonEffects.Count == 0 || cannonData == null || cannonData.tiers == null) return;
            Transform view = camera.transform;
            Vector3 toCamera = -view.forward;
            int apiTiles = cannonData.apiCols * cannonData.apiRows;
            int asapTiles = cannonData.asapCols * cannonData.asapRows;
            foreach (var fx in cannonEffects)
            {
                if (!fx.Active) continue;
                var td = cannonData.tiers[fx.Tier];
                var apiPages = cannonApiPages[fx.Tier];
                var asapPages = cannonAsapPages[fx.Tier];
                float time = clock - fx.Born;
                float azimuth = Mathf.Atan2(Vector3.Dot(toCamera, fx.Right), -Vector3.Dot(toCamera, fx.Forward))
                    * Mathf.Rad2Deg;
                float side = azimuth < 0f ? -1f : 1f;
                int index = Mathf.Clamp(Mathf.RoundToInt(Mathf.Abs(azimuth) / cannonData.step), 0, apiPages.Length - 1);

                float maxHalf = Mathf.Max(td.api[index].halfSize, td.asap[index].halfSize) * fx.Scale;
                float totalAsapBias = maxHalf * .52f + .38f + fx.Tier * .12f;
                float totalApiBias = totalAsapBias + .45f;

                bool alive = false;
                float apiAge = time / td.apiLife;
                fx.ApiQuad.enabled = apiAge >= 0f && apiAge < 1f && apiPages[index].mainTexture != null;
                if (fx.ApiQuad.enabled)
                {
                    alive = true;
                    float apiExtra = totalApiBias - td.api[index].halfSize * fx.Scale * .55f;
                    PositionRifleQuad(fx.ApiQuad, camera, fx.Origin, td.api[index], side, fx.Scale, apiExtra);
                    fx.ApiQuad.sharedMaterial = apiPages[index];
                    rifleTileValues.SetColor("_Color", Color.white);
                    rifleTileValues.SetFloat("_Glow", CannonFlameGlows[fx.Tier]);
                    rifleTileValues.SetFloat("_Tile", apiAge * (apiTiles - 1));
                    fx.ApiQuad.SetPropertyBlock(rifleTileValues);
                }

                float asapAge = time / td.asapLife;
                fx.AsapQuad.enabled = asapAge >= 0f && asapAge < 1f && asapPages[index].mainTexture != null;
                if (fx.AsapQuad.enabled)
                {
                    alive = true;
                    float asapExtra = totalAsapBias - td.asap[index].halfSize * fx.Scale * .55f;
                    PositionRifleQuad(fx.AsapQuad, camera, fx.Origin, td.asap[index], side, fx.Scale, asapExtra);
                    fx.AsapQuad.sharedMaterial = asapPages[index];
                    rifleTileValues.SetColor("_Color", new Color(1f, 1f, 1f, fx.SmokeAlpha));
                    rifleTileValues.SetFloat("_TintRgb", 0f);
                    rifleTileValues.SetFloat("_Glow", 1.48f);
                    rifleTileValues.SetFloat("_Tile", asapAge * (asapTiles - 1));
                    fx.AsapQuad.SetPropertyBlock(rifleTileValues);
                }

                fx.Active = alive;
                if (!alive) { fx.ApiQuad.enabled = false; fx.AsapQuad.enabled = false; }
            }
        }

        // Moving golden-orange motor light under flying 3D bazooka, pod, and F2 artillery rockets (units + terrain!).
        private void UpdateBazookaRocketLights(ref int flashCount)
        {
            int used = 0;
            for (int i = 0; i < traceCount && used < MaxRocketFlightLights; i++)
            {
                var tr = traces[i];
                bool isBaz = tr.Style == 6 && tr.BazookaRenderer != null && tr.BazookaRenderer.enabled;
                bool isPod = tr.Style == 7 && tr.PodMissileRenderer != null && tr.PodMissileRenderer.enabled;
                bool isArtF2 = tr.Style == 8 && tr.ArtF2RocketRenderer != null && tr.ArtF2RocketRenderer.enabled;
                bool isF2T2 = tr.Style == 9 && tr.F2T2RocketRenderer != null && tr.F2T2RocketRenderer.enabled;
                if (!isBaz && !isPod && !isArtF2 && !isF2T2) continue;
                while (bazookaFlightLights.Count <= used)
                {
                    var lamp = new GameObject("Rocket flight light").AddComponent<Light>();
                    lamp.transform.SetParent(transform, false);
                    lamp.type = LightType.Point;
                    lamp.shadows = LightShadows.None;
                    lamp.color = new Color(1f, .60f, .14f);
                    lamp.range = 8.0f;
                    lamp.enabled = false;
                    bazookaFlightLights.Add(lamp);
                }
                float mul = isPod && tr.MeshScale > .1f ? tr.MeshScale : 1f;
                Vector3 tailPos = isBaz
                    ? tr.BazookaTransform.position - tr.Direction * .55f
                    : isArtF2
                        ? tr.ArtF2RocketTransform.position - tr.Direction * .75f
                        : isF2T2
                            ? tr.F2T2RocketTransform.position - tr.Direction * 1.45f
                            : tr.PodMissileTransform.position - tr.Direction * (.65f * mul);
                float flick = .90f + .12f * Mathf.Sin(clock * 46f + used * 2.1f);
                float power = (isF2T2 ? 26f : isArtF2 ? 23f : isPod ? 21f : 18f) * flick;
                var light = bazookaFlightLights[used++];
                light.range = isF2T2 ? 10.5f : isArtF2 ? 8.8f : isPod ? 8.4f : 7.8f;
                light.transform.position = tailPos;
                light.intensity = power;
                light.enabled = true;
                if (flashCount < MaxLaunchLights)
                {
                    flashPositions[flashCount] = new Vector4(tailPos.x, tailPos.y, tailPos.z, 1f / (light.range * light.range));
                    flashPowers[flashCount++] = power;
                }
            }
            for (int j = used; j < bazookaFlightLights.Count; j++) bazookaFlightLights[j].enabled = false;
        }

        internal bool SurfaceImpact(int projectileId, Vector3 point, Vector3 normal, Vector3 incomingHint,
            float scaleHint, bool isBuilding, int seed, ImpactClass fallback, Dictionary<string, Transform> scout = null)
        {
            bool ready = impactData?.classes != null && impactData.classes.Length >= 4;
            if (!ready && scout == null) return false;
            Flight flight = default;
            bool hasFlight = projectileId >= 0 && flights.TryGetValue(projectileId, out flight);
            ImpactClass kind = fallback;
            if (hasFlight)
            {
                kind = flight.Style switch
                {
                    1 => ImpactClass.Senapan,
                    2 => ImpactClass.Artileri,
                    3 or 4 or 5 or 6 or 7 or 8 or 9 => ImpactClass.Roket,
                    _ => ImpactClass.Meriam,
                };
            }
            Vector3 surfNorm = normal.sqrMagnitude > .001f ? normal.normalized : Vector3.up;
            Vector3 incoming = hasFlight && flight.Incoming.sqrMagnitude > .001f
                ? flight.Incoming
                : incomingHint.sqrMagnitude > .001f
                    ? incomingHint.normalized
                    : -surfNorm;
            if (Vector3.Dot(incoming, surfNorm) > 0f) surfNorm = -surfNorm;
            Vector3 reflection = Vector3.Reflect(incoming, surfNorm);
            Vector3 blastDir = (surfNorm * .65f + Vector3.up * .35f).normalized;
            Vector3 sparkDir = (reflection * .55f + surfNorm * .45f).normalized;

            var r = new Random(seed);
            float jitter = Range(r, .92f, 1.08f);
            float scale = kind switch
            {
                ImpactClass.Senapan => Mathf.Clamp(scaleHint > .1f ? scaleHint * 1.45f : .65f, .56f, .82f),
                ImpactClass.Meriam => Mathf.Clamp(scaleHint > .1f ? scaleHint : 1f, .78f, 1.38f),
                ImpactClass.Roket => hasFlight
                    ? flight.Style switch
                    {
                        5 => 1.18f,
                        9 => 1.22f,
                        8 => .96f,
                        7 => flight.Scale > 1f ? 1.08f : .92f,
                        6 => .94f,
                        4 => .88f,
                        _ => 1.02f,
                    }
                    : Mathf.Clamp(scaleHint > .1f ? scaleHint : 1f, .85f, 1.25f),
                _ => Mathf.Clamp(scaleHint > .1f ? Mathf.Sqrt(scaleHint) : 1f, .90f, 1.25f),
            };
            scale *= jitter;

            int kindIdx = (int)kind;
            testImpactCounts[kindIdx]++;
            if (isBuilding) testImpactBuildingHits++; else testImpactUnitHits++;

            if (scout != null && !isBuilding)
            {
                ScoutHit(scout, ref point, incoming, surfNorm, scale, r);
                if (ready && kind is ImpactClass.Roket or ImpactClass.Artileri)
                    SpawnImpactFx(kindIdx, point, scale, false, (seed & 1) == 0 ? 1f : -1f);
                return true;
            }
            SpawnImpactFx(kindIdx, point, scale, isBuilding, (seed & 1) == 0 ? 1f : -1f);
            Color debrisMain = isBuilding ? ConcreteDebris : Steel;

            switch (kind)
            {
                case ImpactClass.Senapan:
                    IlluminateBazooka(point + surfNorm * .42f, 20f * scale, 6.2f * scale, .10f, new Color(1f, .74f, .24f));
                    Spray(sparks, r, point + surfNorm * .06f, 26, 5.2f, 13.5f,
                        .015f, .032f, .08f, .26f, Hot, sparkDir, -.22f, 1.45f, 5.4f);
                    Spray(debris, r, point + surfNorm * .08f, 6, 2.0f, 5.4f,
                        .022f, .048f, .16f, .44f, debrisMain, blastDir, -.10f, .9f);
                    break;

                case ImpactClass.Meriam:
                    IlluminateBazooka(point + surfNorm * .95f, 48f * scale, 10.8f * scale, .22f, new Color(1f, .54f, .10f));
                    Spray(sparks, r, point + surfNorm * .12f, 46, 4.8f * scale, 14.5f * scale,
                        .022f * scale, .048f * scale, .14f, .48f, Hot, sparkDir, -.30f, 1.2f, 5.0f);
                    Spray(debris, r, point + surfNorm * .18f, 16, 3.2f * scale, 9.5f * scale,
                        .045f * scale, .12f * scale, .28f, .78f, debrisMain, blastDir, -.15f, .8f);
                    if (isBuilding)
                        Spray(debris, r, point + surfNorm * .16f, 7, 2.5f * scale, 7.5f * scale,
                            .04f * scale, .10f * scale, .26f, .72f, Steel, blastDir, -.15f, .8f);
                    break;

                case ImpactClass.Roket:
                    IlluminateBazooka(point + surfNorm * 1.15f + Vector3.up * .45f, 66f * scale, 14.0f * scale, .28f,
                        new Color(1f, .48f, .08f));
                    Spray(sparks, r, point + surfNorm * .16f, 64, 5.5f * scale, 17.5f * scale,
                        .024f * scale, .054f * scale, .18f, .62f, Hot, blastDir, -.35f, 1.0f, 5.2f);
                    Spray(debris, r, point + surfNorm * .22f, 22, 4.2f * scale, 12.8f * scale,
                        .055f * scale, .16f * scale, .35f, .96f, debrisMain, blastDir, -.20f, .75f);
                    if (isBuilding)
                        Spray(debris, r, point + surfNorm * .20f, 10, 3.2f * scale, 9.8f * scale,
                            .05f * scale, .13f * scale, .32f, .88f, Steel, blastDir, -.20f, .75f);
                    break;

                case ImpactClass.Artileri:
                    IlluminateBazooka(point + Vector3.up * 1.85f, 96f * scale, 19.5f * scale, .42f,
                        new Color(1f, .45f, .06f));
                    Spray(sparks, r, point + surfNorm * .22f, 96, 6.8f * scale, 22.0f * scale,
                        .028f * scale, .064f * scale, .24f, .86f, Hot, Vector3.up, -.25f, .75f, 5.4f);
                    Spray(debris, r, point + surfNorm * .26f, 34, 5.5f * scale, 16.5f * scale,
                        .08f * scale, .24f * scale, .45f, 1.25f, debrisMain, Vector3.up, -.15f, .65f);
                    if (isBuilding)
                        Spray(debris, r, point + surfNorm * .24f, 16, 4.5f * scale, 13.5f * scale,
                            .07f * scale, .19f * scale, .42f, 1.15f, Steel, Vector3.up, -.15f, .65f);
                    EmitArtilleryGroundWave(point, scale, r);
                    break;
            }
            return true;
        }

        private void SpawnImpactFx(int kind, Vector3 point, float scale, bool isBuilding, float side)
        {
            ImpactFx fx = impactEffects.Find(v => !v.Active);
            if (fx == null && impactEffects.Count < MaxImpactFx)
            {
                MeshRenderer MakeQuad(string label)
                {
                    var go = new GameObject(label);
                    go.transform.SetParent(transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = quad;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.enabled = false;
                    return mr;
                }
                fx = new ImpactFx { ApiQuad = MakeQuad("Impact fire"), AsapQuad = MakeQuad("Impact smoke") };
                impactEffects.Add(fx);
            }
            if (fx == null)
            {
                fx = impactEffects[0];
                foreach (var item in impactEffects)
                    if (item.Born < fx.Born) fx = item;
            }
            fx.Origin = point;
            fx.Born = ImpactStart;
            fx.Scale = scale;
            fx.Side = side;
            fx.Kind = kind;
            fx.Building = isBuilding;
            fx.Active = true;
        }

        // Terrain-hugging continuous earthen dust shockwave around a unit or building struck by heavy artillery.
        private void EmitArtilleryGroundWave(Vector3 point, float scale, Random r)
        {
            const int count = 16;
            float baseAngle = Range(r, 0f, Mathf.PI * 2f);
            for (int i = 0; i < count; i++)
            {
                float a = baseAngle + i * (Mathf.PI * 2f / count) + Range(r, -.12f, .12f);
                var outward = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Vector3 at = point + outward * (Range(r, 1.4f, 2.4f) * scale);
                at.y = terrain.SurfaceHeight(at) + .45f * scale;
                Vector3 vel = outward * (Range(r, 2.4f, 4.2f) * scale) + Vector3.up * (Range(r, .45f, 1.15f) * scale) + Wind * .35f;
                Emit(cloud, at, vel, Range(r, 1.85f, 2.75f) * scale, Range(r, 1.35f, 2.25f), WithAlpha(GroundDust, .58f));
            }
        }

        private void UpdateImpactFx(Camera camera)
        {
            if (impactEffects.Count == 0 || impactData == null) return;
            foreach (var fx in impactEffects)
            {
                if (!fx.Active) continue;
                var cls = impactData.classes[fx.Kind];
                float time = clock - fx.Born;
                bool alive = false;

                // Guarantee Api (blazing fire) ALWAYS sorts cleanly in front of Asap (smoke) AND ahead of target hull/wall!
                LaunchPlace asapPlace = fx.Building ? cls.asapBgn : cls.asap;
                float baseHalf = Mathf.Max(cls.api.halfSize, asapPlace.halfSize) * fx.Scale;
                float totalAsapBias = baseHalf * .72f + (fx.Kind == 0 ? .35f : .80f);
                float totalApiBias = totalAsapBias + .55f;

                // 1) Blazing soot-rimmed volumetric fireball (or sharp golden glint for senapan)
                int apiTiles = cls.apiCols * cls.apiRows;
                float apiAge = time / cls.apiLife;
                Material apiMat = impactApi[fx.Kind];
                fx.ApiQuad.enabled = apiAge >= 0f && apiAge < 1f && apiMat != null && apiMat.mainTexture != null;
                if (fx.ApiQuad.enabled)
                {
                    alive = true;
                    float apiExtra = totalApiBias - cls.api.halfSize * fx.Scale * .55f;
                    PositionRifleQuad(fx.ApiQuad, camera, fx.Origin, cls.api, fx.Side, fx.Scale, apiExtra);
                    fx.ApiQuad.sharedMaterial = apiMat;
                    rifleTileValues.SetColor("_Color", Color.white);
                    rifleTileValues.SetFloat("_Glow", ImpactGlows[fx.Kind]);
                    rifleTileValues.SetFloat("_Tile", apiAge * (apiTiles - 1));
                    fx.ApiQuad.SetPropertyBlock(rifleTileValues);
                }

                // 2) Rising dark steel-armor smoke (unit) or warm concrete-masonry dust smoke (building)
                int asapTiles = cls.asapCols * cls.asapRows;
                float asapAge = time / cls.asapLife;
                Material asapMat = fx.Building ? impactAsapBgn[fx.Kind] : impactAsap[fx.Kind];
                fx.AsapQuad.enabled = asapAge >= 0f && asapAge < 1f && asapMat != null && asapMat.mainTexture != null;
                if (fx.AsapQuad.enabled)
                {
                    alive = true;
                    float asapExtra = totalAsapBias - asapPlace.halfSize * fx.Scale * .55f;
                    PositionRifleQuad(fx.AsapQuad, camera, fx.Origin, asapPlace, fx.Side, fx.Scale, asapExtra);
                    fx.AsapQuad.sharedMaterial = asapMat;
                    rifleTileValues.SetColor("_Color", new Color(1f, 1f, 1f, ImpactSmokeAlphas[fx.Kind]));
                    rifleTileValues.SetFloat("_Glow", 1f);
                    rifleTileValues.SetFloat("_Tile", asapAge * (asapTiles - 1));
                    fx.AsapQuad.SetPropertyBlock(rifleTileValues);
                }

                fx.Active = alive;
                if (!alive) { fx.ApiQuad.enabled = false; fx.AsapQuad.enabled = false; }
            }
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
            bool small = flight.Style is 4 or 8 || (flight.Style == 7 && flight.Scale < 1f);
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
            burst.Scout = material == scoutBlast;
            burst.Born = groundAnchored || burst.Scout ? ImpactStart : clock;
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

        private static readonly Unity.Profiling.ProfilerMarker MarkLate = new("RTS.CombatFx");

        private void LateUpdate()
        {
            if (terrain == null) return;
            using var marker = MarkLate.Auto();
            float dt = paused ? 0f : Mathf.Min(.1f, Time.unscaledDeltaTime);
            clock += dt;
            int count = 0;
            foreach (var light in lights)
            {
                if (!light.Source.enabled) continue;
                float fade = 1 - Mathf.Clamp01((clock - light.Born) / light.Lifetime);
                light.Source.enabled = fade > 0;
                float power = light.Ground ? ImpactPower((clock - light.Born) * 30f) : fade * fade;
                light.Source.intensity = light.Peak * power;
                if ((!light.Ground && !light.TerrainGlow) || power <= 0 || count >= MaxLaunchLights) continue;
                Vector3 p = light.Source.transform.position;
                float radius = light.Source.range;
                flashPositions[count] = new Vector4(p.x, p.y, p.z, 1f / (radius * radius));
                flashPowers[count++] = light.Source.intensity;
            }
            UpdateLaunches(ref count);
            UpdateBazookaRocketLights(ref count);
            testLastGroundFlashes = count;
            Shader.SetGlobalFloat(FlashCount, count);
            if (count > 0)
            {
                Shader.SetGlobalVectorArray(FlashPositions, flashPositions);
                Shader.SetGlobalFloatArray(FlashPowers, flashPowers);
            }
            var camera = terrain.View;
            UpdateScoutFx(camera);
            UpdateRifleFx(camera);
            UpdateBazookaFx(camera);
            UpdatePodRocketFx(camera);
            UpdateArtF2Fx(camera);
            UpdateCannonFx(camera);
            UpdateImpactFx(camera);
            UpdateCasings(dt);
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
                float glow = burst.GroundAnchored ? 1f + 3f * ImpactPower(age * 30f) : 1f;
                if (burst.Scout)
                {
                    float frame = age * 24f;
                    tile = Mathf.Min(frame, 32f) + Mathf.Max(0f, frame - 32f) * .5f;
                    glow = 1f + 1.35f * Mathf.Clamp01(1f - age / .85f);
                }
                tileValues.SetFloat("_Glow", glow);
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
            if (burst.GroundAnchored || burst.Scout)
            {
                if (!camera.orthographic)
                {
                    // Bias along the contact pixel's viewing ray. Moving along camera forward
                    // shifts off-centre hits in perspective, even with the correct terrain height.
                    Vector3 ray = burst.Origin - view.position;
                    float depth = Vector3.Dot(view.forward, ray);
                    if (depth > camera.nearClipPlane * 2f)
                        perspectiveScale = 1f - Mathf.Min(burst.Scout ? .49f : .25f, burst.Bias / depth);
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
