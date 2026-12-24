using System.Collections.Generic;
using UnityEngine;

namespace Rts.Ui
{
    /// <summary>
    /// The drawn ground follows the buildings (user 2026-12-24). Recoil lets a building stand where the ground differs up to 0.70 m
    /// from the mean height of its border and leaves the terrain alone (our maps are notDeformable), so its uphill side sank into
    /// the slope. Here the ground under it becomes level at that mean height and the change runs out over a bank around it. The bank
    /// carries on the change at the nearest edge instead of blending to the floor's height, so cliffs next to it keep their shape.
    /// Only Unity's terrain moves: Recoil's ground, paths, sight and hits are the same as before.
    /// </summary>
    internal sealed class BuildingGround
    {
        private const float Bank = 6f, WidestBank = 16f;   // metres; wider for a large change, so it stays less steep than a cliff
        private const float Speed = 6f;                    // share of the way per second while the ground glides

        /// <summary>Grid vertices, both ends included.</summary>
        internal readonly struct Area
        {
            internal readonly int C0, R0, C1, R1;
            internal Area(int c0, int r0, int c1, int r1) => (C0, R0, C1, R1) = (c0, r0, c1, r1);
            internal bool Same(in Area o) => C0 == o.C0 && R0 == o.R0 && C1 == o.C1 && R1 == o.R1;
            internal bool Meets(in Area o) => C0 <= o.C1 && o.C0 <= C1 && R0 <= o.R1 && o.R0 <= R1;
            internal bool Holds(int c, int r) => c >= C0 && c <= C1 && r >= R0 && r <= R1;
        }

        private sealed class Floor
        {
            internal Area Footprint;    // Recoil's: no two standing buildings share more than an edge of it
            internal Area Level;        // footprint and whatever the model covers beyond it
            internal float Height, Bank;
            internal bool Standing;     // false once the building is gone; its ground stays as it is
        }

        private readonly int grid, columns, rows;
        private readonly float halfWidth, halfDepth;
        private readonly float[] natural, goal, drawn;
        private readonly List<Floor> floors = new(), near = new();
        private readonly List<Area> moving = new(), done = new();

        /// <summary>The map as it was made, which is still Recoil's ground.</summary>
        internal float[] Natural => natural;

        // heights: the grid the terrain is drawn from; this class writes into it.
        internal BuildingGround(int width, int depth, int grid, float[] heights)
        {
            (this.grid, columns, rows) = (grid, width / grid + 1, depth / grid + 1);
            (halfWidth, halfDepth) = (width * .5f, depth * .5f);
            drawn = heights;
            natural = (float[])heights.Clone();
            goal = (float[])heights.Clone();
        }

        // The vertices of every terrain triangle this rectangle (x, z in metres) touches.
        private Area Under(Rect metres)
        {
            int Low(float at, int last) => Mathf.Clamp(Mathf.FloorToInt(at / grid + .01f), 0, last);
            int High(float at, int last) => Mathf.Clamp(Mathf.CeilToInt(at / grid - .01f), 0, last);
            return new Area(Low(metres.xMin + halfWidth, columns - 1), Low(metres.yMin + halfDepth, rows - 1),
                High(metres.xMax + halfWidth, columns - 1), High(metres.yMax + halfDepth, rows - 1));
        }

        private Area Around(in Area area, float metres)
        {
            int by = Mathf.CeilToInt(metres / grid);
            return new Area(Mathf.Max(0, area.C0 - by), Mathf.Max(0, area.R0 - by), Mathf.Min(columns - 1, area.C1 + by), Mathf.Min(rows - 1, area.R1 + by));
        }

        internal Rect Metres(in Area area) =>
            Rect.MinMaxRect(area.C0 * grid - halfWidth, area.R0 * grid - halfDepth, area.C1 * grid - halfWidth, area.R1 * grid - halfDepth);

        // Mean height of the border, like Recoil's GetBuildHeight, but over the ground the neighbours have already changed.
        private float Mean(in Area area)
        {
            float sum = 0f;
            int count = 0;
            for (int r = area.R0; r <= area.R1; r++)
                for (int c = area.C0; c <= area.C1; c += r == area.R0 || r == area.R1 ? 1 : Mathf.Max(1, area.C1 - area.C0))
                {
                    sum += goal[r * columns + c];
                    count++;
                }
            return sum / count;
        }

        private Floor Find(in Area footprint)
        {
            foreach (var floor in floors) if (floor.Footprint.Same(footprint)) return floor;
            return null;
        }

        /// <summary>Height a building with this footprint would stand on.</summary>
        internal float HeightFor(Rect footprint)
        {
            var area = Under(footprint);
            return Find(area)?.Height ?? Mean(area);
        }

