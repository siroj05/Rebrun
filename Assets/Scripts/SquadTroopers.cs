using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Random = System.Random;

namespace Rts.Ui
{
    /// <summary>
    /// Recoil owns each member's position and health. Interpolate offsets with the unit centre.
    /// Older packages without offsets use local formation steering around a virtual leader.
    /// Clips come from the Blender demo (Resources/Faction2/Squads/&lt;model&gt;.json, model-space piece poses). Walk and
    /// run advance by the distance actually travelled divided by the clip's own speed, so planted feet never slide.
    /// Troopers die one by one as the unit loses health. A model without death clips explodes instead (Infantry Squad F2,
    /// user 2026-12-25: "kalau mati meledak"): its own pieces fly apart, still as one draw call.
    /// A model with a launcher (Bazooka F2: pieces peluncur, magasin, roket_1 to 4, clip "reload") shows the rockets it has
    /// left; Recoil counts them (REGUISI, Tools/recoil_regu.lua).
    /// Squads that serve one gun together (Machine Gun Team F2) are posed in WeaponCrew.cs instead.
    /// </summary>
    internal sealed partial class SquadTroopers : MonoBehaviour
    {
        private const float Predict = .45f, BlendTime = .22f, CorpseTime = 9f, SinkTime = 2.5f, SettleTime = .24f;

        [Serializable] private sealed class ClipPieceData { public string name; public float[] pos, fwd, up; }
        [Serializable] private sealed class ClipData
        {
            public string name; public int frames; public float fps, speed, stride; public bool loop;
            public ClipPieceData[] pieces;
        }
        [Serializable] private sealed class ClipFile { public ClipData[] clips; public string[] parents; }

        internal sealed class Clip
        {
            internal string Name;
            internal int Frames;
            internal float Fps, Speed;
            internal bool Loop;
            internal Vector3[][] Position;      // [piece][frame], model space
            internal Quaternion[][] Rotation;
            internal float Length => (Frames - 1) / Fps;
        }

        internal sealed class ClipSet
        {
            internal string[] Pieces;
            internal readonly Dictionary<string, Clip> Clips = new();
            // Joint tree ("parents" in the file, parents first; null in older files): the piece each one hangs on (-1 = the
            // root piece), its joint seen from there, and whether it hangs on the torso.
            internal int[] Parents;
            internal Vector3[] Joint;
            internal bool[] Upper;
            internal bool[] Slides;   // the piece also shifts on the one it hangs on: a launcher that kicks back, its magazine and rockets
        }

        // One trooper type's clips (Resources/Faction2/Squads/<model>.json).
        private sealed class Kit
        {
            internal string Key;
            internal ClipSet Set;
            internal Clip Idle, Walk, Run, Aim, Fire, WalkFire, Hit, DeathA, DeathB;
            internal Clip Carry;                   // optional second standing pose: at ease, the rifle hanging in one hand
            internal bool Explodes;                // no death clips
            internal Clip Reload;                  // launcher with a magazine: the hands swap it, fresh rockets slide forward
            internal int Launcher, Magazine;       // its pieces
            internal int[] Rockets;                // in the order they are fired; null = no such launcher
            internal Vector3[] Centre, Half;       // box of each piece's mesh, in the piece
            internal float Wide, Deep;             // room one body needs, across and along its heading; 0 = as Recoil spaces them
        }

        // One piece of an exploded trooper on its way (world space, position = centre of its box).
        private struct Shard
        {
            internal Vector3 Position, Velocity, Axis;
            internal Quaternion Rotation, Landed, Lying;
            internal float Spin, Settle;
            internal bool Resting, Gone;
        }

        private sealed class Trooper
        {
            internal Kit K;
            internal Transform Root, Muzzle;
            // Second gun (moncong_2, e.g. Anti-Swarm F1 with a machine gun in each hand): rounds take the two barrels in
            // turn, so both guns keep a stream going (user 2026-12-18: both fire continuously, no left-right volley).
            internal Transform Muzzle2;
            internal int Barrel;
            internal Transform[] Parts;
            internal Vector3 Slot, Position, Velocity, PreviousOffset, Offset;
            internal Vector3 Apart, ApartBefore;   // drawn this far from its place in Recoil (Loosen)
            internal Vector2 Drift, DriftGoal;
            internal float Yaw, NextDrift, FireYaw, FireUntil, HitUntil, DiedAt = -1f;
            internal float KickUntil;              // own round: one fire-clip kick (FireUntil is the squad's combat stance)
            internal float OwnFireUntil;           // own recent fire: keeps walk_fire active when firing on the move
            internal float RecoilYaw = float.NaN;  // facing from Tools/recoil_regu.lua (degrees); NaN until known
            internal int Shots, Kicks, Tracers;    // per status window: rounds from this barrel, kicks played, tracers drawn
            // Per status window while the squad moves: samples, too slow (<.5x squad speed), too fast (>1.6x), summed
            // speed change (m/s), samples inside a building. Measures how smooth the formation walks (user 2026-12-13).
            internal int MoveSamples, Stalls, Surges, Inside;
            internal float SpeedChange, LastSpeed = -1f, TurnSum, TurnMax, LastYaw = float.NaN;
            internal Vector3 LastVelocity;
            internal bool Running;                 // gait with hysteresis: run vs walk does not flicker at the threshold
            internal float RunningSince = -10f;
            internal bool Walking;                 // moving vs standing, also with hysteresis
            internal float WalkingSince = -10f;
            internal Clip Current, Previous;
            internal float Time, PreviousTime, BlendStart = -1f;
            internal bool Alive = true;
            internal bool Unposed;                 // out of view: the pieces still hold an older pose
            internal float BlendFor = BlendTime;
            internal bool Held;                    // a blend cut short: go on from the pose it had reached
            internal Quaternion[] HeldRotation;
            internal Vector3 HeldPosition;
            internal bool AtEase;                  // standing: Carry instead of Idle
            internal float NextStance;
            internal SkinnedMeshRenderer Skin;
            internal Dictionary<string, Transform> Body;   // pieces with a mesh, for sparks on the surface that was hit
            // Launcher with a magazine: one muzzle per tube and the nozzle at its rear, the rockets it has left, when the last one
            // left, and from Recoil: pointing at a target, and when the reload clip starts (clock, NaN = no reload).
            internal Transform[] Tubes;
            internal Transform Vent;
            internal int Loaded;
            internal float FiredAt = -10f, ReloadAt = float.NaN;
            internal bool Aims;
            internal Vector3[] HeldOffset;
            internal Shard[] Shards;               // exploded
            internal float BlastAt;
            internal bool Settled;
        }

        // Wedge for any squad size (metres, x right, z forward): rows of 1, 2, 3, ... troopers, the squad leader alone
        // in front, each row wider and further back; a last, unfinished row is centred. Losses come from the back
        // rows first, the leader last.
        private const float Spacing = 3.6f, RowDepth = 3.0f;   // wider since 2026-12-13 (was 2.6 x 2.1)

        // wide: formation scale per squad (customParams.regu_lebar; Elite F1 troopers are ~1.5x taller, user 2026-12-20).
        internal static Vector3[] Slots(int count, float wide = 1f)
        {
            var slots = new Vector3[Mathf.Max(1, count)];
            int index = 0;
            for (int row = 0; index < slots.Length; row++)
            {
                int inRow = Mathf.Min(row + 1, slots.Length - index);
                for (int k = 0; k < inRow; k++)
                    slots[index++] = new Vector3((k - (inRow - 1) * .5f) * Spacing * wide, 0f, -row * RowDepth * wide);
            }
            // Centre the shape on the unit.
            Vector3 mean = Vector3.zero;
            foreach (var slot in slots) mean += slot;
            mean /= slots.Length;
            for (int i = 0; i < slots.Length; i++) slots[i] -= new Vector3(0f, 0f, mean.z);
            return slots;
        }

        /// <summary>Ground area of the formation: centre (x, z) and size, for the click box and the ring.</summary>
        internal static Rect Footprint(int count, float wide = 1f)
        {
            var slots = Slots(count, wide);
            float minX = 0f, maxX = 0f, minZ = float.MaxValue, maxZ = float.MinValue;
            foreach (var slot in slots)
            {
                minX = Mathf.Min(minX, slot.x); maxX = Mathf.Max(maxX, slot.x);
                minZ = Mathf.Min(minZ, slot.z); maxZ = Mathf.Max(maxZ, slot.z);
            }
            return Rect.MinMaxRect(minX - .8f, minZ - .8f, maxX + .8f, maxZ + .8f);
        }
        private static readonly Dictionary<string, ClipSet> Cache = new();

        private readonly List<Trooper> troopers = new();
        private Transform anchor;
        private bool hasOffsets;
        internal float Blend { get; set; } = 1f;

        internal void Offsets(string data)
        {
            var fields = data.Split(',');
            if (fields.Length != troopers.Count * 2) return;
            for (int i = 0; i < troopers.Count; i++)
            {
                var t = troopers[i];
                var offset = new Vector3(float.Parse(fields[2 * i], System.Globalization.CultureInfo.InvariantCulture),
                    0f, float.Parse(fields[2 * i + 1], System.Globalization.CultureInfo.InvariantCulture));
                t.PreviousOffset = hasOffsets ? t.Offset : offset;
                t.Offset = offset;
                if (!hasOffsets) t.Position = anchor.position + offset;
            }
            if (!hasOffsets) Log("using Recoil member positions");
            hasOffsets = true;
        }

        private Func<Vector3, float> surface;
        private Func<Vector3, bool> blocked;
        internal static string LastInside;   // building whose box the last "inside" sample touched (gait log)
        private Action<Vector3, int, bool> onTrooperKilled;   // ground point, seed, explodes
        private Vector3 lastAnchor, squadVelocity;
        private float heading, clock, lastHp = -1f;
        private string roster, facing, magazines;
        private int salvo, softened;
        private float lastShot = -10f, nextStatus, statusReal;
        private bool orphaned, started, wasHidden;
        private float orphanedAt;

        /// <summary>Recoil unit id, for the squad log (SquadLog).</summary>
        internal int UnitId { get; set; }

        private void Log(string text) => SquadLog.Write($"squad {UnitId} {text}");

