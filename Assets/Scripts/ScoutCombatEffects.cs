using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Random = System.Random;

namespace Rts.Ui
{
    // F1 pengintai only. The smoke is a camera-facing bake, the flying parts are 3D and share
    // the actual scout material. All instances run on the combat clock, including in pause.
    internal sealed partial class CombatEffects
    {
        private Material scoutBlast, scoutMark;
        private Mesh dent;
        private AudioClip scoutHitClip, scoutBoomClip;
        private readonly List<AudioSource> scoutVoices = new();
        private float nextScoutHitSound;
        private readonly Dictionary<Mesh, (Vector3[] points, int[] triangles)> scoutGeometry = new();
        private readonly (Transform part, Vector3 point, Vector3 normal, float size)[] dents = new (Transform, Vector3, Vector3, float)[48];
        private int dentIndex;
        private struct PoseSample
        {
            internal Vector3 Position;
            internal Quaternion Rotation;
            internal float Scale;
        }
        private sealed class FlyingPiece
        {
            internal Mesh Mesh;
            internal PoseSample[] Poses;
        }
        private sealed class Breakup
        {
            internal MeshRenderer[] Parts;
            internal Vector3 Origin;
            internal Quaternion Rotation, Turret;
            internal float Born;
            internal Material Material;
            internal readonly MaterialPropertyBlock Paint = new();
        }
        private FlyingPiece[] scoutPieces;
        private readonly List<Breakup> breakups = new();
#if UNITY_EDITOR
        internal int ScoutHits, ScoutDeaths, ScoutDrawn;
        internal float ScoutAge = -1f;
        internal Vector3 ScoutContact;
#endif
        private void InitializeScoutFx()
        {
            scoutBlast = AtlasMaterial("scout-hancur", 8, 8);
            scoutHitClip = Resources.Load<AudioClip>(Assets + "scout-hit");
            scoutBoomClip = Resources.Load<AudioClip>(Assets + "scout-boom");
            CreateSparkMesh();

            scoutMark = MaterialOf(0);
            var verts = new Vector3[13];
            var colors = new Color[13];
            var indices = new int[36];
            colors[0] = new Color(.022f, .014f, .008f, 1f);
            for (int i = 0; i < 12; ++i)
            {
                float a = Mathf.PI * i / 6f;
                verts[i+1] = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * (i % 2 == 0 ? .76f : 1f);
                colors[i+1] = new Color(.068f, .042f, .025f, .68f);
                indices[i*3+1] = i+1;
                indices[i*3+2] = 1+(i+1)%12;
            }
            dent = MeshOf("Scout impact scorch", verts, indices);
            dent.colors = colors;

            var data = Resources.Load<TextAsset>(Assets + "scout-pecahan");
            if (data == null || scoutBlast.mainTexture == null)
            {
                Debug.LogWarning("Scout bake missing, using standard vehicle death.");
                return;
            }
            using var reader = new BinaryReader(new MemoryStream(data.bytes));
            if (reader.ReadInt32() != 1) return;
            Vector3 Vector() => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            scoutPieces = new FlyingPiece[reader.ReadInt32()];
            for (int i = 0; i < scoutPieces.Length; ++i)
            {
                var samples = new PoseSample[reader.ReadInt32()];
                var points = new Vector3[reader.ReadInt32()];
                var normals = new Vector3[points.Length];
                var uv = new Vector2[points.Length];
                var tris = new int[reader.ReadInt32()];
                for (int k = 0; k < samples.Length; ++k)
                {
                    samples[k].Position = Vector();
                    samples[k].Rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    samples[k].Scale = reader.ReadSingle();
                }
                for (int v = 0; v < points.Length; ++v)
                {
                    points[v] = Vector();
                    normals[v] = Vector();
                    uv[v] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                }
                for (int k = 0; k < tris.Length; ++k) tris[k] = reader.ReadUInt16();
                var mesh = Own(new Mesh { name = "Scout fragment " + i, vertices = points, normals = normals, uv = uv, triangles = tris });
                mesh.UploadMeshData(true);
                scoutPieces[i] = new FlyingPiece { Mesh = mesh, Poses = samples };
            }
        }