        /// <summary>Levels the ground under a building, gliding there or at once. covered: the ground its model hides, which may
        /// reach beyond the footprint. Returns the height of the floor.</summary>
        internal float Level(Rect footprint, Rect covered, bool glide)
        {
            var area = Under(footprint);
            var floor = Find(area);
            if (floor == null)
            {
                var under = Under(covered);
                floor = new Floor
                {
                    Footprint = area, Height = Mean(area),
                    Level = new Area(Mathf.Min(area.C0, under.C0), Mathf.Min(area.R0, under.R0), Mathf.Max(area.C1, under.C1), Mathf.Max(area.R1, under.R1)),
                };
                float most = 0f;
                for (int r = floor.Level.R0; r <= floor.Level.R1; r++)
                    for (int c = floor.Level.C0; c <= floor.Level.C1; c++)
                        most = Mathf.Max(most, Mathf.Abs(floor.Height - natural[r * columns + c]));
                floor.Bank = Mathf.Clamp(4.5f * most + 2f, Bank, WidestBank);
                floors.Add(floor);
            }
            else if (floor.Standing) return floor.Height;
            floor.Standing = true;
            var reach = Around(floor.Level, floor.Bank);
            near.Clear();
            foreach (var other in floors) if (Around(other.Level, other.Bank).Meets(reach)) near.Add(other);
            for (int r = reach.R0; r <= reach.R1; r++)
                for (int c = reach.C0; c <= reach.C1; c++)
                {
                    int v = r * columns + c;
                    goal[v] = Shape(c, r);
                    if (!glide) drawn[v] = goal[v];
                }
            (glide ? moving : done).Add(reach);
            return floor.Height;
        }

        /// <summary>The building is gone. Its ground stays level, but the next building may change it.</summary>
        internal void Leave(Rect footprint)
        {
            var floor = Find(Under(footprint));
            if (floor != null) floor.Standing = false;
        }

        /// <summary>Is there a building on this spot? Recoil has its floor at the drawn height.</summary>
        internal bool Built(float x, float z)
        {
            float c = (x + halfWidth) / grid, r = (z + halfDepth) / grid;
            foreach (var floor in floors)
                if (floor.Standing && c >= floor.Level.C0 && c <= floor.Level.C1 && r >= floor.Level.R0 && r <= floor.Level.R1) return true;
            return false;
        }

        private float Shape(int c, int r)
        {
            float own = 0f, beside = 0f, gone = float.NaN, push = 0f, weight = 0f, left = 1f;
            int owners = 0, besides = 0;
            foreach (var floor in near)
            {
                if (floor.Level.Holds(c, r))
                {
                    if (!floor.Standing) gone = floor.Height;
                    else if (floor.Footprint.Holds(c, r)) { own += floor.Height; owners++; }
                    else { beside += floor.Height; besides++; }
                    continue;
                }
                int ec = Mathf.Clamp(c, floor.Level.C0, floor.Level.C1), er = Mathf.Clamp(r, floor.Level.R0, floor.Level.R1);
                float away = grid * Mathf.Sqrt((c - ec) * (c - ec) + (r - er) * (r - er)) / floor.Bank;
                if (away >= 1f) continue;
                float share = 1f - away * away * (3f - 2f * away);
                // Between two floors the nearer one counts more; right at its edge it counts alone.
                float k = share / (1f - share);
                push += k * (floor.Height - natural[er * columns + ec]);
                weight += k;
                left *= 1f - share;
            }
            if (owners > 0) return own / owners;   // two owners: the edge between two footprints
            if (besides > 0) return beside / besides;
            if (!float.IsNaN(gone)) return gone;
            return natural[r * columns + c] + (weight > 0f ? push / weight * (1f - left) : 0f);
        }

        /// <summary>Moves the drawn ground. changed: the vertices that moved, and whether they are now where they stay.</summary>
        internal void Step(float deltaTime, List<(Area Area, bool Still)> changed)
        {
            changed.Clear();
            foreach (var area in done) changed.Add((area, true));
            done.Clear();
            float part = 1f - Mathf.Exp(-Speed * deltaTime);
            for (int i = moving.Count - 1; i >= 0; i--)
            {
                var area = moving[i];
                float most = 0f;
                for (int r = area.R0; r <= area.R1; r++)
                    for (int c = area.C0; c <= area.C1; c++)
                    {
                        int v = r * columns + c;
                        float way = goal[v] - drawn[v];
                        drawn[v] += way * part;
                        most = Mathf.Max(most, Mathf.Abs(way));
                    }
                bool still = most < .004f;
                if (still)
                {
                    for (int r = area.R0; r <= area.R1; r++)
                        System.Array.Copy(goal, r * columns + area.C0, drawn, r * columns + area.C0, area.C1 - area.C0 + 1);
                    moving.RemoveAt(i);
                }
                changed.Add((area, still));
            }
        }
    }
}