        /// <summary>Nozzle at the rear of the launcher that fired last; null for a gun.</summary>
        internal Transform Vent { get; private set; }

        /// <summary>Set while the unit is still being built (the troopers appear when it is done).</summary>
        internal bool Hidden { get; set; }

        /// <summary>How far below the ground the squad still stands, on the lift of a factory in the ground (0 or less).</summary>
        internal float Sunk { get; set; }

        /// <summary>Test hook: every trooper's drawn position, NaN for the fallen.</summary>
        internal Vector3[] TestPositions() =>
            troopers.ConvertAll(t => t.Alive ? t.Position : new Vector3(float.NaN, 0f, float.NaN)).ToArray();

        private float bodySize = 1f;   // Elite troopers are 1.5x taller (customParams.regu_lebar)
        internal float BodySize => bodySize;

        /// <summary>Where the living troopers are drawn: for the rings under them and the badge over the squad.</summary>
        internal void Standing(List<Vector3> into)
        {
            into.Clear();
            foreach (var t in troopers) if (t.Alive && t.Root != null) into.Add(t.Root.position);
        }

        /// <summary>Rockets a trooper's launcher holds; 0 = he has none.</summary>
        internal int Tubes(int index) => index < troopers.Count ? troopers[index].K.Rockets?.Length ?? 0 : 0;

        /// <summary>Distance along the ray to the nearest living trooper it touches. Loose squads (2026-12-22) also stand
        /// outside the squad's click box and through one another.</summary>
        internal bool Raycast(Ray ray, out float distance)
        {
            distance = float.MaxValue;
            float radius = 1.1f * bodySize;
            foreach (var t in troopers)
            {
                if (!t.Alive || t.Root == null) continue;
                Vector3 to = t.Root.position + Vector3.up * bodySize - ray.origin;
                float along = Vector3.Dot(to, ray.direction);
                if (along > 0f && along < distance && (ray.direction * along - to).sqrMagnitude < radius * radius) distance = along;
            }
            return distance < float.MaxValue;
        }

        /// <summary>Test hook: a living trooper stands inside a building's box.</summary>
        internal bool AnyInside()
        {
            if (blocked == null) return false;
            foreach (var t in troopers) if (t.Alive && blocked(t.Position)) return true;
            return false;
        }
        private Random random;

        /// <summary>Squad model key (Resources/Faction2/Squads/&lt;key with dashes&gt;.json) or null if it has no clips.</summary>
        internal static bool HasClips(string key) => Resources.Load<TextAsset>(Path(key)) != null;

        private static string Path(string key) => "Faction2/Squads/" + key.Replace('_', '-');

        /// <summary>One model key and prefab per slot (mixed squads: user 2026-12-12). Slot order = formation order.</summary>
        internal bool Configure(string[] slotKeys, GameObject[] slotPrefabs, Transform unitModel, Func<Vector3, float> ground,
            Func<Vector3, bool> obstacle, Func<Material, Material> team, int seed, Action<Vector3, int, bool> killed = null,
            float wide = 1f)
        {
            int size = slotKeys.Length;
            bodySize = wide;
            var slots = Slots(size, wide);
            blocked = obstacle;
            onTrooperKilled = killed;
            anchor = unitModel;
            surface = ground;
            random = new Random(seed);
            var kits = new Dictionary<string, Kit>();
            foreach (string key in slotKeys)
            {
                if (kits.ContainsKey(key)) continue;
                var set = Load(key);
                if (set == null) { Log($"configure FAILED: no clips for {key}"); return false; }
                Clip Get(string name) => set.Clips.TryGetValue(name, out var clip) ? clip : null;
                var kit = new Kit
                {
                    Key = key, Set = set, Idle = Get("idle"), Walk = Get("walk"), Run = Get("run"), Aim = Get("aim"),
                    Fire = Get("fire"), Hit = Get("hit"), DeathA = Get("death_a"), Carry = Get("carry"), Reload = Get("reload"),
                    Launcher = Array.IndexOf(set.Pieces, "peluncur"), Magazine = Array.IndexOf(set.Pieces, "magasin")
                };
                if (kit.Reload != null && kit.Launcher >= 0 && kit.Magazine >= 0)
                {
                    int tubes = 0;
                    while (Array.IndexOf(set.Pieces, "roket_" + (tubes + 1)) >= 0) tubes++;
                    kit.Rockets = tubes == 0 ? null : new int[tubes];
                    for (int tube = 0; tube < tubes; tube++) kit.Rockets[tube] = Array.IndexOf(set.Pieces, "roket_" + (tube + 1));
                }
                kit.WalkFire = Get("walk_fire") ?? kit.Walk;
                kit.DeathB = Get("death_b") ?? kit.DeathA;
                if (kit.Idle == null || kit.Walk == null || kit.Run == null)
                {
                    Log($"configure FAILED: {key} lacks idle/walk/run");
                    return false;
                }
                kit.Explodes = kit.DeathA == null;
                if (kit.Explodes) Measure(kit, slotPrefabs[Array.IndexOf(slotKeys, key)].transform);
                if (set.Parents != null) (kit.Wide, kit.Deep) = Room(slotPrefabs[Array.IndexOf(slotKeys, key)]);
                if (kit.Wide > 2f) bodySize = Mathf.Max(bodySize, kit.Wide / 1.55f);   // ring and clicks of the Elite Squad F2: wide bodies, close ranks
                kits[key] = kit;
                Log($"kit {key}: clips=[{string.Join(" ", Array.ConvertAll(new[] { kit.Idle, kit.Walk, kit.Run, kit.Aim, kit.Fire, kit.WalkFire, kit.Hit, kit.DeathA, kit.DeathB }, c => c == null ? "-" : $"{c.Name}:{c.Length:0.00}s@{c.Speed:0.00}m/s"))}]");
            }
            heading = unitModel.eulerAngles.y;
            lastAnchor = unitModel.position;
            for (int i = 0; i < slots.Length; i++)
            {
                var kit = kits[slotKeys[i]];
                var body = Instantiate(slotPrefabs[i], transform);
                body.name = $"Trooper {i} ({kit.Key})";
                body.SetActive(true);
                var skin = Skin(body, slotPrefabs[i], team);
                if (skin == null)
                    foreach (var renderer in body.GetComponentsInChildren<MeshRenderer>())
                        renderer.sharedMaterials = Array.ConvertAll(renderer.sharedMaterials, m => team(m));
                var trooper = new Trooper
                {
                    K = kit, Root = body.transform, Slot = slots[i], Parts = new Transform[kit.Set.Pieces.Length],
                    Muzzle = body.transform.Find("moncong"), Muzzle2 = body.transform.Find("moncong_2"), Skin = skin,
                    Drift = Jitter(.22f), NextDrift = (float)random.NextDouble() * 3f
                };
                for (int part = 0; part < kit.Set.Pieces.Length; part++) trooper.Parts[part] = body.transform.Find(kit.Set.Pieces[part]);
                trooper.Position = SlotPoint(unitModel.position, heading, trooper);
                trooper.Yaw = heading;
                if (kit.Explodes)
                {
                    trooper.Body = new Dictionary<string, Transform>();
                    foreach (var part in trooper.Parts)
                        if (part != null && part.GetComponent<MeshFilter>() != null) trooper.Body[part.name] = part;
                }
                if (kit.Rockets != null)
                {
                    trooper.Tubes = new Transform[kit.Rockets.Length];
                    for (int tube = 0; tube < trooper.Tubes.Length; tube++) trooper.Tubes[tube] = body.transform.Find("moncong_" + (tube + 1));
                    (trooper.Muzzle2, trooper.Vent, trooper.Loaded) = (null, body.transform.Find("buang"), trooper.Tubes.Length);
                }
                if (kit.Carry != null)
                {
                    trooper.AtEase = random.Next(2) == 0;
                    trooper.NextStance = 3f + 9f * (float)random.NextDouble();
                }
                trooper.Current = trooper.AtEase ? kit.Carry : kit.Idle;
                trooper.Time = (float)random.NextDouble() * trooper.Current.Length;   // troopers never breathe in step
                troopers.Add(trooper);
            }
            Log($"configure size={size} slots=[{string.Join(" ", Enumerable(slots, slotKeys))}] muzzle={(troopers[0].Muzzle != null ? "yes" : "MISSING")}");
            return true;
        }

        // One trooper = ~20 rigid pieces, each its own MeshRenderer: ~40 draw calls with shadows, ~240 per squad
        // (2026-12-12, 6v6: 3,800 draw calls, 13.8 ms main thread, and tracers stuttered as squads were added).
        // The pieces are merged into one skinned mesh per prefab, each piece a bone weighted 1, so the clips still
        // move the same piece transforms and a trooper draws once per material.
        private sealed class Merged
        {
            internal Mesh Mesh;
            internal string[] Bones;     // piece paths under the trooper root ("" = the root)
            internal Material[] Materials;
            internal ShadowCastingMode Shadows;
        }

        private static readonly Dictionary<GameObject, Merged> MergedCache = new();

        private static string PathOf(Transform root, Transform t)
        {
            if (t == root) return "";
            var names = new List<string>();
            for (var c = t; c != root && c != null; c = c.parent) names.Add(c.name);
            names.Reverse();
            return string.Join("/", names);
        }