        // Recoil reports contact with its simplified hull. Find the first triangle along the
        // incoming ray on the moving Unity model without adding colliders to gameplay layers.
        private Transform Strike(Dictionary<string, Transform> parts, Vector3 direction, ref Vector3 point, ref Vector3 normal)
        {
            Vector3 start = point - 8f * direction;
            float closest = 11f;
            Transform surface = null;
            foreach (var part in parts.Values)
            {
                if (!part.gameObject.activeInHierarchy || !part.TryGetComponent<MeshRenderer>(out var renderer)
                    || !renderer.enabled || !part.TryGetComponent<MeshFilter>(out var filter)) continue;
                var ray = new Ray(part.InverseTransformPoint(start), part.InverseTransformDirection(direction));
                Mesh mesh = filter.sharedMesh;
                if (!mesh.bounds.IntersectRay(ray, out float entry) || entry >= closest) continue;
                if (!scoutGeometry.TryGetValue(mesh, out var geo))
                    scoutGeometry.Add(mesh, geo = (mesh.vertices, mesh.triangles));
                for (int i = 0; i < geo.triangles.Length; i += 3)
                {
                    Vector3 a = geo.points[geo.triangles[i]];
                    Vector3 e1 = geo.points[geo.triangles[i+1]] - a, e2 = geo.points[geo.triangles[i+2]] - a;
                    Vector3 h = Vector3.Cross(ray.direction, e2);
                    float det = Vector3.Dot(e1, h);
                    if (Mathf.Abs(det) < 1e-7f) continue;
                    Vector3 delta = ray.origin - a;
                    float u = Vector3.Dot(delta, h) / det;
                    if (u < 0f || u > 1f) continue;
                    Vector3 q = Vector3.Cross(delta, e1);
                    float v = Vector3.Dot(ray.direction, q) / det;
                    if (v < 0f || u + v > 1f) continue;
                    float t = Vector3.Dot(e2, q) / det;
                    if (t <= 0f || t >= closest) continue;
                    closest = t;
                    surface = part;
                    normal = part.TransformDirection(Vector3.Cross(e1, e2).normalized) * Mathf.Sign(det);
                }
            }
            if (surface != null) point = start + direction * closest;
            return surface;
        }

        private void ScoutHit(Dictionary<string, Transform> parts, ref Vector3 point, Vector3 incoming, Vector3 normal, float scale, Random r)
        {
            var part = Strike(parts, incoming, ref point, ref normal);
            if (part == null && parts.TryGetValue("badan", out var hull))
            {
                // A glancing hit can lie outside the render mesh, even with the correct impact ID.
                Vector3 toHull = hull.position + Vector3.up * 1.25f - point;
                if (toHull.sqrMagnitude > .01f) part = Strike(parts, toHull.normalized, ref point, ref normal);
            }
            if (part != null)
                dents[dentIndex++ % dents.Length] = (part, part.InverseTransformPoint(point), part.InverseTransformDirection(normal), .14f * scale);
            Vector3 origin = point + normal * .045f;
            Vector3 reflection = Vector3.Reflect(incoming, normal);
            float power = Mathf.Clamp(scale * 1.26f, .82f, 1.45f);
            IlluminateBazooka(origin + normal * .32f, 27f * power, 5f * power, .165f, new Color(1f, .51f, .12f));
            Emit(fire, origin, normal * .56f, .44f * power, .125f, new Color(1,.74f,.27f));
            int count = Mathf.RoundToInt(64 * power);
            for (int i = 0; i < count; ++i)
            {
                Vector3 d = Direction(r, -1f);
                if (i % 3 == 0) d += reflection * .86f;
                if (Vector3.Dot(d, normal) < 0f) d = Vector3.Reflect(d, normal);
                d = (d + normal * .13f + Vector3.up * .09f).normalized;
                float velocity = Range(r, 4f, 20f) * power;
                AddSpark(r, origin, d * velocity, power);
            }
            for (int i = 0; i < 4; ++i)
                Emit(cloud, origin, normal * Range(r, .4f, 1.2f) + Wind * .67f, .39f * power,
                    Range(r, .4f, .79f), WithAlpha(BlackSmoke, .52f));
            if (clock >= nextScoutHitSound)
            {
                ScoutSound(scoutHitClip, point, .37f);
                nextScoutHitSound = clock + .072f;
            }
#if UNITY_EDITOR
            ScoutHits++;
            ScoutContact = point;
#endif
        }

