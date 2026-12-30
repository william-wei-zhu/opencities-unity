using System;
using System.Collections.Generic;

namespace OpenCities
{
    /// <summary>The ground of the loaded square: a grid of real heights. Everything that lies on it is cut along the same triangles, so nothing floats or sinks.</summary>
    internal sealed class Ground
    {
        const int Finest = 320;
        readonly double reach, size;
        readonly int n, row;
        /// <summary>Heights in meters, row by row from the south.</summary>
        public readonly float[] up;
        /// <summary>Which corners are on land. Null when the whole map is.</summary>
        public readonly bool[] dry;
        public readonly bool flat;
        public int Row => row;

        public Ground(Json hills, double zeroEast, double zeroNorth, double reach, List<List<Flat>> shores)
        {
            this.reach = reach;
            flat = !hills.Exists;
            if (flat) { n = 1; row = 2; size = reach * 2; up = new float[4]; }
            else
            {
                double half = hills["half"].Number();
                int across = (int)hills["across"].Number();
                double cell = 2 * half / (across - 1);
                var heights = new float[across * across];
                double sum = 0;
                double[] steps = hills["steps"].Numbers;
                for (int i = 0; i < heights.Length && i < steps.Length; i++) heights[i] = (float)((sum += steps[i]) / 10);
                int finer = Math.Max(1, (int)hills["fine"]["across"].Number(1));
                var squares = finer > 1 ? Finer(hills["fine"], heights, across, finer) : null;
                n = Math.Max(8, Math.Min(Finest, (int)Math.Ceiling(reach * 2 / (cell / finer))));
                size = reach * 2 / n;
                row = n + 1;
                up = new float[row * row];
                for (int j = 0; j < row; j++) for (int i = 0; i < row; i++)
                    up[j * row + i] = Real(heights, squares, across, finer, (zeroEast - reach + i * size + half) / cell, (half - (zeroNorth - reach + j * size)) / cell);
            }
            if (shores == null) return;
            if (flat) return;
            dry = new bool[up.Length];
            foreach (var ring in shores) Fill(ring);
            // Height data has bumps out at sea, so everything outside the coastline is level water.
            for (int k = 0; k < up.Length; k++) if (!dry[k]) up[k] = 0;
        }

        static float Real(float[] heights, Dictionary<int, float[]> squares, int across, int finer, double c, double r)
        {
            c = Math.Min(across - 1.001, Math.Max(0, c));
            r = Math.Min(across - 1.001, Math.Max(0, r));
            int i = (int)c, j = (int)r, at = j * across + i;
            double u = c - i, v = r - j;
            if (squares == null || !squares.TryGetValue(at, out var own)) return Mix(heights, at, across, u, v);
            int a = Math.Min(finer - 1, (int)(u * finer)), b = Math.Min(finer - 1, (int)(v * finer));
            return Mix(own, b * (finer + 1) + a, finer + 1, u * finer - a, v * finer - b);
        }

        static float Mix(float[] list, int at, int row, double u, double v)
        {
            double a = list[at], b = list[at + 1], d = list[at + row], e = list[at + row + 1];
            return (float)(u + v <= 1 ? a + (b - a) * u + (d - a) * v : e + (d - e) * (1 - u) + (b - e) * (1 - v));
        }

        /// <summary>Sharper heights inside some squares, such as a steep riverbank.</summary>
        static Dictionary<int, float[]> Finer(Json fine, float[] up, int across, int n)
        {
            var all = new Dictionary<int, float[]>();
            int w = n + 1, square = 0, s = 0;
            double sum = 0;
            double[] steps = fine["steps"].Numbers;
            foreach (double step in fine["squares"].Numbers)
            {
                square += (int)step;
                var own = new float[w * w];
                for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) own[j * w + i] = s < steps.Length ? (float)((sum += steps[s++]) / 10) : 0;
                all[square] = own;
            }
            foreach (var pair in all)
            {
                int k = pair.Key;
                var own = pair.Value;
                if (k + across + 1 >= up.Length) continue;
                float a = up[k], b = up[k + 1], c = up[k + across], d = up[k + across + 1];
                float[] east = null;
                if (k % across < across - 2) all.TryGetValue(k + 1, out east);
                all.TryGetValue(k + across, out var south);
                bool west = k % across > 0 && all.ContainsKey(k - 1), north = all.ContainsKey(k - across);
                for (int i = 0; i < n; i++)
                {
                    float t = (float)i / n;
                    own[i * w + n] = east != null ? east[i * w] : b + (d - b) * t;
                    own[n * w + i] = south != null ? south[i] : c + (d - c) * t;
                    if (!west) own[i * w] = a + (c - a) * t;
                    if (!north) own[i] = a + (b - a) * t;
                }
                own[0] = a; own[n] = b; own[n * w] = c; own[n * w + n] = d;
            }
            return all;
        }