        private static Merged Merge(GameObject prefab)
        {
            if (MergedCache.TryGetValue(prefab, out var cached)) return cached;
            var stale = new List<GameObject>();
            foreach (var key in MergedCache.Keys) if (key == null) stale.Add(key);
            foreach (var key in stale) MergedCache.Remove(key);
            var root = prefab.transform;
            var renderers = prefab.GetComponentsInChildren<MeshRenderer>(true);
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uv0 = new List<Vector2>();
            var uv1 = new List<Vector2>();
            var colors = new List<Color>();
            var weights = new List<BoneWeight>();
            var bindposes = new List<Matrix4x4>();
            var bones = new List<string>();
            var groups = new Dictionary<Material, List<int>>();
            var order = new List<Material>();
            var shadows = ShadowCastingMode.On;
            bool anyUv1 = false, anyColor = false;
            foreach (var r in renderers)
            {
                var mesh = r.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null || !mesh.isReadable) return MergedCache[prefab] = null;
                anyUv1 |= mesh.uv2.Length > 0;
                anyColor |= mesh.colors.Length > 0;
            }
            foreach (var r in renderers)
            {
                var mesh = r.GetComponent<MeshFilter>().sharedMesh;
                int bone = bones.Count;
                bones.Add(PathOf(root, r.transform));
                bindposes.Add(r.transform.worldToLocalMatrix * root.localToWorldMatrix);
                var toRoot = root.worldToLocalMatrix * r.transform.localToWorldMatrix;
                int start = vertices.Count;
                var v = mesh.vertices;
                var n = mesh.normals;
                foreach (var x in v) vertices.Add(toRoot.MultiplyPoint3x4(x));
                for (int i = 0; i < v.Length; i++)
                    normals.Add(n.Length == v.Length ? toRoot.MultiplyVector(n[i]).normalized : Vector3.up);
                var a = mesh.uv;
                for (int i = 0; i < v.Length; i++) uv0.Add(a.Length == v.Length ? a[i] : Vector2.zero);
                if (anyUv1)
                {
                    var b = mesh.uv2;
                    for (int i = 0; i < v.Length; i++) uv1.Add(b.Length == v.Length ? b[i] : Vector2.zero);
                }
                if (anyColor)
                {
                    var c = mesh.colors;
                    for (int i = 0; i < v.Length; i++) colors.Add(c.Length == v.Length ? c[i] : Color.white);
                }
                for (int i = 0; i < v.Length; i++) weights.Add(new BoneWeight { boneIndex0 = bone, weight0 = 1f });
                var materials = r.sharedMaterials;
                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    var material = materials.Length == 0 ? null : materials[Mathf.Min(sub, materials.Length - 1)];
                    if (material == null) continue;
                    if (!groups.TryGetValue(material, out var list)) { groups[material] = list = new List<int>(); order.Add(material); }
                    foreach (int index in mesh.GetTriangles(sub)) list.Add(start + index);
                }
                if (r.shadowCastingMode == ShadowCastingMode.Off) shadows = ShadowCastingMode.Off;
            }
            var merged = new Mesh { name = prefab.name + " merged", indexFormat = vertices.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            merged.SetVertices(vertices);
            merged.SetNormals(normals);
            merged.SetUVs(0, uv0);
            if (anyUv1) merged.SetUVs(1, uv1);
            if (anyColor) merged.SetColors(colors);
            merged.subMeshCount = order.Count;
            for (int i = 0; i < order.Count; i++) merged.SetTriangles(groups[order[i]], i);
            merged.boneWeights = weights.ToArray();
            merged.bindposes = bindposes.ToArray();
            merged.RecalculateBounds();
            merged.RecalculateTangents();
            merged.RecalculateUVDistributionMetrics();   // mipmap streaming
            var result = new Merged { Mesh = merged, Bones = bones.ToArray(), Materials = order.ToArray(), Shadows = shadows };
            return MergedCache[prefab] = result;
        }

        // Box of every piece's mesh: an exploded trooper's pieces turn about its middle and come to lie on their widest side.
        private static void Measure(Kit kit, Transform prefab)
        {
            kit.Centre = new Vector3[kit.Set.Pieces.Length];
            kit.Half = new Vector3[kit.Set.Pieces.Length];
            for (int p = 0; p < kit.Centre.Length; p++)
            {
                var part = prefab.Find(kit.Set.Pieces[p]);
                if (part == null || !part.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null) continue;
                kit.Centre[p] = filter.sharedMesh.bounds.center;
                kit.Half[p] = filter.sharedMesh.bounds.extents;
            }
        }

        private static (float, float) Room(GameObject prefab)
        {
            var merged = Merge(prefab);
            float wide = merged == null ? 0f : .935f * merged.Mesh.bounds.size.x;   // shoulders, without the tip of the rifle
            return wide > 1.4f ? (wide, .77f * wide) : (0f, 0f);
        }

        private static SkinnedMeshRenderer Skin(GameObject body, GameObject prefab, Func<Material, Material> team)
        {
            var merged = Merge(prefab);
            if (merged == null) return null;
            var root = body.transform;
            var bones = new Transform[merged.Bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                bones[i] = merged.Bones[i].Length == 0 ? root : root.Find(merged.Bones[i]);
                if (bones[i] == null) return null;
            }
            var holder = new GameObject("Skin");
            holder.transform.SetParent(root, false);
            var skin = holder.AddComponent<SkinnedMeshRenderer>();
            skin.sharedMesh = merged.Mesh;
            skin.bones = bones;
            skin.rootBone = root;
            skin.sharedMaterials = Array.ConvertAll(merged.Materials, m => team(m));
            skin.shadowCastingMode = merged.Shadows;
            skin.quality = SkinQuality.Bone1;
            skin.updateWhenOffscreen = false;
            var b = merged.Mesh.bounds;
            skin.localBounds = new Bounds(b.center, b.size + Vector3.one * 8f);   // exploding armor fragments scatter ~3-4 m
            foreach (var renderer in body.GetComponentsInChildren<MeshRenderer>(true)) renderer.enabled = false;
            return skin;
        }

        private static IEnumerable<string> Enumerable(Vector3[] slots, string[] keys)
        {
            for (int i = 0; i < slots.Length; i++) yield return $"{i}:{keys[i]}({slots[i].x:0.0},{slots[i].z:0.0})";
        }