        // One part of a dying unit, captured at the moment of death (the unit object may already be gone).
        internal readonly struct PoseMesh
        {
            internal readonly Mesh Mesh;
            internal readonly Material Material;
            internal readonly Vector3 Position, Scale;
            internal readonly Quaternion Rotation;
            internal readonly float Extent;
            internal PoseMesh(MeshRenderer renderer, Mesh mesh)
            {
                Mesh = mesh;
                Material = renderer.sharedMaterial;
                Position = renderer.bounds.center;
                Rotation = renderer.transform.rotation;
                Scale = renderer.transform.lossyScale;
                Extent = renderer.bounds.extents.magnitude;
                // Spin about the bounds centre, not the pivot: store the pivot offset in the rotation frame.
                Pivot = Quaternion.Inverse(Rotation) * (renderer.transform.position - Position);
            }
            internal readonly Vector3 Pivot;
        }

        // Scout F1 death, now for every vehicle and robot (user 2026-12-19: "terapin di semua unit"). Size is the
        // unit's width relative to the 5.9 m scout; the pengintai keeps its baked Blender breakup, the others
        // throw their own parts (turret, barrel, wheels, limbs) while the hull vanishes in the fireball.
        internal readonly struct ScoutPose
        {
            internal readonly Vector3 Position;
            internal readonly Quaternion Facing, Turret;
            internal readonly Color Team;
            internal readonly Material Material;
            internal readonly bool Baked, Energy;
            internal readonly float Size;
            internal readonly PoseMesh[] Pieces;
            internal ScoutPose(Transform model, Dictionary<string, Transform> parts, Color team, bool baked, bool energy)
            {
                Position = model.position;
                Facing = Quaternion.Euler(0, model.eulerAngles.y, 0);
                Turret = parts.TryGetValue("turret", out var turret) ? turret.localRotation : Quaternion.identity;
                Team = team;
                Baked = baked;
                Energy = energy;
                Material = null;
                var found = new List<PoseMesh>();
                Bounds all = default;
                foreach (var part in parts.Values)
                {
                    if (part == null || !part.gameObject.activeInHierarchy || !part.TryGetComponent<MeshRenderer>(out var renderer)
                        || !renderer.enabled || !part.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null) continue;
                    if (found.Count == 0) all = renderer.bounds; else all.Encapsulate(renderer.bounds);
                    Material ??= renderer.sharedMaterial;
                    found.Add(new PoseMesh(renderer, filter.sharedMesh));
                }
                if (parts.TryGetValue("badan", out var body) && body.TryGetComponent<MeshRenderer>(out var hull))
                    Material = hull.sharedMaterial;
                Size = found.Count == 0 ? 1f : Mathf.Clamp(Mathf.Max(all.size.x, all.size.z) / 5.9f, .45f, 2.6f);
                // The hull ("badan", else the largest part) and the tracks vanish in the blast (user 2026-12-19).
                // Throw up to 14 of the remaining largest parts.
                found.Sort((a, b) => b.Extent.CompareTo(a.Extent));
                var hullMesh = parts.TryGetValue("badan", out var hullPart) && hullPart.TryGetComponent<MeshFilter>(out var hullFilter)
                    ? hullFilter.sharedMesh : found.Count > 0 ? found[0].Mesh : null;
                Pieces = found.Where(p => p.Mesh != hullMesh && !p.Mesh.name.Contains("track") && !p.Mesh.name.Contains("rantai")
                    && !p.Mesh.name.Contains("belt")).Take(14).ToArray();
            }
        }

