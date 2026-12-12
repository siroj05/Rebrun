using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Random = System.Random;

namespace Rts.Ui
{
    /// <summary>
    /// Infantry squad drawn around ONE Recoil unit (user 2026-12-12: squads like Company of Heroes). Recoil simulates
    /// the squad as a single unit; this component draws its troopers and moves them in formation, following
    /// "Company of Heroes Squad Formations Explained" (Chris Jurney, AI Game Programming Wisdom 4, 2.1):
    /// - each trooper heads for its slot offset from where the squad will be about a second ahead (the Recoil unit is
    ///   the virtual leader), rotated by that future heading;
    /// - speed control: ahead of its current slot (along the squad's motion) it slows, behind it speeds up;
    /// - a personal drift moves every slot a little so the shape never looks drilled.
    /// Clips come from the Blender demo (Resources/Faction2/Squads/&lt;model&gt;.json, model-space piece poses). Walk and
    /// run advance by the distance actually travelled divided by the clip's own speed, so planted feet never slide.
    /// Troopers die one by one as the unit loses health.
    /// </summary>
    internal sealed class SquadTroopers : MonoBehaviour
    {
        private const float Predict = 1.1f, BlendTime = .22f, CorpseTime = 9f, SinkTime = 2.5f;

        [Serializable] private sealed class ClipPieceData { public string name; public float[] pos, fwd, up; }
        [Serializable] private sealed class ClipData
        {
            public string name; public int frames; public float fps, speed, stride; public bool loop;
            public ClipPieceData[] pieces;
        }
        [Serializable] private sealed class ClipFile { public ClipData[] clips; }

        private sealed class Clip
        {
            internal string Name;
            internal int Frames;
            internal float Fps, Speed;
            internal bool Loop;
            internal Vector3[][] Position;      // [piece][frame], model space
            internal Quaternion[][] Rotation;
            internal float Length => (Frames - 1) / Fps;
        }

        private sealed class ClipSet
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
            internal Transform[] Parts;
            internal Vector3 Slot, Position, Velocity;
            internal Vector2 Drift, DriftGoal;
            internal float Yaw, NextDrift, FireYaw, FireUntil, HitUntil, DiedAt = -1f;
            internal float KickUntil;              // own round: one fire-clip kick (FireUntil is the squad's combat stance)
            internal float RecoilYaw = float.NaN;  // facing from Tools/recoil_regu.lua (degrees); NaN until known
            internal int Shots, Kicks, Tracers;    // per status window: rounds from this barrel, kicks played, tracers drawn
            internal Clip Current, Previous;
            internal float Time, PreviousTime, BlendStart = -1f;
            internal bool Alive = true;
        }

        // Wedge for any squad size (metres, x right, z forward): rows of 1, 2, 3, ... troopers, the squad leader alone
        // in front, each row wider and further back; a last, unfinished row is centred. Losses come from the back
        // rows first, the leader last.
        private const float Spacing = 2.6f, RowDepth = 2.1f;

        internal static Vector3[] Slots(int count)
        {
            var slots = new Vector3[Mathf.Max(1, count)];
            int index = 0;
            for (int row = 0; index < slots.Length; row++)
            {
                int inRow = Mathf.Min(row + 1, slots.Length - index);
                for (int k = 0; k < inRow; k++)
                    slots[index++] = new Vector3((k - (inRow - 1) * .5f) * Spacing, 0f, -row * RowDepth);
            }
            // Centre the shape on the unit.
            Vector3 mean = Vector3.zero;
            foreach (var slot in slots) mean += slot;
            mean /= slots.Length;
            for (int i = 0; i < slots.Length; i++) slots[i] -= new Vector3(0f, 0f, mean.z);
            return slots;
        }

