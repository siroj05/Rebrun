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
    /// Troopers die one by one as the unit loses health.
    /// </summary>
    internal sealed class SquadTroopers : MonoBehaviour
    {
        private const float Predict = .45f, BlendTime = .22f, CorpseTime = 9f, SinkTime = 2.5f;

        [Serializable] private sealed class ClipPieceData { public string name; public float[] pos, fwd, up; }
        [Serializable] private sealed class ClipData
        {
            public string name; public int frames; public float fps, speed, stride; public bool loop;
            public ClipPieceData[] pieces;
        }
        [Serializable] private sealed class ClipFile { public ClipData[] clips; }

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
        }

        // One trooper type's clips (Resources/Faction2/Squads/<model>.json).
        private sealed class Kit
        {
            internal string Key;
            internal ClipSet Set;
            internal Clip Idle, Walk, Run, Aim, Fire, WalkFire, Hit, DeathA, DeathB;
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
        private Action<Vector3, int> onTrooperKilled;
        private Vector3 lastAnchor, squadVelocity;
        private float heading, clock, lastHp = -1f;
        private string roster, facing;
        private int salvo, softened;
        private float lastShot = -10f, nextStatus, statusReal;
        private bool orphaned, started, wasHidden;

        /// <summary>Recoil unit id, for the squad log (SquadLog).</summary>
        internal int UnitId { get; set; }

        private void Log(string text) => SquadLog.Write($"squad {UnitId} {text}");

        /// <summary>Set while the unit is still being built (the troopers appear when it is done).</summary>
        internal bool Hidden { get; set; }

        /// <summary>Test hook: every trooper's drawn position, NaN for the fallen.</summary>
        internal Vector3[] TestPositions() =>
            troopers.ConvertAll(t => t.Alive ? t.Position : new Vector3(float.NaN, 0f, float.NaN)).ToArray();

        private float bodySize = 1f;   // Elite troopers are 1.5x taller (customParams.regu_lebar)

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
            Func<Vector3, bool> obstacle, Func<Material, Material> team, int seed, Action<Vector3, int> killed = null,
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
                    Fire = Get("fire"), Hit = Get("hit"), DeathA = Get("death_a")
                };
                kit.WalkFire = Get("walk_fire") ?? kit.Walk;
                kit.DeathB = Get("death_b") ?? kit.DeathA;
                if (kit.Idle == null || kit.Walk == null || kit.Run == null || kit.DeathA == null)
                {
                    Log($"configure FAILED: {key} lacks idle/walk/run/death_a");
                    return false;
                }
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
                if (!Skin(body, slotPrefabs[i], team))
                    foreach (var renderer in body.GetComponentsInChildren<MeshRenderer>())
                        renderer.sharedMaterials = Array.ConvertAll(renderer.sharedMaterials, m => team(m));
                var trooper = new Trooper
                {
                    K = kit, Root = body.transform, Slot = slots[i], Parts = new Transform[kit.Set.Pieces.Length],
                    Muzzle = body.transform.Find("moncong"), Muzzle2 = body.transform.Find("moncong_2"),
                    Drift = Jitter(.22f), NextDrift = (float)random.NextDouble() * 3f
                };
                for (int part = 0; part < kit.Set.Pieces.Length; part++) trooper.Parts[part] = body.transform.Find(kit.Set.Pieces[part]);
                trooper.Position = SlotPoint(unitModel.position, heading, trooper);
                trooper.Yaw = heading;
                trooper.Current = kit.Idle;
                trooper.Time = (float)random.NextDouble() * kit.Idle.Length;   // troopers never breathe in step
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

        private static bool Skin(GameObject body, GameObject prefab, Func<Material, Material> team)
        {
            var merged = Merge(prefab);
            if (merged == null) return false;
            var root = body.transform;
            var bones = new Transform[merged.Bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                bones[i] = merged.Bones[i].Length == 0 ? root : root.Find(merged.Bones[i]);
                if (bones[i] == null) return false;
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
            return true;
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
            Log($"trooper {index} already dead when seen: removed without a fall");
            trooper.Alive = false;
            trooper.DiedAt = clock - CorpseTime - SinkTime - 1f;
            trooper.Velocity = Vector3.zero;
            trooper.Root.gameObject.SetActive(false);
        }

        private void Kill(Trooper trooper)
        {
            int alive = 0;
            foreach (var t in troopers) if (t.Alive) alive++;
            int idx = troopers.IndexOf(trooper);
            Log($"trooper {idx} dies at ({trooper.Position.x:0.0},{trooper.Position.z:0.0}), {alive - 1} left");
            trooper.Alive = false;
            trooper.DiedAt = clock;
            trooper.Velocity = Vector3.zero;
            if (!Hidden && surface != null)
                onTrooperKilled?.Invoke(new Vector3(trooper.Position.x, surface(trooper.Position), trooper.Position.z), UnitId * 31 + idx);
            Play(trooper, random.Next(2) == 0 ? trooper.K.DeathA : trooper.K.DeathB);
        }

        // A fallen trooper rejoins (healed at a Command Core, Tools/recoil_regu.lua): same type, on its slot.
        private void Revive(Trooper trooper, int index)
        {
            trooper.Alive = true;
            trooper.DiedAt = -1f;
            trooper.Velocity = Vector3.zero;
            trooper.FireUntil = trooper.HitUntil = 0f;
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

        internal bool Shot(Vector3 direction, Vector3 source, out Vector3 muzzle, out int trooperIndex, int explicitSlot = -1)
        {
            muzzle = default;
            trooperIndex = -1;
            if (clock - lastShot > .5f) salvo++;
            lastShot = clock;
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
            muzzle = barrel != null ? barrel.position : shooter.Root.position + Vector3.up * 1.4f;
            if (SquadLog.Enabled) Log($"shot stream={salvo} trooper={trooperIndex}({(explicitSlot >= 0 ? "exact" : "near")}) yaw={yaw:0} recoilStart=({source.x:0.0},{source.z:0.0}) " +
                $"trooperOff={Mathf.Sqrt(best):0.00}m muzzle=({muzzle.x:0.0},{muzzle.y:0.0},{muzzle.z:0.0}) clip={shooter.Current?.Name}" +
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
                // The Recoil unit is gone: the survivors fall, the bodies stay a while, then the squad is removed.
                if (Hidden) { Destroy(gameObject); return; }
                orphaned = true;
                Log("unit gone: survivors fall");
                foreach (var t in troopers) if (t.Alive) Kill(t);
            }
            if (orphaned)
            {
                bool any = false;
                foreach (var t in troopers) any |= Present(t, dt, Vector3.zero, 0f, 0f);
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
            foreach (var t in troopers) Present(t, dt, future, speed, heading);
            if (SquadLog.Enabled && statusReal >= nextStatus) { nextStatus = statusReal + 2f; Status(centre, speed); }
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
                Vector3 expected = hasOffsets ? centre + Vector3.Lerp(t.PreviousOffset, t.Offset, Blend)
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
                t.Time += dt;
                Pose(t);
                t.Root.position = new Vector3(t.Position.x, surface(t.Position) - sink, t.Position.z);
                return true;
            }

            Vector3 step;
            if (hasOffsets)
            {
                var next = anchor.position + Vector3.Lerp(t.PreviousOffset, t.Offset, Blend);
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
            else if (firing) clip = clock < t.KickUntil && k.Fire != null ? k.Fire : k.Aim ?? k.Idle;
            else clip = k.Idle;
            if (clip == null) clip = k.Idle;
            if (clip != t.Current)
            {
                if (clip == k.Fire) t.Kicks++;
                Play(t, clip);
            }
            float travelled = new Vector3(step.x, 0f, step.z).magnitude;
            t.Time += clip.Speed > 0f ? travelled / clip.Speed : dt;
            if (t.PreviousTime >= 0f) t.PreviousTime += dt;

            t.Root.SetPositionAndRotation(new Vector3(t.Position.x, surface(t.Position), t.Position.z),
                Quaternion.Euler(0f, t.Yaw, 0f));
            Pose(t);
            return true;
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
            t.Previous = t.Current;
            t.PreviousTime = t.Time;
            t.BlendStart = clock;
            t.Current = clip;
            // Walk, run and walk-and-fire share the foot timing (cycle starts on the same foot): keep the phase.
            // From a standstill everybody starts on another step, or the squad marches in time (user 2026-12-22: "kaku").
            bool gait = IsGait(t, clip);
            t.Time = !gait ? 0f : IsGait(t, t.Previous) ? Phase(t.Previous, t.PreviousTime) * clip.Length
                : (float)random.NextDouble() * clip.Length;
        }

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
            if (!cover) foreach (var t in troopers) if (t.Unposed && Drawn(t.Position)) ApplyPose(t);
        }

        private void Pose(Trooper t)
        {
            t.Unposed = covered || !Drawn(t.Position);
            if (!t.Unposed) { ApplyPose(t); return; }
            if (t.Previous != null && (t.BlendStart < 0f || clock - t.BlendStart >= BlendTime)) t.Previous = null;
        }

        private void ApplyPose(Trooper t)
        {
            using var marker = MarkPose.Auto();
            t.Unposed = false;
            float blend = t.Previous == null || t.BlendStart < 0f ? 1f : Mathf.Clamp01((clock - t.BlendStart) / BlendTime);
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
        }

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
            foreach (var t in troopers)
                text.Append(t.Alive ? $"{t.Current?.Name}@{t.Velocity.magnitude:0.0} " : $"dead({t.Current?.Name}) ");
            return text.ToString();
        }
    }
}