        private sealed class Thrown
        {
            internal Mesh Mesh;
            internal Material Material;
            internal Vector3 Position, Velocity, Scale, Axis, Pivot;
            internal Quaternion Rotation;
            internal float Spin, Born, Last, Radius;
            internal Color Team;
        }
        private readonly List<Thrown> thrown = new();
        private const float DebrisRest = 10f, DebrisSink = 4f;
        private MaterialPropertyBlock thrownPaint;   // created on first use (not allowed in a field initializer)

        internal bool ScoutDeath(ScoutPose pose, int seed)
        {
            if (pose.Material == null || scoutBlast == null || scoutBlast.mainTexture == null) return false;
            bool baked = pose.Baked && scoutPieces != null;
            float s = baked ? 1f : pose.Size;
            float root = Mathf.Sqrt(s);
            Vector3 pos = pose.Position;
            pos.y = terrain.SurfaceHeight(pos);
            // The Blender camera is 55 degrees above the horizon, looking at z = 2.4 m.
            Atlas(scoutBlast, pos, 94f/24f, 8f * s, 2.4f * s * Mathf.Cos(55f * Mathf.Deg2Rad), 5.2f * s, 64);
            IlluminateBazooka(pos + Vector3.up * 1.76f * s, 102f * Mathf.Min(s, 1.6f), 15f * s, .47f, new Color(1,.46f,.098f));
            if (pose.Energy) EnergyFlash(pos, s);
            var r = new Random(seed);
            Vector3 origin = pos + Vector3.up * 1.37f * s;
            int sparkCount = Mathf.RoundToInt(188 * Mathf.Clamp(s, .6f, 1.8f));
            for (int i = 0; i < sparkCount; i++)
            {
                var d = Direction(r, -.45f);
                AddSpark(r, origin + d * Range(r, .5f, 1.8f) * s, d * Range(r, 8, 31) * root, 1.52f * root);
            }
            Spray(debris, r, origin, Mathf.RoundToInt(139 * Mathf.Clamp(s, .6f, 2f)), 3 * root, 12 * root,
                .034f * root, .18f * root, .7f, 1.85f, Steel, Vector3.zero, .09f, 0);
            Spray(sparks, r, pos + Vector3.up * .2f, Mathf.RoundToInt(80 * Mathf.Clamp(s, .6f, 2f)), .45f, 5 * root,
                .025f, .06f, .6f, 1.34f, Hot, Vector3.zero, .52f, 0);
            ScoutSound(scoutBoomClip, pos, .84f * Mathf.Clamp(root, .8f, 1.25f));
#if UNITY_EDITOR
            ScoutDeaths++;
            ScoutAge = 0f;
#endif
            if (!baked)
            {
                Throw(pose, pos, s, r);
                return true;
            }
            Breakup fx = breakups.Find(b => b.Material == null);
            if (fx == null && breakups.Count < 6)
            {
                fx = new Breakup { Parts = new MeshRenderer[scoutPieces.Length] };
                for (int i = 0; i < scoutPieces.Length; ++i)
                {
                    var part = new GameObject(scoutPieces[i].Mesh.name);
                    part.transform.SetParent(transform, false);
                    part.AddComponent<MeshFilter>().sharedMesh = scoutPieces[i].Mesh;
                    fx.Parts[i] = part.AddComponent<MeshRenderer>();
                }
                breakups.Add(fx);
            }
            if (fx != null)
            {
                fx.Material = pose.Material;
                fx.Origin = pos;
                fx.Born = ImpactStart;
                fx.Rotation = pose.Facing;
                fx.Turret = pose.Turret;
                fx.Paint.SetColor("_Team", pose.Team);
                foreach (var part in fx.Parts)
                {
                    part.sharedMaterial = fx.Material;
                    part.SetPropertyBlock(fx.Paint);
                    part.enabled = true;
                }
            }
            return true;
        }