        /// <summary>Ground area of the formation: centre (x, z) and size, for the click box and the ring.</summary>
        internal static Rect Footprint(int count)
        {
            var slots = Slots(count);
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
        private Func<Vector3, float> surface;
        private Func<Vector3, bool> blocked;
        private Vector3 lastAnchor, squadVelocity;
        private float heading, clock, lastHp = -1f;
        private string roster;
        private int salvo, softened;
        private float lastShot = -10f, nextStatus;
        private bool orphaned, started, wasHidden;

        /// <summary>Recoil unit id, for the squad log (SquadLog).</summary>
        internal int UnitId { get; set; }

        private void Log(string text) => SquadLog.Write($"squad {UnitId} {text}");

        /// <summary>Set while the unit is still being built (the troopers appear when it is done).</summary>
        internal bool Hidden { get; set; }
        private Random random;

        /// <summary>Squad model key (Resources/Faction2/Squads/&lt;key with dashes&gt;.json) or null if it has no clips.</summary>
        internal static bool HasClips(string key) => Resources.Load<TextAsset>(Path(key)) != null;

        private static string Path(string key) => "Faction2/Squads/" + key.Replace('_', '-');

        /// <summary>One model key and prefab per slot (mixed squads: user 2026-12-12). Slot order = formation order.</summary>
        internal bool Configure(string[] slotKeys, GameObject[] slotPrefabs, Transform unitModel, Func<Vector3, float> ground,
            Func<Vector3, bool> obstacle, MaterialPropertyBlock team, int seed)
        {
            int size = slotKeys.Length;
            var slots = Slots(size);
            blocked = obstacle;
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
                    foreach (var renderer in body.GetComponentsInChildren<MeshRenderer>()) renderer.SetPropertyBlock(team);
                var trooper = new Trooper
                {
                    K = kit, Root = body.transform, Slot = slots[i], Parts = new Transform[kit.Set.Pieces.Length],
                    Muzzle = body.transform.Find("moncong"),
                    Drift = Jitter(.45f), NextDrift = (float)random.NextDouble() * 3f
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
            var result = new Merged { Mesh = merged, Bones = bones.ToArray(), Materials = order.ToArray(), Shadows = shadows };
            return MergedCache[prefab] = result;
        }

        private static bool Skin(GameObject body, GameObject prefab, MaterialPropertyBlock team)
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
            skin.sharedMaterials = merged.Materials;
            skin.shadowCastingMode = merged.Shadows;
            skin.quality = SkinQuality.Bone1;
            skin.updateWhenOffscreen = false;
            var b = merged.Mesh.bounds;
            skin.localBounds = new Bounds(b.center, b.size + Vector3.one * 2f);   // clips swing pieces outside the rest pose
            skin.SetPropertyBlock(team);
            foreach (var renderer in body.GetComponentsInChildren<MeshRenderer>(true)) renderer.enabled = false;
            return true;
        }

        private static IEnumerable<string> Enumerable(Vector3[] slots, string[] keys)
        {
            for (int i = 0; i < slots.Length; i++) yield return $"{i}:{keys[i]}({slots[i].x:0.0},{slots[i].z:0.0})";
        }

        private static ClipSet Load(string key)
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
            var parts = steps.Split(',');
            for (int i = 0; i < parts.Length && i < troopers.Count; i++)
                if (int.TryParse(parts[i], out int step)) troopers[i].RecoilYaw = step * 3f;
        }