        void Fill(List<Flat> ring)
        {
            var cuts = new Dictionary<int, List<double>>();
            for (int i = 0; i < ring.Count; i++)
            {
                Flat a = ring[i], b = ring[(i + 1) % ring.Count];
                double low = Math.Min(a.y, b.y), high = Math.Max(a.y, b.y);
                for (int j = Math.Max(0, (int)Math.Ceiling((low + reach) / size)); j < row && j * size - reach < high; j++)
                {
                    if (!cuts.TryGetValue(j, out var own)) cuts[j] = own = new List<double>();
                    own.Add(a.x + (b.x - a.x) * (j * size - reach - a.y) / (b.y - a.y));
                }
            }
            foreach (var pair in cuts)
            {
                pair.Value.Sort();
                for (int k = 0; k + 1 < pair.Value.Count; k += 2)
                    for (int i = Math.Max(0, (int)Math.Ceiling((pair.Value[k] + reach) / size)); i < row && i * size - reach <= pair.Value[k + 1]; i++) dry[pair.Key * row + i] = true;
            }
        }

        public float At(double x, double y)
        {
            if (flat) return 0;
            double c = Math.Min(n - 1e-6, Math.Max(0, (x + reach) / size)), r = Math.Min(n - 1e-6, Math.Max(0, (y + reach) / size));
            int i = (int)c, j = (int)r;
            return Mix(up, j * row + i, row, c - i, r - j);
        }

        public Flat Corner(int k) => new Flat(k % row * size - reach, k / row * size - reach);

        /// <summary>Lays flat triangles, three corners after another, on the ground.</summary>
        public void Drape(IList<Flat> triangles, float lift, MeshData into)
        {
            var one = new List<Flat>(3) { default, default, default };
            for (int t = 0; t + 2 < triangles.Count; t += 3)
            {
                for (int k = 0; k < 3; k++) one[k] = triangles[t + k];
                if (flat) { Put(one, lift, into); continue; }
                int i0 = Cell(Math.Min(one[0].x, Math.Min(one[1].x, one[2].x))), i1 = Cell(Math.Max(one[0].x, Math.Max(one[1].x, one[2].x)));
                int j0 = Cell(Math.Min(one[0].y, Math.Min(one[1].y, one[2].y))), j1 = Cell(Math.Max(one[0].y, Math.Max(one[1].y, one[2].y)));
                for (int j = j0; j <= j1; j++)
                {
                    double south = j * size - reach;
                    var band = j0 == j1 ? one : Keep(Keep(one, 0, 1, -south), 0, -1, south + size);
                    if (band.Count < 3) continue;
                    for (int i = i0; i <= i1; i++)
                    {
                        double west = i * size - reach;
                        var part = i0 == i1 ? band : Keep(Keep(band, 1, 0, -west), -1, 0, west + size);
                        if (part.Count < 3) continue;
                        double side = size + west + south;
                        Put(Keep(part, -1, -1, side), lift, into);
                        Put(Keep(part, 1, 1, -side), lift, into);
                    }
                }
            }
        }

        int Cell(double v) => Math.Min(n - 1, Math.Max(0, (int)Math.Floor((v + reach) / size)));

        /// <summary>Keeps the side of a line where a·x + b·y + c is 0 or more.</summary>
        static List<Flat> Keep(List<Flat> shape, double a, double b, double c)
        {
            var own = new List<Flat>(shape.Count + 2);
            for (int i = 0; i < shape.Count; i++)
            {
                Flat p = shape[i], q = shape[(i + 1) % shape.Count];
                double f = a * p.x + b * p.y + c, g = a * q.x + b * q.y + c;
                if (f >= 0) own.Add(p);
                if (f >= 0 != g >= 0) own.Add(p + (q - p) * (f / (f - g)));
            }
            return own;
        }

        void Put(List<Flat> shape, float lift, MeshData into)
        {
            if (shape.Count < 3) return;
            int first = into.Count;
            foreach (Flat p in shape) into.Corner(p.x, At(p.x, p.y) + lift, p.y);
            for (int k = 1; k + 1 < shape.Count; k++) into.Triangle(first, first + k, first + k + 1, 0, 1, 0);
        }
    }
}