        // Ballistic parts with spin, one damped bounce, then they rest until the smoke clears (3.9 s like the scout).
        private void Throw(ScoutPose pose, Vector3 ground, float s, Random r)
        {
            Vector3 centre = pose.Position;
            Chunks(centre + Vector3.up * .9f * s, s, r);
            if (pose.Pieces == null) return;
            foreach (var piece in pose.Pieces)
            {
                if (thrown.Count >= 640) break;
                Vector3 away = piece.Position - centre;
                away.y = 0f;
                if (away.sqrMagnitude < .04f) away = new Vector3(Range(r, -1f, 1f), 0f, Range(r, -1f, 1f));
                away = (away.normalized + new Vector3(Range(r, -.45f, .45f), 0f, Range(r, -.45f, .45f))).normalized;
                // Heavy parts (turret of a big tank) fly lower and slower than small fittings.
                float k = Mathf.Clamp(1.6f / (piece.Extent + .6f), .45f, 1.3f) * Mathf.Sqrt(s);
                thrown.Add(new Thrown
                {
                    Mesh = piece.Mesh, Material = piece.Material, Position = piece.Position, Rotation = piece.Rotation,
                    Scale = piece.Scale, Pivot = piece.Pivot, Radius = Mathf.Min(piece.Extent, 1.5f) * .5f,
                    Velocity = away * Range(r, 2.5f, 7.5f) * k + Vector3.up * Range(r, 5f, 11f) * k,
                    Axis = Direction(r, -1f), Spin = Range(r, 200f, 720f) * k,
                    Born = ImpactStart, Last = ImpactStart, Team = pose.Team,
                });
            }
        }

        // Many small charred chunks (user 2026-12-19: "serpihan tambahan kecil kecil yang banyak saat ledakan"):
        // jittered low-poly plates and lumps, thrown faster and wider than the real parts, same rest and sink.
        private Mesh[] chunkMeshes;
        private Material chunkMaterial;

        private void Chunks(Vector3 origin, float s, Random r)
        {
            if (chunkMeshes == null)
            {
                var rng = new Random(9157);
                chunkMeshes = new Mesh[6];
                for (int m = 0; m < chunkMeshes.Length; ++m) chunkMeshes[m] = Own(ChunkMesh(rng, m));
                chunkMaterial = Own(new Material(Resources.Load<Shader>("Faction2/V3Material")));
                chunkMaterial.SetTexture("_BaseMap", Texture2D.whiteTexture);
                chunkMaterial.SetTexture("_Mask", Texture2D.blackTexture);
            }
            float root = Mathf.Sqrt(s);
            int count = Mathf.RoundToInt(Range(r, 38f, 52f) * Mathf.Clamp(s, .6f, 2.2f));
            for (int i = 0; i < count && thrown.Count < 640; ++i)
            {
                var d = Direction(r, .05f);
                float size = Mathf.Lerp(.07f, .34f, Mathf.Pow((float)r.NextDouble(), 2.2f)) * root;
                var scale = new Vector3(size * Range(r, .7f, 1.6f), size * Range(r, .25f, .8f), size * Range(r, .7f, 1.4f));
                thrown.Add(new Thrown
                {
                    Mesh = chunkMeshes[r.Next(chunkMeshes.Length)], Material = chunkMaterial,
                    Position = origin + d * Range(r, .2f, 1.2f) * s, Rotation = Quaternion.Euler(Range(r, 0, 360), Range(r, 0, 360), Range(r, 0, 360)),
                    Scale = scale, Pivot = Vector3.zero, Radius = scale.y * .5f,
                    Velocity = new Vector3(d.x, 0f, d.z) * Range(r, 3f, 13f) * root + Vector3.up * Range(r, 4f, 14f) * root,
                    Axis = Direction(r, -1f), Spin = Range(r, 400f, 1300f),
                    Born = ImpactStart + Range(r, 0f, .05f), Last = ImpactStart, Team = Color.black,
                });
            }
        }