        internal void Roster(string digits)
        {
            if (digits == roster) return;
            Log($"roster {roster ?? "-"} -> {digits}");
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
                if (now <= 0) Kill(trooper);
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
            if (maxHp <= 0f) return;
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

        private void Kill(Trooper trooper)
        {
            int alive = 0;
            foreach (var t in troopers) if (t.Alive) alive++;
            Log($"trooper {troopers.IndexOf(trooper)} dies at ({trooper.Position.x:0.0},{trooper.Position.z:0.0}), {alive - 1} left");
            trooper.Alive = false;
            trooper.DiedAt = clock;
            trooper.Velocity = Vector3.zero;
            Play(trooper, random.Next(2) == 0 ? trooper.K.DeathA : trooper.K.DeathB);
        }

        // A fallen trooper rejoins (healed at a Command Core, Tools/recoil_regu.lua): same type, on its slot.
        private void Revive(Trooper trooper, int index)
        {
            trooper.Alive = true;
            trooper.DiedAt = -1f;
            trooper.Velocity = Vector3.zero;
            trooper.FireUntil = trooper.HitUntil = 0f;
            if (anchor != null) trooper.Position = SlotPoint(anchor.position, heading, trooper);
            trooper.Yaw = heading;
            trooper.Previous = null;
            trooper.Current = trooper.K.Idle;
            trooper.Time = 0f;
            trooper.Root.gameObject.SetActive(true);
            Log($"trooper {index} ({trooper.K.Key}) rejoins at ({trooper.Position.x:0.0},{trooper.Position.z:0.0})");
        }

        /// <summary>One shot of the squad's stream. Recoil fires it from the shooting trooper's formation slot
        /// (Tools/recoil_regu.lua), so the shooter is the living trooper nearest <paramref name="source"/>.
        /// Returns its muzzle.</summary>
        internal bool Shot(Vector3 direction, Vector3 source, out Vector3 muzzle) => Shot(direction, source, out muzzle, out _);

        internal bool Shot(Vector3 direction, Vector3 source, out Vector3 muzzle, out int trooperIndex)
        {
            muzzle = default;
            trooperIndex = -1;
            if (clock - lastShot > .5f) salvo++;
            lastShot = clock;
            Trooper shooter = null;
            float best = float.MaxValue;
            foreach (var t in troopers)
            {
                if (!t.Alive) continue;
                float d = (Flat(t.Position) - Flat(source)).sqrMagnitude;
                if (d < best) { best = d; shooter = t; }
            }
            if (shooter == null) { Log("shot with no living trooper"); return false; }
            float yaw = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
            // Everyone holds the aim stance; only the shooter turns to its line of fire and kicks, once per round
            // (user 2026-12-12: all troopers shook while one round came out).
            foreach (var t in troopers)
                if (t.Alive) { if (clock >= t.FireUntil) t.FireYaw = t.Yaw; t.FireUntil = clock + 1.6f; }
            shooter.FireYaw = yaw;
            shooter.Shots++;
            if (shooter.K.Fire != null)
            {
                shooter.KickUntil = clock + shooter.K.Fire.Length;
                if (shooter.Current == shooter.K.Fire) { shooter.Time = 0f; shooter.Kicks++; }   // restart: the next kick
            }
            trooperIndex = troopers.IndexOf(shooter);
            muzzle = shooter.Muzzle != null ? shooter.Muzzle.position : shooter.Root.position + Vector3.up * 1.4f;
            Log($"shot stream={salvo} trooper={troopers.IndexOf(shooter)} yaw={yaw:0} recoilStart=({source.x:0.0},{source.z:0.0}) " +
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

        private void LateUpdate()
        {
            TestTime.Start();
            try { Step(); }
            finally { TestTime.Stop(); }
        }

        private void Step()
        {
            float dt = Mathf.Min(.1f, Time.deltaTime);
            if (dt <= 0f) return;
            clock += dt;
            if (anchor == null && !orphaned)
            {
                // The Recoil unit is gone: the survivors fall, the bodies stay a while, then the squad is removed.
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
            foreach (var t in troopers) t.Root.gameObject.SetActive(shown || !t.Alive);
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
            heading = Mathf.MoveTowardsAngle(heading, target, 160f * dt);
            Vector3 future = centre + squadVelocity * Predict;
            foreach (var t in troopers) Present(t, dt, future, speed, heading);
            if (clock >= nextStatus) { nextStatus = clock + 2f; Status(centre, speed); }
        }

        // Every 2 s: squad speed/heading and, per trooper, clip, speed and distance from its slot.
        private void Status(Vector3 centre, float speed)
        {
            var text = new System.Text.StringBuilder();
            float worst = 0f, spread = 0f;
            int alive = 0;
            for (int i = 0; i < troopers.Count; i++)
            {
                var t = troopers[i];
                if (!t.Alive) { text.Append($" {i}:dead"); continue; }
                alive++;
                float off = Vector3.Distance(Flat(t.Position), Flat(SlotPoint(centre, heading, t)));
                worst = Mathf.Max(worst, off);
                spread = Mathf.Max(spread, Vector3.Distance(Flat(t.Position), Flat(centre)));
                text.Append($" {i}:{t.Current?.Name}@{t.Velocity.magnitude:0.0}/off{off:0.0}/shots{t.Shots}/kicks{t.Kicks}/tracers{t.Tracers}" +
                            (t.Shots != t.Tracers ? "!" : ""));
                t.Shots = t.Kicks = t.Tracers = 0;
            }
            Log($"status alive={alive}/{troopers.Count} roster={roster ?? "-"} at=({centre.x:0},{centre.z:0}) speed={speed:0.0} " +
                $"heading={heading:0} spread={spread:0.0}m worstSlot={worst:0.0}m softened={softened}{(Hidden ? " hidden" : "")} |{text}");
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

            // Drift: a slowly wandering personal offset (CoH "personal drift").
            if (clock > t.NextDrift)
            {
                t.DriftGoal = Jitter(.55f);
                t.NextDrift = clock + 2f + (float)random.NextDouble() * 3f;
            }
            t.Drift = Vector2.MoveTowards(t.Drift, t.DriftGoal, .25f * dt);

            Vector3 goal = Reachable(future, SlotPoint(future, squadYaw, t));
            Vector3 toGoal = goal - t.Position;
            toGoal.y = 0f;
            float distance = toGoal.magnitude;
            float want;
            if (squadSpeed > .2f)
            {
                // Speed control against the slot around the squad's CURRENT position, along its motion.
                Vector3 forward = Quaternion.Euler(0f, squadYaw, 0f) * Vector3.forward;
                float ahead = Vector3.Dot(t.Position - SlotPoint(anchor.position, squadYaw, t), forward);
                want = squadSpeed * Mathf.Clamp(1f - .45f * ahead, .35f, 1.9f);
                if (distance > 5f) want = Mathf.Max(want, t.K.Run.Speed);
            }
            else
                want = distance > 4f ? t.K.Run.Speed : distance > .35f ? t.K.Walk.Speed : 0f;
            want = Mathf.Min(want, distance * 2.2f, t.K.Run.Speed * 1.05f);
            Vector3 desired = distance > .05f ? toGoal / distance * want : Vector3.zero;
            // Keep a little personal space.
            foreach (var other in troopers)
            {
                if (other == t || !other.Alive) continue;
                Vector3 away = t.Position - other.Position;
                away.y = 0f;
                float d = away.magnitude;
                if (d > .01f && d < 1.4f) desired += away / d * (1.4f - d) * 1.5f;
            }
            t.Velocity = Vector3.MoveTowards(t.Velocity, desired, 5f * dt);
            Vector3 step = t.Velocity * dt;
            t.Position += step;
            float moving = t.Velocity.magnitude;

            bool firing = clock < t.FireUntil;
            float face = firing ? t.FireYaw : moving > .25f ? Mathf.Atan2(t.Velocity.x, t.Velocity.z) * Mathf.Rad2Deg : t.Yaw;
            if (!firing && moving <= .25f && squadSpeed <= .2f) face = Mathf.MoveTowardsAngle(t.Yaw, squadYaw, 40f * dt);
            if (!float.IsNaN(t.RecoilYaw)) face = t.RecoilYaw;   // Recoil decides where each barrel points
            t.Yaw = Mathf.MoveTowardsAngle(t.Yaw, face, (float.IsNaN(t.RecoilYaw) ? (firing ? 300f : 220f) : 450f) * dt);

            // Clip choice: locomotion advances by distance, everything else by time.
            Clip clip;
            // The squad moves at the run speed by default (user 2026-12-12); slower catch-up steps walk, and only a
            // walking trooper fires on the move (walk_fire).
            var k = t.K;
            bool fast = moving > (k.Walk.Speed + k.Run.Speed) * .5f;
            if (moving > .25f) clip = fast ? k.Run : firing ? k.WalkFire : k.Walk;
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
            Log($"trooper {troopers.IndexOf(t)} clip {t.Current?.Name ?? "-"} -> {clip?.Name} speed={t.Velocity.magnitude:0.00}");
            t.Previous = t.Current;
            t.PreviousTime = t.Time;
            t.BlendStart = clock;
            t.Current = clip;
            // Walk, run and walk-and-fire share the foot timing (cycle starts on the same foot): keep the phase.
            bool gait = IsGait(t, clip) && IsGait(t, t.Previous);
            t.Time = gait ? Phase(t.Previous, t.PreviousTime) * clip.Length : 0f;
        }

        private static bool IsGait(Trooper t, Clip clip) => clip != null && (clip == t.K.Walk || clip == t.K.Run || clip == t.K.WalkFire);

        private static float Phase(Clip clip, float time) => clip.Length <= 0f ? 0f : Mathf.Repeat(time, clip.Length) / clip.Length;

        private void Pose(Trooper t)
        {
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