        internal static ClipSet Load(string key)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
            var source = Resources.Load<TextAsset>(Path(key));
            if (source == null) return Cache[key] = null;
            var file = JsonUtility.FromJson<ClipFile>(source.text);
            var result = new ClipSet();
            foreach (var data in file.clips)
            {
                result.Pieces ??= Array.ConvertAll(data.pieces, p => p.name);
                var clip = new Clip
                {
                    Name = data.name, Frames = data.frames, Fps = data.fps, Speed = data.speed, Loop = data.loop,
                    Position = new Vector3[result.Pieces.Length][], Rotation = new Quaternion[result.Pieces.Length][]
                };
                for (int p = 0; p < data.pieces.Length; p++)
                {
                    var piece = data.pieces[p];
                    int index = Array.IndexOf(result.Pieces, piece.name);
                    var pos = clip.Position[index] = new Vector3[data.frames];
                    var rot = clip.Rotation[index] = new Quaternion[data.frames];
                    for (int f = 0; f < data.frames; f++)
                    {
                        int k = f * 3;
                        pos[f] = new Vector3(piece.pos[k], piece.pos[k + 1], piece.pos[k + 2]);
                        rot[f] = Quaternion.LookRotation(new Vector3(piece.fwd[k], piece.fwd[k + 1], piece.fwd[k + 2]),
                            new Vector3(piece.up[k], piece.up[k + 1], piece.up[k + 2]));
                    }
                }
                result.Clips[clip.Name] = clip;
            }
            if (file.parents != null && file.parents.Length == result.Pieces.Length && file.parents.Length <= placed.Length)
            {
                var first = result.Clips[file.clips[0].name];
                result.Parents = Array.ConvertAll(file.parents, name => Array.IndexOf(result.Pieces, name));
                result.Joint = new Vector3[result.Pieces.Length];
                result.Upper = new bool[result.Pieces.Length];
                for (int p = 0; p < result.Pieces.Length; p++)
                {
                    int parent = result.Parents[p];
                    result.Upper[p] = result.Pieces[p] == "badan" || parent >= 0 && result.Upper[parent];
                    if (parent >= 0)
                        result.Joint[p] = Quaternion.Inverse(first.Rotation[parent][0]) * (first.Position[p][0] - first.Position[parent][0]);
                }
                result.Slides = new bool[result.Pieces.Length];
                for (int p = 0; p < result.Pieces.Length; p++)
                {
                    int parent = result.Parents[p];
                    if (parent < 0) continue;
                    foreach (var clip in result.Clips.Values)
                        for (int f = 0; f < clip.Frames && !result.Slides[p]; f++)
                        {
                            Vector3 joint = Quaternion.Inverse(clip.Rotation[parent][f]) * (clip.Position[p][f] - clip.Position[parent][f]);
                            result.Slides[p] = (joint - result.Joint[p]).sqrMagnitude > .002f * .002f;
                        }
                }
            }
            return Cache[key] = result;
        }

        private Vector2 Jitter(float radius)
        {
            double a = random.NextDouble() * Math.PI * 2, r = Math.Sqrt(random.NextDouble()) * radius;
            return new Vector2((float)(Math.Cos(a) * r), (float)(Math.Sin(a) * r));
        }

        private static Vector3 SlotPoint(Vector3 centre, float yaw, Trooper trooper) =>
            centre + Quaternion.Euler(0f, yaw, 0f) * (trooper.Slot + new Vector3(trooper.Drift.x, 0f, trooper.Drift.y));

        /// <summary>Per-trooper health from Recoil (Tools/recoil_regu.lua): one digit per trooper, 0 dead, 1-9 health
        /// tenths. The trooper whose digit drops flinches; a 0 dies. Once this arrives, Health() only handles death.</summary>
        /// <summary>REGUYAW: each trooper's yaw in Recoil, in 3-degree steps. Recoil only lets a trooper fire when this
        /// points at its target, so the body drawn here turns the same way (user 2026-12-12).</summary>
        internal void Facing(string steps)
        {
            if (steps == facing) return;
            facing = steps;
            var parts = steps.Split(',');
            for (int i = 0; i < parts.Length && i < troopers.Count; i++)
                if (int.TryParse(parts[i], out int step)) troopers[i].RecoilYaw = step * 3f;
        }

        private const float ReloadDelay = 15f;   // Recoil frames from the last rocket to the reload clip (RELOAD_CLIP in recoil_regu.lua)

        /// <summary>REGUISI: per trooper "-" or the rockets in its launcher, "a" while it points it at a target, "r" and the
        /// Recoil frame of its last rocket while it reloads.</summary>
        internal void Magazines(string text)
        {
            if (text == magazines) return;
            magazines = text;
            var parts = text.Split(',');
            for (int i = 0; i < parts.Length && i < troopers.Count; i++)
            {
                var t = troopers[i];
                string part = parts[i];
                if (t.K.Rockets == null || part.Length == 0 || !char.IsDigit(part[0])) continue;
                int left = Mathf.Min(part[0] - '0', t.K.Rockets.Length), mark = part.IndexOf('r');
                t.Aims = part.IndexOf('a') > 0;
                if (mark < 0 || !int.TryParse(part[(mark + 1)..], out int since)) t.ReloadAt = float.NaN;
                else if (float.IsNaN(t.ReloadAt)) t.ReloadAt = clock + (since + ReloadDelay - SquadLog.Frame) / 30f;
                // The count may still be the one from before a rocket that has already left.
                t.Loaded = clock - t.FiredAt < .5f ? Mathf.Min(left, t.Loaded) : left;
            }
        }

        internal void Roster(string digits, bool cameIntoSight = false)
        {
            if (digits == roster) return;
            // The first roster of a squad first met in the field, or one right after it came back into sight, can
            // report troopers that died in the fog (user 2026-12-20): those vanish without playing a death.
            bool silent = roster == null || cameIntoSight;
            Log($"roster {roster ?? "-"} -> {digits}{(silent ? " (came into sight)" : "")}");
            if (digits.Length != troopers.Count) Log($"WARNING roster has {digits.Length} digits for {troopers.Count} troopers");
            for (int index = 0; index < troopers.Count && index < digits.Length; index++)
            {
                var trooper = troopers[index];
                int now = digits[index] - '0';
                int before = roster != null && index < roster.Length ? roster[index] - '0' : now;
                if (!trooper.Alive)
                {
                    if (now > 0) Revive(trooper, index);
                    continue;
                }
                if (now <= 0)
                {
                    if (silent) Vanish(trooper, index);
                    else Kill(trooper);
                }
                else if (now < before)
                {
                    var hitClip = trooper.K.Hit;
                    bool flinch = hitClip != null && trooper.Velocity.sqrMagnitude < .04f && clock > trooper.HitUntil;
                    Log($"trooper {index} hit {before}->{now}/9{(flinch ? " flinch" : " (moving or already flinching)")}");
                    if (flinch) trooper.HitUntil = clock + hitClip.Length;
                    Alarm();
                }
                else if (now > before) Log($"trooper {index} healed {before}->{now}/9");
            }
            roster = digits;
        }

        /// <summary>Unit health changed. Without a roster (older Recoil package): troopers die until the survivors
        /// match the remaining health.</summary>
        internal void Health(float hp, float maxHp)
        {
            if (Hidden || maxHp <= 0f) return;
            if (roster != null)
            {
                if (hp <= 0f && lastHp != hp) Log($"health 0: every trooper falls");
                if (hp <= 0f) foreach (var t in troopers) if (t.Alive) Kill(t);
                lastHp = hp;
                return;
            }
            int alive = 0;
            foreach (var t in troopers) if (t.Alive) alive++;
            int wanted = hp <= 0f ? 0 : Mathf.Clamp(Mathf.CeilToInt(troopers.Count * hp / maxHp - .001f), 1, troopers.Count);
            for (int index = troopers.Count - 1; index >= 0 && alive > wanted; index--)
                if (troopers[index].Alive) { Kill(troopers[index]); alive--; }
            if (lastHp >= 0f && hp < lastHp)
            {
                // A flinch on one standing survivor.
                var candidates = troopers.FindAll(t => t.Alive && t.K.Hit != null && t.Velocity.sqrMagnitude < .04f && clock > t.HitUntil);
                if (candidates.Count > 0)
                {
                    var t = candidates[random.Next(candidates.Count)];
                    t.HitUntil = clock + t.K.Hit.Length;
                }
            }
            lastHp = hp;
        }

        private void Vanish(Trooper trooper, int index)
        {
            Log($"trooper {index} removed without a fall");
            trooper.Alive = false;
            trooper.DiedAt = clock - CorpseTime - SinkTime - 1f;
            trooper.Velocity = Vector3.zero;
            trooper.Root.gameObject.SetActive(false);
        }

        /// <summary>The unit left the match and no death was reported: whoever still stands is simply out of sight. The
        /// fallen stay until they sink.</summary>
        internal void Leave()
        {
            if (crew != null && crew.GoneAt < 0f) { crew.GoneAt = clock - CorpseTime - SinkTime - 1f; crew.Gun.Root.gameObject.SetActive(false); }
            for (int index = 0; index < troopers.Count; index++)
                if (troopers[index].Alive) Vanish(troopers[index], index);
        }

        private void Kill(Trooper trooper)
        {
            int alive = 0;
            foreach (var t in troopers) if (t.Alive) alive++;
            int idx = troopers.IndexOf(trooper);
            Log($"trooper {idx} dies at ({trooper.Position.x:0.0},{trooper.Position.z:0.0}), {alive - 1} left");
            trooper.Alive = false;
            trooper.DiedAt = clock;
            if (trooper.K.Explodes)
            {
                // Several killed by one shell go off one after the other.
                int waiting = 0;
                foreach (var t in troopers) if (t != trooper && !t.Alive && t.Shards == null && t.BlastAt > clock) waiting++;
                bool alone = waiting == 0 && !JustBurst();
                trooper.BlastAt = clock + (alone ? 0f : (waiting + 1) * (.05f + .06f * (float)random.NextDouble()));
                if (alone) Burst(trooper);
                return;
            }
            trooper.Velocity = Vector3.zero;
            if (!Hidden && surface != null)
                onTrooperKilled?.Invoke(new Vector3(trooper.Position.x, surface(trooper.Position), trooper.Position.z), UnitId * 31 + idx, false);
            Play(trooper, random.Next(2) == 0 ? trooper.K.DeathA : trooper.K.DeathB);
        }

        private bool JustBurst()
        {
            foreach (var t in troopers) if (t.Shards != null && clock - t.BlastAt < .05f) return true;
            return false;
        }

        // The trooper blows up: the torso goes in the flash, like the hull of a vehicle, and everything that hung on it flies.
        private void Burst(Trooper t)
        {
            t.BlastAt = clock;
            t.Settled = false;
            if (!Hidden && surface != null)
                onTrooperKilled?.Invoke(new Vector3(t.Position.x, surface(t.Position), t.Position.z), UnitId * 31 + troopers.IndexOf(t), true);
            if (t.Unposed) ApplyPose(t);
            var kit = t.K;
            t.Shards = new Shard[t.Parts.Length];
            Vector3 core = t.Root.position + Vector3.up * (1.2f * bodySize);
            for (int p = 0; p < t.Parts.Length; p++)
            {
                ref var shard = ref t.Shards[p];
                var part = t.Parts[p];
                shard.Gone = part == null || kit.Half[p] == Vector3.zero || kit.Set.Pieces[p] == "badan"
                    || kit.Rockets != null && Array.IndexOf(kit.Rockets, p) >= 0;
                if (part == null) continue;
                if (shard.Gone)
                {
                    if (kit.Half[p] == Vector3.zero) continue;
                    part.localScale = Vector3.zero;
                    part.gameObject.SetActive(false);   // its bullet marks go with it
                    continue;
                }
                shard.Position = part.TransformPoint(kit.Centre[p]);
                shard.Rotation = part.rotation;
                Vector3 away = Flat(shard.Position - core);
                away = away.sqrMagnitude > .01f ? away.normalized : Vector3.zero;
                away += new Vector3(Spread(.75f), 0f, Spread(.75f));
                // Small pieces fly further than thighs and boots; what sat low is thrown less high.
                float light = Mathf.Clamp(.62f / (kit.Half[p].magnitude + .22f), .7f, 1.35f);
                float high = Mathf.Lerp(.55f, 1f, Mathf.InverseLerp(.2f, 1.3f, shard.Position.y - t.Root.position.y));
                shard.Velocity = away * (Between(1.5f, 4.2f) * light) + Vector3.up * (Between(3.4f, 7f) * light * high) + t.Velocity * .5f;
                shard.Axis = new Vector3(Spread(1f), Spread(1f), Spread(1f)).normalized;
                shard.Spin = Between(220f, 680f) * light;
            }
            t.Velocity = Vector3.zero;
            if (t.Skin == null) return;
            charred ??= Charred();
            t.Skin.SetPropertyBlock(charred);
            t.Skin.localBounds = new Bounds(new Vector3(0f, 2f, 0f), new Vector3(28f, 16f, 28f));
        }

        private static MaterialPropertyBlock charred;
        private static MaterialPropertyBlock Charred()
        {
            var block = new MaterialPropertyBlock();
            block.SetFloat("_Char", 1f);
            return block;
        }

        private float Between(float a, float b) => Mathf.Lerp(a, b, (float)random.NextDouble());
        private float Spread(float size) => Between(-size, size);

        // Half the height of a piece's box as it is turned now.
        private static float Reach(in Quaternion rotation, in Vector3 half)
        {
            Vector3 up = Quaternion.Inverse(rotation) * Vector3.up;
            return Mathf.Abs(up.x) * half.x + Mathf.Abs(up.y) * half.y + Mathf.Abs(up.z) * half.z;
        }

        // The pieces of an exploded trooper: free flight, one weak bounce, then each falls onto its widest side and lies there.
        private void Fly(Trooper t, float dt, float sink)
        {
            if (t.Settled && sink <= 0f) return;
            bool show = !covered && Drawn(t.Position), settled = true;
            for (int p = 0; p < t.Shards.Length; p++)
            {
                ref var shard = ref t.Shards[p];
                if (shard.Gone) continue;
                Vector3 half = t.K.Half[p];
                for (float left = dt; left > 0f && !shard.Resting; left -= .04f)
                {
                    float step = Mathf.Min(left, .04f);
                    shard.Velocity += Vector3.down * (9.81f * step);
                    shard.Position += shard.Velocity * step;
                    shard.Rotation = Quaternion.AngleAxis(shard.Spin * step, shard.Axis) * shard.Rotation;
                    float floor = surface(shard.Position) + Reach(shard.Rotation, half);
                    if (shard.Position.y > floor) continue;
                    shard.Position.y = floor;
                    if (shard.Velocity.y < -2.6f)
                    {
                        shard.Velocity = new Vector3(shard.Velocity.x * .42f, -shard.Velocity.y * .22f, shard.Velocity.z * .42f);
                        shard.Spin *= .45f;
                        continue;
                    }
                    shard.Resting = true;
                    shard.Landed = shard.Rotation;
                    Vector3 thin = half.x <= half.y && half.x <= half.z ? Vector3.right : half.y <= half.z ? Vector3.up : Vector3.forward;
                    Vector3 side = shard.Rotation * thin, ground = Normal(shard.Position);
                    shard.Lying = Quaternion.FromToRotation(side, Vector3.Dot(side, ground) < 0f ? -ground : ground) * shard.Rotation;
                }
                if (shard.Resting && shard.Settle < 1f)
                {
                    shard.Settle = Mathf.Min(1f, shard.Settle + dt / SettleTime);
                    shard.Rotation = Quaternion.Slerp(shard.Landed, shard.Lying, shard.Settle * shard.Settle);
                    shard.Position.y = surface(shard.Position) + Reach(shard.Rotation, half) - .02f * shard.Settle;
                }
                settled &= shard.Resting && shard.Settle >= 1f;
                if (show) t.Parts[p].SetPositionAndRotation(shard.Position - shard.Rotation * t.K.Centre[p] + Vector3.down * sink, shard.Rotation);
            }
            t.Settled = settled && show;
        }

        private Vector3 Normal(Vector3 at)
        {
            const float d = .35f;
            return new Vector3(surface(at + Vector3.left * d) - surface(at + Vector3.right * d), 2f * d,
                surface(at + Vector3.back * d) - surface(at + Vector3.forward * d)).normalized;
        }

        private static void Reassemble(Trooper t)
        {
            if (t.Shards == null) return;
            t.Shards = null;
            foreach (var part in t.Parts)
                if (part != null) { part.localScale = Vector3.one; part.gameObject.SetActive(true); }
            if (t.Skin == null) return;
            t.Skin.SetPropertyBlock(null);
            var b = t.Skin.sharedMesh.bounds;
            t.Skin.localBounds = new Bounds(b.center, b.size + Vector3.one * 8f);
        }

        /// <summary>The drawn body a round has struck, for sparks on its surface (armoured troopers only): the living trooper
        /// within reach of the point, null when there is none or it is not on screen.</summary>
        internal Dictionary<string, Transform> BodyAt(Vector3 point)
        {
            Trooper nearest = null;
            float best = 1.6f * 1.6f;
            foreach (var t in troopers)
            {
                if (!t.Alive || t.Body == null || t.Unposed) continue;
                float d = Flat(t.Position - point).sqrMagnitude;
                if (d < best) { best = d; nearest = t; }
            }
            return nearest?.Body;
        }

        /// <summary>Squared distance on the ground from a point to the nearest living trooper's body.</summary>
        internal float Near(Vector3 point)
        {
            float best = float.MaxValue;
            foreach (var t in troopers) if (t.Alive) best = Mathf.Min(best, Flat(t.Position - point).sqrMagnitude);
            float gap = Mathf.Max(0f, Mathf.Sqrt(best) - .75f * bodySize);
            return gap * gap;
        }

        // A fallen trooper rejoins (healed at a Command Core, Tools/recoil_regu.lua): same type, on its slot.
        private void Revive(Trooper trooper, int index)
        {
            Reassemble(trooper);
            trooper.Alive = true;
            trooper.DiedAt = -1f;
            trooper.Velocity = Vector3.zero;
            trooper.FireUntil = trooper.HitUntil = 0f;
            trooper.Held = trooper.AtEase = trooper.Aims = false;
            (trooper.Loaded, trooper.ReloadAt) = (trooper.K.Rockets?.Length ?? 0, float.NaN);
            trooper.Apart = Vector3.zero;
            if (anchor != null) trooper.Position = hasOffsets ? anchor.position + trooper.Offset : SlotPoint(anchor.position, heading, trooper);
            trooper.Yaw = heading;
            trooper.Previous = null;
            trooper.Current = trooper.K.Idle;
            trooper.Time = 0f;
            trooper.Root.gameObject.SetActive(true);
            Log($"trooper {index} ({trooper.K.Key}) rejoins at ({trooper.Position.x:0.0},{trooper.Position.z:0.0})");
        }

        /// <summary>One shot of the squad's stream. Uses Recoil's explicit trooper slot when supplied (so mixed squads
        /// never swap shooters during turns/drift), falling back to the living trooper nearest <paramref name="source"/>.
        /// Returns its muzzle.</summary>
        internal bool Shot(Vector3 direction, Vector3 source, out Vector3 muzzle) => Shot(direction, source, out muzzle, out _, -1);

        /// <param name="tube">Which tube of a launcher with a magazine the rocket came out of, from 1; 0 for guns.</param>
        internal bool Shot(Vector3 direction, Vector3 source, out Vector3 muzzle, out int trooperIndex, int explicitSlot = -1, int tube = 0)
        {
            muzzle = default;
            trooperIndex = -1;
            Vent = null;
            if (clock - lastShot > .5f) salvo++;
            lastShot = clock;
            if (crew != null) return CrewShot(source, out muzzle, out trooperIndex);
            Trooper shooter = null;
            float best = float.MaxValue;
            if (explicitSlot >= 0 && explicitSlot < troopers.Count && troopers[explicitSlot].Alive)
            {
                shooter = troopers[explicitSlot];
                best = (Flat(shooter.Position) - Flat(source)).sqrMagnitude;
            }
            else
            {
                foreach (var t in troopers)
                {
                    if (!t.Alive) continue;
                    float d = (Flat(t.Position) - Flat(source)).sqrMagnitude;
                    if (d < best) { best = d; shooter = t; }
                }
            }
            if (shooter == null) { Log("shot with no living trooper"); return false; }
            if (shooter.Unposed) ApplyPose(shooter);   // the round leaves the real barrel, in view or not
            float yaw = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
            // Everyone holds the aim stance; only the shooter turns to its line of fire and kicks, once per round
            // (user 2026-12-12: all troopers shook while one round came out).
            foreach (var t in troopers)
                if (t.Alive) { if (clock >= t.FireUntil) t.FireYaw = t.Yaw; t.FireUntil = clock + 1.6f; }
            shooter.FireYaw = yaw;
            shooter.OwnFireUntil = clock + .9f;
            shooter.Shots++;
            if (shooter.K.Fire != null)
            {
                shooter.KickUntil = clock + shooter.K.Fire.Length;
                if (shooter.Current == shooter.K.Fire) { shooter.Time = 0f; shooter.Kicks++; }   // restart: the next kick
            }
            trooperIndex = troopers.IndexOf(shooter);
            var barrel = shooter.Muzzle;
            if (shooter.Muzzle2 != null && (shooter.Barrel++ & 1) == 1) barrel = shooter.Muzzle2;
            if (shooter.Tubes != null && tube >= 1 && tube <= shooter.Tubes.Length)
            {
                (barrel, Vent) = (shooter.Tubes[tube - 1], shooter.Vent);
                // The line with the start of the reload may already have come, and it is not sent twice.
                (shooter.Loaded, shooter.FiredAt, shooter.ReloadAt) = (shooter.Tubes.Length - tube, clock,
                    tube == shooter.Tubes.Length ? clock + ReloadDelay / 30f : float.NaN);
            }
            muzzle = barrel != null ? barrel.position : shooter.Root.position + Vector3.up * 1.4f;
            if (SquadLog.Enabled) Log($"shot stream={salvo} trooper={trooperIndex}({(explicitSlot >= 0 ? "exact" : "near")}) yaw={yaw:0} recoilStart=({source.x:0.0},{source.z:0.0}) " +
                $"trooperOff={Mathf.Sqrt(best):0.00}m muzzle=({muzzle.x:0.0},{muzzle.y:0.0},{muzzle.z:0.0}) clip={shooter.Current?.Name}" +
                (tube > 0 ? $" tube={tube} left={shooter.Loaded}" : "") +
                (shooter.Muzzle == null ? " NO-MUZZLE" : "") + (Mathf.Sqrt(best) > 1.5f ? " FAR-FROM-SLOT" : ""));
            return true;
        }

        /// <summary>A round fired by trooper <paramref name="index"/> got its first tracer sample.</summary>
        internal void TracerSeen(int index)
        {
            if (index >= 0 && index < troopers.Count) troopers[index].Tracers++;
        }

        internal static readonly System.Diagnostics.Stopwatch TestTime = new();   // editor check: time in LateUpdate

        /// <summary>Match camera: troopers well outside its view keep their state but do not move their ~20 pieces.</summary>
        internal static Camera View;
        internal static bool TestOldCost;   // editor check: the cost before 2026-12-22, for comparison
        private static readonly Plane[] viewPlanes = new Plane[6];
        private static int viewFrame = -1;
        private const float ViewMargin = 45f;   // metres: long shadows and thrown pieces still land inside the view

        internal static void RefreshView()
        {
            if (View != null) GeometryUtility.CalculateFrustumPlanes(View, viewPlanes);
        }

        /// <summary>Against the planes of the last RefreshView.</summary>
        internal static bool InView(Vector3 at)
        {
            if (View == null || TestOldCost) return true;
            for (int i = 0; i < 6; i++) if (viewPlanes[i].GetDistanceToPoint(at) < -ViewMargin) return false;
            return true;
        }

        private static bool Drawn(Vector3 at)
        {
            if (viewFrame != Time.frameCount) { viewFrame = Time.frameCount; RefreshView(); }
            return InView(at);
        }

        private static readonly Unity.Profiling.ProfilerMarker MarkSquads = new("RTS.Squads"), MarkPose = new("RTS.SquadPose");

        private void LateUpdate()
        {
            using var marker = MarkSquads.Auto();
            TestTime.Start();
            try { Step(); }
            finally { TestTime.Stop(); }
        }

        // Game seconds per real second, measured from the Recoil frame counter (30 frames per game second). At
        // spectator 4x/8x the Recoil unit moves 4-8 times faster per real second; troopers stepping in real time fell
        // hundreds of metres behind their unit icon (user 2026-12-13), so they move and animate in game time.
        private static float gameRate = 1f, rateReal;
        private static int rateFrame = -1, rateUnityFrame = -1;

        private static float GameRate()
        {
            if (Time.frameCount == rateUnityFrame) return gameRate;
            rateUnityFrame = Time.frameCount;
            int frame = SquadLog.Frame;
            if (rateFrame < 0 || frame < rateFrame) { rateFrame = frame; rateReal = 0f; return gameRate; }
            rateReal += Time.unscaledDeltaTime;
            if (frame != rateFrame && rateReal >= .25f)
            {
                float measured = Mathf.Clamp((frame - rateFrame) / 30f / rateReal, 0f, 12f);
                gameRate = Mathf.Lerp(gameRate, measured, .5f);
                rateFrame = frame;
                rateReal = 0f;
            }
            else if (rateReal > 1.5f) gameRate = 0f;   // no new frame: paused or loading
            return gameRate;
        }

        // Recoil frames normally arrive every ~33 ms. A longer gap is a Recoil hitch (user 2026-12-16 "knee slide":
        // a slow log write stalled Recoil 0.3-0.7 s every 5 s). Stepping through it read the still anchor as
        // "stopped", decayed every trooper to idle, then slid them in the idle pose while Recoil caught up. Hold
        // the pose instead until frames flow again.
        private static int seenFrame = -1;
        private static float seenFrameAt;

        private static bool RecoilStalled()
        {
            int frame = SquadLog.Frame;
            if (frame != seenFrame) { seenFrame = frame; seenFrameAt = Time.unscaledTime; return false; }
            return frame > 0 && Time.unscaledTime - seenFrameAt > .1f;
        }

        private void Step()
        {
            if (anchor != null && RecoilStalled()) return;
            float real = Mathf.Min(.1f, Time.deltaTime);
            float dt = Mathf.Min(1f, real * GameRate());
            if (dt <= 0f) return;
            clock += dt;
            statusReal += real;
            if (anchor == null && !orphaned)
            {
                // The Recoil unit is gone: killed, or an enemy that walked into the fog, or taken off the field in the sandbox.
                // The match knows which a few frames later (Health 0 or Leave); until then they go on as they were.
                if (Hidden) { Destroy(gameObject); return; }
                (orphaned, orphanedAt) = (true, clock);
                Log("unit gone");
            }
            if (orphaned)
            {
                if (clock - orphanedAt > 1.5f) Leave();
                bool any = false;
                foreach (var t in troopers) any |= Present(t, dt, Vector3.zero, 0f, heading);
                if (crew != null) any |= OrphanedGun(dt);
                if (!any) { Log("corpses gone: squad removed"); Destroy(gameObject); }
                return;
            }
            bool shown = anchor.gameObject.activeInHierarchy && !Hidden;
            if (Hidden != wasHidden) { Log(Hidden ? "hidden (being built)" : "shown (finished)"); wasHidden = Hidden; }
            // A body that has finished sinking stays off (it was switched on and off again every frame).
            foreach (var t in troopers)
                t.Root.gameObject.SetActive(shown && (TestOldCost || t.Alive || clock - t.DiedAt <= CorpseTime + SinkTime));
            Vector3 centre = anchor.position;
            Vector3 moved = centre - lastAnchor;
            lastAnchor = centre;
            if (!started) { started = true; moved = Vector3.zero; }
            moved.y = 0f;
            Vector3 velocity = moved / dt;
            if (velocity.sqrMagnitude > 400f) velocity = Vector3.zero;     // teleport (spawn, replay jump)
            squadVelocity = Vector3.Lerp(squadVelocity, velocity, 1f - Mathf.Exp(-dt * 6f));
            float speed = squadVelocity.magnitude;
            float target = speed > .3f ? Mathf.Atan2(squadVelocity.x, squadVelocity.z) * Mathf.Rad2Deg : anchor.eulerAngles.y;
            heading = Mathf.MoveTowardsAngle(heading, target, 240f * dt);
            Vector3 future = centre + squadVelocity * Predict;
            if (crew != null) StepCrew(dt, shown);
            else if (hasOffsets) Loosen(dt);
            foreach (var t in troopers) Present(t, dt, future, speed, heading);
            if (SquadLog.Enabled && statusReal >= nextStatus) { nextStatus = statusReal + 2f; Status(centre, speed); }
        }

        // Recoil lets troopers pass at 1.25 m, closer than the shoulders of a wide model (1.75 m): in a doorway they walked
        // through one another. What is drawn gives way by a few decimetres; hit boxes and paths stay as Recoil has them.
        private void Loosen(float dt)
        {
            if (troopers[0].K.Wide <= 0f) return;
            float keep = Mathf.Exp(-1.5f * dt), push = .5f * Mathf.Min(1f, 14f * dt);
            foreach (var t in troopers) { t.ApartBefore = t.Apart; t.Apart *= keep; }
            for (int i = 0; i < troopers.Count; i++)
                for (int j = i + 1; j < troopers.Count; j++)
                {
                    var a = troopers[i];
                    var b = troopers[j];
                    if (!a.Alive || !b.Alive) continue;
                    float wide = .5f * (a.K.Wide + b.K.Wide), deep = .5f * (a.K.Deep + b.K.Deep);
                    Vector3 gap = Flat(a.Position - b.Position);
                    if (wide <= 0f || gap.sqrMagnitude >= wide * wide) continue;
                    // Bodies are ellipses, wider than deep: how far the pair is inside one another, and the short way out.
                    var turn = Quaternion.Euler(0f, Mathf.LerpAngle(a.Yaw, b.Yaw, .5f), 0f);
                    Vector3 local = Quaternion.Inverse(turn) * gap;
                    float u = local.x / wide, v = local.z / deep, near = Mathf.Sqrt(u * u + v * v);
                    if (near >= 1f) continue;
                    if (near < .05f) (u, v, near) = (.05f, 0f, .05f);
                    var way = new Vector3(u / wide, 0f, v / deep).normalized;
                    float out1 = (1f - near) * near / (way.x * u / wide + way.z * v / deep);
                    Vector3 shift = turn * way * (out1 * push);
                    a.Apart = Vector3.ClampMagnitude(a.Apart + shift, .45f);
                    b.Apart = Vector3.ClampMagnitude(b.Apart - shift, .45f);
                }
            // Their feet know nothing of this shift: it goes slowly, or the boots slide.
            foreach (var t in troopers) t.Apart = Vector3.MoveTowards(t.ApartBefore, t.Apart, .35f * dt);
        }

        // Every 2 s: squad speed/heading and, per trooper, clip, speed and distance from its slot.
        private void Status(Vector3 centre, float speed)
        {
            var text = new System.Text.StringBuilder();
            float worst = 0f, spread = 0f;
            int alive = 0;
            int samples = 0, stalls = 0, surges = 0, inside = 0;
            float change = 0f, turnSum = 0f, turnMax = 0f;
            for (int i = 0; i < troopers.Count; i++)
            {
                var t = troopers[i];
                if (!t.Alive) { text.Append($" {i}:dead"); continue; }
                alive++;
                Vector3 expected = crew != null ? t.Position : hasOffsets ? centre + Vector3.Lerp(t.PreviousOffset, t.Offset, Blend) + t.Apart
                    : SlotPoint(centre, heading, t);
                float off = Flat(t.Position - expected).magnitude;
                worst = Mathf.Max(worst, off);
                spread = Mathf.Max(spread, Vector3.Distance(Flat(t.Position), Flat(centre)));
                text.Append($" {i}:{t.Current?.Name}@{t.Velocity.magnitude:0.0}/off{off:0.0}/d{Vector3.Distance(Flat(t.Position), Flat(centre)):0.0}/shots{t.Shots}/kicks{t.Kicks}/tracers{t.Tracers}" +
                            (t.Shots != t.Tracers ? "!" : ""));
                samples += t.MoveSamples; stalls += t.Stalls; surges += t.Surges; inside += t.Inside; change += t.SpeedChange;
                turnSum += t.TurnSum; turnMax = Mathf.Max(turnMax, t.TurnMax);
                t.TurnSum = t.TurnMax = 0f;
                t.MoveSamples = t.Stalls = t.Surges = t.Inside = 0;
                t.SpeedChange = 0f;
                t.Shots = t.Kicks = t.Tracers = 0;
            }
            Log($"status alive={alive}/{troopers.Count} roster={roster ?? "-"} at=({centre.x:0},{centre.z:0}) speed={speed:0.0} " +
                $"heading={heading:0} spread={spread:0.0}m worstSlot={worst:0.0}m softened={softened}" +
                (samples > 0 ? $" gait stall={100f * stalls / samples:0}% surge={100f * surges / samples:0}% " +
                               $"shake={change / samples:0.000}m/s turn={turnSum / samples:0}/{turnMax:0}deg/s inside={inside}{(inside > 0 ? "(" + LastInside + ")" : "")}" : "") + $"{(Hidden ? " hidden" : "")} |{text}");
            softened = 0;
        }

        private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

        // Moves and animates one trooper. Returns false once a corpse has finished sinking.
        private bool Present(Trooper t, float dt, Vector3 future, float squadSpeed, float squadYaw)
        {
            if (!t.Alive)
            {
                float age = clock - t.DiedAt;
                if (age > CorpseTime + SinkTime) { t.Root.gameObject.SetActive(false); return false; }
                float sink = age > CorpseTime ? (age - CorpseTime) / SinkTime * 1.2f : 0f;
                if (t.K.Explodes)
                {
                    if (t.Shards == null && clock >= t.BlastAt) Burst(t);
                    if (t.Shards != null) Fly(t, dt, sink);
                    return true;
                }
                t.Time += dt;
                Pose(t);
                t.Root.position = new Vector3(t.Position.x, surface(t.Position) - sink, t.Position.z);
                return true;
            }
            if (crew != null) return true;

            Vector3 step;
            if (orphaned)
            {
                step = t.Velocity * dt;
                t.Position += step;
            }
            else if (hasOffsets)
            {
                var next = anchor.position + Vector3.Lerp(t.PreviousOffset, t.Offset, Blend) + t.Apart;
                step = Flat(next - t.Position);
                t.Position = next;
                t.Velocity = Vector3.Lerp(t.Velocity, step / dt, 1f - Mathf.Exp(-12f * dt));
            }
            else
            {
                SteerLegacy(t, dt, future, squadSpeed, squadYaw);
                step = t.Velocity * dt;
                t.Position += step;
            }
            float moving = t.Velocity.magnitude;
            // Gait numbers for the squad log only; the building test is a physics query per trooper per frame.
            if (SquadLog.Enabled && squadSpeed > .5f)
            {
                t.MoveSamples++;
                if (moving < squadSpeed * .5f) t.Stalls++;
                else if (moving > squadSpeed * 1.6f) t.Surges++;
                // Velocity change as a vector: catches sideways shaking as well as surging (m/s per frame).
                if (t.LastSpeed >= 0f) t.SpeedChange += (t.Velocity - t.LastVelocity).magnitude;
                if (blocked != null && blocked(t.Position)) t.Inside++;
            }
            t.LastSpeed = moving;
            t.LastVelocity = t.Velocity;

            bool firing = clock < t.FireUntil;
            bool ownFire = clock < t.OwnFireUntil;
            float face = firing ? t.FireYaw : moving > .25f ? Mathf.Atan2(t.Velocity.x, t.Velocity.z) * Mathf.Rad2Deg : t.Yaw;
            if (!firing && moving <= .25f && squadSpeed <= .2f) face = Mathf.MoveTowardsAngle(t.Yaw, squadYaw, 40f * dt);
            if (!float.IsNaN(t.RecoilYaw)) face = t.RecoilYaw;   // Recoil decides where each barrel points
            // Recoil sends yaws in 3-degree steps: a trooper that is not shooting follows them softly, or a weaving walk ticks.
            float rate = float.IsNaN(t.RecoilYaw) ? (firing ? 300f : 220f) : firing || ownFire ? 450f
                : Mathf.Clamp(Mathf.Abs(Mathf.DeltaAngle(t.Yaw, face)) * 12f, 25f, 450f);
            t.Yaw = Mathf.MoveTowardsAngle(t.Yaw, face, rate * dt);
            if (squadSpeed > .5f && !float.IsNaN(t.LastYaw))
            {
                float turned = Mathf.Abs(Mathf.DeltaAngle(t.LastYaw, t.Yaw)) / dt;
                t.TurnSum += turned;
                t.TurnMax = Mathf.Max(t.TurnMax, turned);
            }
            t.LastYaw = t.Yaw;

            // Clip choice: locomotion advances by distance, everything else by time.
            Clip clip;
            // Actively firing while moving always uses walk_fire (gun levelled forward) when the kit has one, so a
            // trooper never shoots while holding its weapon across its chest in the sprint (run) pose.
            var k = t.K;
            bool hasWalkFire = k.WalkFire != null && k.WalkFire != k.Walk;
            // Run/walk switch with a 0.35 m/s dead band (user 2026-12-13 "bergoyang"): a squad held at the walk_fire
            // pace sat right on the old single threshold and flipped run<->walk several times a second.
            float gaitMid = (k.Walk.Speed + k.Run.Speed) * .5f;
            // ...and a gait is held at least 0.4 s (a 0.35 m/s band alone still left 31 of 90 switches flipping back
            // within half a second in the regubelok test).
            bool running = t.Running ? moving > gaitMid - .35f : moving > gaitMid + .35f;
            if (running != t.Running && clock - t.RunningSince >= .4f) { t.Running = running; t.RunningSince = clock; }
            bool fast = t.Running;
            // Standing <-> walking: start above 0.35 m/s, stop below 0.15 m/s, held 0.25 s (idle/walk flickered at
            // 0.25 m/s when a trooper started or settled).
            bool walking = t.Walking ? moving > .15f : moving > .35f;
            if (walking != t.Walking && clock - t.WalkingSince >= .25f) { t.Walking = walking; t.WalkingSince = clock; }
            if (t.Walking) clip = (ownFire && hasWalkFire) ? k.WalkFire : fast ? k.Run : firing ? k.WalkFire : k.Walk;
            else if (clock < t.HitUntil) clip = k.Hit;
            else if (clock >= t.ReloadAt && clock < t.ReloadAt + k.Reload.Length) clip = k.Reload;
            else if (firing || t.Aims) clip = clock < t.KickUntil && k.Fire != null ? k.Fire : k.Aim ?? k.Idle;
            else clip = Standing(t);
            if (clip == null) clip = k.Idle;
            if (clip != t.Current)
            {
                if (clip == k.Fire) t.Kicks++;
                Play(t, clip);
            }
            float travelled = new Vector3(step.x, 0f, step.z).magnitude;
            t.Time += clip.Speed > 0f ? travelled / clip.Speed : dt;
            if (clip == k.Reload) t.Time = clock - t.ReloadAt;   // Recoil's clock: a squad that stops halfway goes on from there
            if (t.PreviousTime >= 0f) t.PreviousTime += dt;

            t.Root.SetPositionAndRotation(new Vector3(t.Position.x, surface(t.Position) + Sunk, t.Position.z),
                Quaternion.Euler(0f, t.Yaw, 0f));
            Pose(t);
            return true;
        }

        // Standing without a target: ready, or at ease with the rifle hanging. Each trooper changes in its own time, and a
        // squad that has just stopped or fired stays ready for a while.
        private Clip Standing(Trooper t)
        {
            var k = t.K;
            if (k.Carry == null) return k.Idle;
            if (t.Current != k.Idle && t.Current != k.Carry) { t.AtEase = false; t.NextStance = clock + Between(2.5f, 9f); }
            else if (clock >= t.NextStance) { t.AtEase = !t.AtEase; t.NextStance = clock + Between(7f, 20f); }
            return t.AtEase ? k.Carry : k.Idle;
        }

        // Somebody was hit: nobody stands at ease any more, each reacts in its own moment.
        private void Alarm()
        {
            foreach (var t in troopers)
                if (t.Alive && t.K.Carry != null)
                    t.NextStance = t.AtEase ? Mathf.Min(t.NextStance, clock + Between(0f, .5f)) : Mathf.Max(t.NextStance, clock + Between(9f, 18f));
        }

        private void SteerLegacy(Trooper t, float dt, Vector3 future, float squadSpeed, float squadYaw)
        {
            // Drift: a slowly wandering personal offset (CoH "personal drift"), kept tight inside Recoil's hitbox.
            if (clock > t.NextDrift)
            {
                t.DriftGoal = Jitter(.28f);
                t.NextDrift = clock + 2f + (float)random.NextDouble() * 3f;
            }
            t.Drift = Vector2.MoveTowards(t.Drift, t.DriftGoal, .22f * dt);

            Vector3 slotNow = Reachable(anchor.position, SlotPoint(anchor.position, squadYaw, t));
            Vector3 goal = Reachable(future, SlotPoint(future, squadYaw, t));
            Vector3 toGoal = goal - t.Position;
            toGoal.y = 0f;
            float distance = toGoal.magnitude;
            float want;
            if (squadSpeed > .2f)
            {
                // Speed control against the slot around the squad's CURRENT position, along its motion.
                Vector3 forward = Quaternion.Euler(0f, squadYaw, 0f) * Vector3.forward;
                float ahead = Vector3.Dot(t.Position - slotNow, forward);
                want = squadSpeed * Mathf.Clamp(1f - .45f * ahead, .35f, 1.9f);
                if (distance > 3.5f) want = Mathf.Max(want, t.K.Run.Speed);
            }
            else
                want = distance > 3.5f ? t.K.Run.Speed : distance > .3f ? t.K.Walk.Speed : 0f;
            // A squad faster than the run clip (e.g. a speed upgrade) must not leave its troopers behind.
            want = Mathf.Min(want, distance * 2.6f, Mathf.Max(t.K.Run.Speed * 1.15f, squadSpeed * 1.3f));
            Vector3 desired = distance > .05f ? toGoal / distance * want : Vector3.zero;
            // Keep a little personal space.
            foreach (var other in troopers)
            {
                if (other == t || !other.Alive) continue;
                Vector3 away = t.Position - other.Position;
                away.y = 0f;
                float d = away.magnitude;
                if (d > .01f && d < 1.35f) desired += away / d * (1.35f - d) * 1.5f;
            }
            t.Velocity = Vector3.MoveTowards(t.Velocity, desired, 11f * dt);
        }

        // CoH "softening the shape": a slot inside a building is pulled back toward the squad centre, to the last
        // free point on the way (Recoil keeps the centre itself clear).
        private Vector3 Reachable(Vector3 centre, Vector3 slot)
        {
            if (blocked == null || !blocked(slot)) return slot;
            softened++;
            Vector3 best = centre;
            Vector3 step = slot - centre;
            for (int i = 1; i <= 8; i++)
            {
                Vector3 point = centre + step * (i / 8f);
                if (blocked(point)) break;
                best = point;
            }
            return best;
        }

        private void Play(Trooper t, Clip clip)
        {
            if (t.Current == clip) return;
            if (SquadLog.Enabled) Log($"trooper {troopers.IndexOf(t)} clip {t.Current?.Name ?? "-"} -> {clip?.Name} speed={t.Velocity.magnitude:0.00}");
            var set = t.K.Set;
            if (set.Parents != null)
            {
                t.Held = Blending(t) && !t.Unposed;
                if (t.Held)
                {
                    t.HeldRotation ??= new Quaternion[t.Parts.Length];
                    t.HeldOffset ??= new Vector3[t.Parts.Length];
                    for (int p = 0; p < t.Parts.Length; p++)
                    {
                        var parent = set.Parents[p] < 0 ? null : t.Parts[set.Parents[p]];
                        t.HeldRotation[p] = parent == null ? t.Parts[p].localRotation
                            : Quaternion.Inverse(parent.localRotation) * t.Parts[p].localRotation;
                        if (set.Slides[p])
                            t.HeldOffset[p] = Quaternion.Inverse(parent.localRotation) * (t.Parts[p].localPosition - parent.localPosition);
                    }
                    t.HeldPosition = t.Parts[0].localPosition;
                }
                t.BlendFor = BlendOf(t.K, t.Current, clip);
            }
            t.Previous = t.Current;
            t.PreviousTime = t.Time;
            t.BlendStart = clock;
            t.Current = clip;
            // Walk, run and walk-and-fire share the foot timing (cycle starts on the same foot): keep the phase.
            // From a standstill everybody starts on another step, or the squad marches in time (user 2026-12-22: "kaku").
            bool gait = IsGait(t, clip);
            t.Time = !gait ? 0f : IsGait(t, t.Previous) ? Phase(t.Previous, t.PreviousTime) * clip.Length
                : (float)random.NextDouble() * clip.Length;
            // The aim clip raises the gun from the idle pose. After firing it is up already: do not lower it first.
            if (clip == t.K.Aim && t.Previous != null
                && (t.Previous == t.K.Fire || t.Previous == t.K.Reload || t.Previous == t.K.WalkFire && t.K.WalkFire != t.K.Walk))
                t.Time = clip.Length;
            // A launcher's kick starts from the aimed pose at full strength; mixed in slowly it would be half gone.
            if (t.K.Rockets != null && clip == t.K.Fire && t.Previous == t.K.Aim)
                t.BlendFor = t.PreviousTime > t.K.Aim.Length - .02f ? 0f : .08f;
        }

        // How long one pose takes to become the next (models with a joint tree; the others keep BlendTime).
        private static float BlendOf(Kit k, Clip from, Clip to)
        {
            bool stood = from == k.Idle || from == k.Carry, stands = to == k.Idle || to == k.Carry;
            return stood && stands ? .6f : to == k.Fire || to == k.WalkFire ? .16f : stands ? .36f : stood ? .28f : BlendTime;
        }

        private bool Blending(Trooper t) => t.Previous != null && t.BlendStart >= 0f && clock - t.BlendStart < t.BlendFor;

        private static bool IsGait(Trooper t, Clip clip) => clip != null && (clip == t.K.Walk || clip == t.K.Run || clip == t.K.WalkFire);

        private static float Phase(Clip clip, float time) => clip.Length <= 0f ? 0f : Mathf.Repeat(time, clip.Length) / clip.Length;

        private bool covered;
        private Renderer[] skins;

        /// <summary>The squad's strategic icon hides it (far zoom): draw no troopers, keep their state running.</summary>
        internal void Cover(bool cover)
        {
            if (covered == cover) return;
            covered = cover;
            skins ??= GetComponentsInChildren<Renderer>(true);
            foreach (var skin in skins) if (skin != null) skin.forceRenderingOff = cover;
            if (!cover && crew == null) foreach (var t in troopers) if (t.Unposed && Drawn(t.Position)) ApplyPose(t);
        }

        private void Pose(Trooper t)
        {
            t.Unposed = covered || !Drawn(t.Position);
            if (!t.Unposed) { ApplyPose(t); return; }
            if (!Blending(t)) t.Previous = null;
        }

        private void ApplyPose(Trooper t)
        {
            using var marker = MarkPose.Auto();
            t.Unposed = false;
            if (crew != null) return;   // a crew keeps the pose it was last drawn in
            float blend = Blending(t) ? Mathf.Clamp01((clock - t.BlendStart) / t.BlendFor) : 1f;
            // Kick of a rifle fired on the move: the fire clip's own movement on top of the walk.
            float kick = t.Current == t.K.WalkFire && t.K.Fire != null && clock < t.KickUntil ? t.K.Fire.Length - (t.KickUntil - clock) : -1f;
            if (t.K.Set.Parents != null && (blend < 1f || kick >= 0f)) { ApplyJoints(t, blend, kick); return; }
            for (int p = 0; p < t.Parts.Length; p++)
            {
                var part = t.Parts[p];
                if (part == null) continue;
                Sample(t.Current, t.Time, p, out var position, out var rotation);
                if (blend < 1f)
                {
                    Sample(t.Previous, t.PreviousTime, p, out var before, out var turned);
                    float s = blend * blend * (3f - 2f * blend);
                    position = Vector3.Lerp(before, position, s);
                    rotation = Quaternion.Slerp(turned, rotation, s);
                }
                part.SetLocalPositionAndRotation(position, rotation);
            }
            if (blend >= 1f) t.Previous = null;
            Stow(t);
        }

        // A launcher shows the rockets it holds: the ones it has fired wait inside its housing until a reload brings them forward
        // again, along with the magazine and whatever the body is doing.
        private void Stow(Trooper t)
        {
            var k = t.K;
            if (k.Rockets == null) return;
            float full = k.Reload.Length, filling = float.IsNaN(t.ReloadAt) ? 0f : Mathf.Clamp(clock - t.ReloadAt, 0f, full);
            for (int i = 0; i < k.Rockets.Length; i++) Rail(t, k.Rockets[i], i < k.Rockets.Length - t.Loaded ? filling : full);
            Rail(t, k.Magazine, filling);
        }

        // Puts a piece of the launcher where the reload clip has it at that moment, on the launcher as it is held now.
        private static void Rail(Trooper t, int piece, float time)
        {
            Sample(t.K.Reload, time, t.K.Launcher, out var from, out var turn);
            Sample(t.K.Reload, time, piece, out var at, out var rotation);
            turn = t.Parts[t.K.Launcher].localRotation * Quaternion.Inverse(turn);
            t.Parts[piece].SetLocalPositionAndRotation(t.Parts[t.K.Launcher].localPosition + turn * (at - from), turn * rotation);
        }

        private static Quaternion[] jointNow = new Quaternion[32], jointBefore = new Quaternion[32], jointStill = new Quaternion[32],
            jointKick = new Quaternion[32], turned = new Quaternion[32];
        private static readonly Vector3[] placed = new Vector3[32], placedNow = new Vector3[32], placedBefore = new Vector3[32];

        // Two poses mixed joint by joint: limbs keep their length and the rifle stays in the hand while the pose changes.
        private void ApplyJoints(Trooper t, float blend, float kick)
        {
            var set = t.K.Set;
            float s = blend * blend * (3f - 2f * blend);
            for (int p = 0; p < t.Parts.Length; p++)
            {
                int parent = set.Parents[p];
                Sample(t.Current, t.Time, p, out var position, out jointNow[p]);
                placedNow[p] = position;
                Quaternion local = Hinge(jointNow, parent, p);
                if (blend < 1f)
                {
                    Quaternion old;
                    Vector3 before = t.HeldPosition;
                    if (t.Held) old = t.HeldRotation[p];
                    else { Sample(t.Previous, t.PreviousTime, p, out before, out jointBefore[p]); placedBefore[p] = before; old = Hinge(jointBefore, parent, p); }
                    local = Quaternion.Slerp(old, local, s);
                    if (parent < 0) position = Vector3.Lerp(before, position, s);
                }
                if (kick >= 0f)
                {
                    Sample(t.K.Fire, 0f, p, out _, out jointStill[p]);
                    Sample(t.K.Fire, kick, p, out _, out jointKick[p]);
                    if (set.Upper[p]) local *= Quaternion.Inverse(Hinge(jointStill, parent, p)) * Hinge(jointKick, parent, p);
                }
                Vector3 joint = set.Joint[p];
                if (set.Slides[p])
                {
                    joint = Seat(placedNow, jointNow, parent, p);
                    if (blend < 1f) joint = Vector3.Lerp(t.Held ? t.HeldOffset[p] : Seat(placedBefore, jointBefore, parent, p), joint, s);
                }
                turned[p] = parent < 0 ? local : turned[parent] * local;
                placed[p] = parent < 0 ? position : placed[parent] + turned[parent] * joint;
                t.Parts[p].SetLocalPositionAndRotation(placed[p], turned[p]);
            }
            if (blend >= 1f) { t.Previous = null; t.Held = false; }
            Stow(t);
        }

        // Where a piece sits on the one it hangs on.
        private static Vector3 Seat(Vector3[] at, Quaternion[] pose, int parent, int piece) =>
            Quaternion.Inverse(pose[parent]) * (at[piece] - at[parent]);

        private static Quaternion Hinge(Quaternion[] pose, int parent, int piece) =>
            parent < 0 ? pose[piece] : Quaternion.Inverse(pose[parent]) * pose[piece];

        private static void Sample(Clip clip, float time, int piece, out Vector3 position, out Quaternion rotation)
        {
            var positions = clip.Position[piece];
            var rotations = clip.Rotation[piece];
            float frame = (clip.Loop ? Mathf.Repeat(time, clip.Length) : Mathf.Min(time, clip.Length)) * clip.Fps;
            int a = Mathf.Clamp((int)frame, 0, clip.Frames - 1);
            int b = Mathf.Min(a + 1, clip.Frames - 1);
            float f = frame - a;
            position = Vector3.Lerp(positions[a], positions[b], f);
            rotation = Quaternion.Slerp(rotations[a], rotations[b], f);
        }

        // Test hook (MapEditorCheck "regu" stage).
        internal string Describe()
        {
            var text = new System.Text.StringBuilder($"[{roster ?? "-"}] ");
            if (crew != null) text.Append($"crew {crew.At.Front}{crew.At.Gunner}{crew.At.Third} raised {crew.At.Raised:0.00} ");
            foreach (var t in troopers)
                text.Append(t.Alive ? $"{t.Current?.Name}@{t.Velocity.magnitude:0.0} " : t.Shards != null ? "blown " : $"dead({t.Current?.Name}) ");
            return text.ToString();
        }

        /// <summary>Editor check: one trooper, its clip with the time in it, and its drawn pieces.</summary>
        internal (bool Alive, string Clip, float Time, bool Mixed, bool Blown, Transform Root, Transform[] Parts, string[] Names) TestTrooper(int index)
        {
            var t = troopers[index];
            return (t.Alive, t.Current?.Name, t.Time, Blending(t) || t.Current == t.K.WalkFire && clock < t.KickUntil, t.Shards != null, t.Root, t.Parts, t.K.Set.Pieces);
        }

        internal int TestCount => troopers.Count;
        internal int TestStanding { get { int n = 0; foreach (var t in troopers) if (t.Alive && t.Root.gameObject.activeSelf) n++; return n; } }

        /// <summary>Editor check: rockets in the launcher (-1 = no launcher), pointing at a target, seconds into the reload clip
        /// (negative = not reloading), the muzzle of each tube, the rear nozzle and the clock.</summary>
        internal (int Loaded, bool Aims, float Reload, Transform[] Tubes, Transform Vent, float Clock) TestMagazine(int index)
        {
            var t = troopers[index];
            return (t.K.Rockets == null ? -1 : t.Loaded, t.Aims, float.IsNaN(t.ReloadAt) ? -1f : clock - t.ReloadAt, t.Tubes, t.Vent, clock);
        }
    }
}