        // A unit cube with jittered corners and flat shading: reads as a bent plate or a lump of slag.
        private static Mesh ChunkMesh(Random r, int index)
        {
            var corners = new Vector3[8];
            for (int i = 0; i < 8; ++i)
                corners[i] = new Vector3((i & 1) == 0 ? -.5f : .5f, (i & 2) == 0 ? -.5f : .5f, (i & 4) == 0 ? -.5f : .5f)
                    + new Vector3(Range(r, -.22f, .22f), Range(r, -.22f, .22f), Range(r, -.22f, .22f));
            int[][] faces = { new[]{0,2,3,1}, new[]{4,5,7,6}, new[]{0,1,5,4}, new[]{2,6,7,3}, new[]{0,4,6,2}, new[]{1,3,7,5} };
            var points = new List<Vector3>();
            var normals = new List<Vector3>();
            var tris = new List<int>();
            foreach (var face in faces)
            {
                var f = face;
                Vector3 n = Vector3.Cross(corners[f[1]] - corners[f[0]], corners[f[2]] - corners[f[0]]).normalized;
                Vector3 mid = (corners[f[0]] + corners[f[1]] + corners[f[2]] + corners[f[3]]) * .25f;
                if (Vector3.Dot(n, mid) < 0f) { f = new[] { f[0], f[3], f[2], f[1] }; n = -n; }   // face outward
                int b = points.Count;
                foreach (int c in f) { points.Add(corners[c]); normals.Add(n); }
                tris.AddRange(new[] { b, b + 1, b + 2, b, b + 2, b + 3 });
            }
            var mesh = new Mesh { name = "Charred chunk " + index };
            mesh.SetVertices(points);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, Enumerable.Repeat(new Vector2(.5f, .5f), points.Count).ToList());
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private void UpdateThrown(Camera camera)
        {
            for (int i = thrown.Count - 1; i >= 0; --i)
            {
                var t = thrown[i];
                float age = clock - t.Born;
                // Rest on the ground, then sink slowly out of sight (user 2026-12-19: not shrink, not too soon).
                if (age > DebrisRest + DebrisSink) { thrown.RemoveAt(i); continue; }
                float dt = Mathf.Clamp(clock - t.Last, 0f, .1f);
                t.Last = clock;
                if (age < 0f) continue;
                t.Velocity += Vector3.down * (9.81f * dt);
                t.Position += t.Velocity * dt;
                t.Rotation = Quaternion.AngleAxis(t.Spin * dt, t.Axis) * t.Rotation;
                float sink = Mathf.Clamp01((age - DebrisRest) / DebrisSink);
                float floor = terrain.SurfaceHeight(t.Position) + t.Radius - sink * sink * (t.Radius * 2.4f + .35f);
                if (sink > 0f)
                {
                    t.Velocity = Vector3.zero;
                    t.Spin = 0f;
                    t.Position.y = Mathf.Min(t.Position.y, floor);
                }
                else if (t.Position.y < floor)
                {
                    t.Position.y = floor;
                    if (t.Velocity.y < -2f)
                    {
                        t.Velocity = new Vector3(t.Velocity.x * .45f, -t.Velocity.y * .28f, t.Velocity.z * .45f);
                        t.Spin *= .4f;
                    }
                    else
                    {
                        t.Velocity = Vector3.zero;
                        t.Spin = 0f;
                    }
                }
                thrownPaint ??= new MaterialPropertyBlock();
                thrownPaint.SetColor("_Team", t.Team);
                thrownPaint.SetFloat("_Char", 1f);
                var place = Matrix4x4.TRS(t.Position + t.Rotation * t.Pivot, t.Rotation, t.Scale);
                Graphics.RenderMesh(new RenderParams(t.Material) { camera = camera, matProps = thrownPaint,
                    shadowCastingMode = ShadowCastingMode.On }, t.Mesh, 0, place);
#if UNITY_EDITOR
                ScoutDrawn++;
                ScoutAge = Mathf.Max(ScoutAge, age);
#endif
            }
        }

        private void UpdateScoutFx(Camera camera)
        {
            DrawSparks(camera);
#if UNITY_EDITOR
            ScoutDrawn = 0;
#endif
            UpdateThrown(camera);
            foreach (var mark in dents)
            {
                if (mark.part == null || !mark.part.gameObject.activeInHierarchy) continue;
                Vector3 n = mark.part.TransformDirection(mark.normal);
                var place = Matrix4x4.TRS(mark.part.TransformPoint(mark.point) + n * .008f,
                    Quaternion.FromToRotation(Vector3.forward, n), Vector3.one * mark.size);
                Graphics.RenderMesh(new RenderParams(scoutMark) { camera = camera }, dent, 0, place);
            }
            foreach (var b in breakups)
            {
                if (b.Material == null) continue;
                float age = clock - b.Born;
#if UNITY_EDITOR
                ScoutAge = age;
#endif
                if (age > 94f/24f) { b.Material = null; continue; }
                float frame = Mathf.Max(0, age * 24f - 2f);
                int index = (int)frame;
                float u = frame - index;
                for (int i = 0; i < scoutPieces.Length; ++i)
                {
                    var piece = scoutPieces[i];
                    var renderer = b.Parts[i];
                    if (index+1 >= piece.Poses.Length) { renderer.enabled = false; continue; }
                    var a = piece.Poses[index];
                    var z = piece.Poses[index+1];
                    var p = b.Origin + b.Rotation * Vector3.Lerp(a.Position, z.Position, u);
                    p.y += terrain.SurfaceHeight(p) - b.Origin.y;
                    var q = b.Rotation * Quaternion.Slerp(a.Rotation, z.Rotation, u);
                    if (i == 0) q *= b.Turret;
                    renderer.transform.SetPositionAndRotation(p, q);
                    renderer.transform.localScale = Vector3.one * Mathf.Lerp(a.Scale, z.Scale, u);
#if UNITY_EDITOR
                    ScoutDrawn++;
#endif
                }
            }
        }

        // One dynamic draw for all contact streaks. Positions follow the same exponential drag
        // and gravity as the Blender demo, with a single rebound on the local ground plane.
        private struct Spark
        {
            internal Vector3 Origin, Velocity;
            internal float Start, Life, Drag, Ground, Radius, Tail;
        }
        private const int SparkLimit = 1536;
        private readonly Spark[] hotMetal = new Spark[SparkLimit];
        private readonly Vector3[] streakVertices = new Vector3[4 * SparkLimit];
        private readonly Color[] streakColors = new Color[4 * SparkLimit];
        private readonly int[] streakTris = new int[6 * SparkLimit];
        private int streakCount;
        private Mesh streakMesh;
        private MeshRenderer streakRenderer;

        private void CreateSparkMesh()
        {
            var host = new GameObject("Scout streaks");
            host.transform.SetParent(transform, false);
            streakMesh = Own(new Mesh { name = "Scout hot metal" });
            streakMesh.MarkDynamic();
            host.AddComponent<MeshFilter>().sharedMesh = streakMesh;
            streakRenderer = host.AddComponent<MeshRenderer>();
            streakRenderer.shadowCastingMode = ShadowCastingMode.Off;
            streakRenderer.enabled = false;
            var glow = Glowing(MaterialOf(0), 5.7f);
            glow.renderQueue = 3005;
            streakRenderer.sharedMaterial = glow;
            for (int i = 0; i < SparkLimit; i++)
            {
                int j = 6 * i, v = 4 * i;
                streakTris[j] = v; streakTris[j+1] = v+1; streakTris[j+2] = v+2;
                streakTris[j+3] = v; streakTris[j+4] = v+2; streakTris[j+5] = v+3;
            }
        }

        private void AddSpark(Random r, Vector3 point, Vector3 velocity, float size)
        {
            if (streakCount >= SparkLimit) return;
            hotMetal[streakCount++] = new Spark
            {
                Origin = point, Velocity = velocity, Start = ImpactStart + Range(r, -.02f, .066f),
                Life = Range(r, .24f, .61f) * size, Drag = Range(r, 2.9f, 4.65f),
                Ground = terrain.SurfaceHeight(point), Radius = Range(r, .008f, .019f) * size, Tail = Range(r, .019f, .039f)
            };
        }

        private void DrawSparks(Camera camera)
        {
            if (streakCount == 0) return;
            Vector3 view = camera.transform.forward;
            int n = 0;
            for (int i = 0; i < streakCount; ++i)
            {
                ref Spark spark = ref hotMetal[i];
                float age = clock - spark.Start;
                if (age > spark.Life) { hotMetal[i--] = hotMetal[--streakCount]; continue; }
                if (age <= 0) continue;
                float fade = 1f - age / spark.Life;
                float speed = Mathf.Exp(-spark.Drag * age);
                Vector3 p = spark.Origin + spark.Velocity * ((1 - speed) / spark.Drag) - Vector3.up * (4.905f * age * age);
                Vector3 v = spark.Velocity * speed - Vector3.up * (9.81f * age);
                if (p.y < spark.Ground)
                {
                    p.y = spark.Ground + (spark.Ground - p.y) * .21f;
                    v.y *= -.21f;
                }
                var side = Vector3.Cross(v, view).normalized * (spark.Radius * (.27f + .73f * fade));
                Vector3 tail = p - v * (Mathf.Min(age, spark.Tail) * fade);
                int j = 4 * n++;
                streakVertices[j] = p + side;
                streakVertices[j+1] = p - side;
                streakVertices[j+2] = tail - side * .22f;
                streakVertices[j+3] = tail + side * .22f;
                streakColors[j] = streakColors[j+1] = new Color(1f, .77f * fade, .24f * fade * fade, fade);
                streakColors[j+2] = streakColors[j+3] = new Color(1f, .088f, .003f, fade * .48f);
            }
            streakRenderer.enabled = n > 0;
            if (n == 0) return;
            streakMesh.Clear();
            streakMesh.SetVertices(streakVertices, 0, 4*n);
            streakMesh.SetColors(streakColors, 0, 4*n);
            streakMesh.SetTriangles(streakTris, 0, n*6, 0);
        }

        private void ScoutSound(AudioClip clip, Vector3 point, float volume)
        {
            if (clip == null || paused) return;
            var view = terrain.View.WorldToViewportPoint(point);
            if (view.z <= 0) return;
            float edge = Mathf.Max(Mathf.Abs(view.x - .5f), Mathf.Abs(view.y - .5f));
            float gain = volume * Mathf.Clamp01((.77f - edge) / .33f) * Mathf.Clamp01(50f / view.z);
            if (gain < .01f) return;
            AudioSource voice = scoutVoices.Find(a => !a.isPlaying);
            if (voice == null)
            {
                if (scoutVoices.Count >= 8) return;
                if (scoutVoices.Count == 0 && FindAnyObjectByType<AudioListener>() == null)
                    terrain.View.gameObject.AddComponent<AudioListener>();
                voice = gameObject.AddComponent<AudioSource>();
                voice.playOnAwake = false;
                scoutVoices.Add(voice);
            }
            voice.clip = clip;
            voice.volume = gain;
            voice.panStereo = Mathf.Clamp((view.x - .5f) * 1.42f, -.8f, .8f);
            voice.Play();
        }

        private void PauseScoutAudio(bool pause)
        {
            foreach (var voice in scoutVoices)
                if (pause) voice.Pause(); else voice.UnPause();
        }
    }
}
