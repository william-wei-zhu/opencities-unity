using System;
using System.Collections.Generic;

namespace OpenCities
{
    /// <summary>A spot on the map in meters: x is east and y is north.</summary>
    internal struct Flat
    {
        public double x, y;
        public Flat(double x, double y) { this.x = x; this.y = y; }
        public static Flat operator +(Flat a, Flat b) => new Flat(a.x + b.x, a.y + b.y);
        public static Flat operator -(Flat a, Flat b) => new Flat(a.x - b.x, a.y - b.y);
        public static Flat operator *(Flat a, double k) => new Flat(a.x * k, a.y * k);
        public double Dot(Flat b) => x * b.x + y * b.y;
        public double Length => Math.Sqrt(x * x + y * y);
    }

    /// <summary>Outlines, and what can be done with them.</summary>
    internal static class Shapes
    {
        public static double Area(IList<Flat> ring)
        {
            double sum = 0;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++) sum += ring[j].x * ring[i].y - ring[i].x * ring[j].y;
            return sum / 2;
        }

        public static bool Holds(IList<Flat> ring, double x, double y)
        {
            bool on = false;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            {
                Flat a = ring[i], b = ring[j];
                if (a.y > y != b.y > y && x < (b.x - a.x) * (y - a.y) / (b.y - a.y) + a.x) on = !on;
            }
            return on;
        }

        /// <summary>How far a spot is from an outline, or 0 inside it.</summary>
        public static double Away(IList<Flat> ring, double x, double y) => Holds(ring, x, y) ? 0 : ToEdge(ring, x, y);

        /// <summary>How far a spot is from the nearest side of an outline.</summary>
        public static double ToEdge(IList<Flat> ring, double x, double y)
        {
            double best = double.PositiveInfinity;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            {
                Flat a = ring[j], d = ring[i] - a;
                double all = d.Dot(d), t = all > 0 ? Math.Max(0, Math.Min(1, ((x - a.x) * d.x + (y - a.y) * d.y) / all)) : 0;
                best = Math.Min(best, new Flat(a.x + d.x * t - x, a.y + d.y * t - y).Length);
            }
            return best;
        }

        /// <summary>Cuts an outline off at the sides of a square around zero. Null when nothing is left.</summary>
        public static List<Flat> Clip(List<Flat> ring, double reach)
        {
            var from = ring;
            for (int side = 0; side < 4; side++)
            {
                var next = new List<Flat>(from.Count + 4);
                double In(Flat p) => side == 0 ? p.x + reach : side == 1 ? reach - p.x : side == 2 ? p.y + reach : reach - p.y;
                for (int i = 0; i < from.Count; i++)
                {
                    Flat p = from[i], q = from[(i + 1) % from.Count];
                    double a = In(p), b = In(q);
                    if (a >= 0) next.Add(p);
                    if (a >= 0 != b >= 0) next.Add(p + (q - p) * (a / (a - b)));
                }
                from = next;
                if (from.Count < 3) return null;
            }
            return from;
        }

        /// <summary>Cuts an outline into triangles, three corners after another and counterclockwise seen from above.</summary>
        public static List<int> Triangulate(IList<Flat> ring)
        {
            int n = ring.Count;
            var out3 = new List<int>(Math.Max(0, n - 2) * 3);
            if (n < 3) return out3;
            var next = new int[n];
            var before = new int[n];
            bool turned = Area(ring) < 0;
            for (int i = 0; i < n; i++) { next[i] = turned ? (i + n - 1) % n : (i + 1) % n; before[i] = turned ? (i + 1) % n : (i + n - 1) % n; }
            double Turn(int a, int b, int c) => (ring[b].x - ring[a].x) * (ring[c].y - ring[a].y) - (ring[b].y - ring[a].y) * (ring[c].x - ring[a].x);
            int left = n, at = 0, tries = 0;
            while (left > 3)
            {
                int a = before[at], c = next[at];
                double turn = Turn(a, at, c);
                bool cut;
                // After a whole round without a corner to cut, the outline crosses itself, so any corner will do.
                if (tries > left) cut = true;
                else if (Math.Abs(turn) < 1e-9) cut = true;
                else if (turn < 0) cut = false;
                else
                {
                    cut = true;
                    Flat p = ring[a], q = ring[at], r = ring[c];
                    double x0 = Math.Min(p.x, Math.Min(q.x, r.x)), x1 = Math.Max(p.x, Math.Max(q.x, r.x)), y0 = Math.Min(p.y, Math.Min(q.y, r.y)), y1 = Math.Max(p.y, Math.Max(q.y, r.y));
                    for (int k = next[c]; k != a; k = next[k])
                    {
                        Flat s = ring[k];
                        if (s.x < x0 || s.x > x1 || s.y < y0 || s.y > y1) continue;
                        if ((s.x == p.x && s.y == p.y) || (s.x == q.x && s.y == q.y) || (s.x == r.x && s.y == r.y)) continue;
                        if (Turn(a, at, k) >= 0 && Turn(at, c, k) >= 0 && Turn(c, a, k) >= 0) { cut = false; break; }
                    }
                }
                if (cut)
                {
                    if (turn > 1e-9) { out3.Add(a); out3.Add(at); out3.Add(c); }
                    next[a] = c;
                    before[c] = a;
                    left--;
                    tries = 0;
                    at = c;
                }
                else { at = c; tries++; }
            }
            if (Turn(before[at], at, next[at]) > 1e-9) { out3.Add(before[at]); out3.Add(at); out3.Add(next[at]); }
            return out3;
        }

        /// <summary>Moves the chosen sides of an outline inward. Null when it is too narrow for that.</summary>
        public static List<Flat> SetBack(List<Flat> ring, bool[] free, double by)
        {
            int n = ring.Count;
            var along = new Flat[n];
            var from = new Flat[n];
            for (int i = 0; i < n; i++)
            {
                Flat d = ring[(i + 1) % n] - ring[i];
                d *= 1 / Math.Max(1e-9, d.Length);
                double k = free[i] ? by : 0;
                along[i] = d;
                from[i] = new Flat(ring[i].x - d.y * k, ring[i].y + d.x * k);
            }
            var deck = new List<Flat>(n);
            for (int i = 0; i < n; i++)
            {
                int j = (i + n - 1) % n;
                Flat s = along[j], t = along[i], a = from[j], b = from[i];
                double turn = s.x * t.y - s.y * t.x;
                if (Math.Abs(turn) < 0.12) { deck.Add(b); continue; }
                Flat p = a + s * (((b.x - a.x) * t.y - (b.y - a.y) * t.x) / turn);
                deck.Add((p - ring[i]).Length > Math.Abs(by) * 4 ? b : p);
            }
            for (int again = 0; again < 3; again++) for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                if ((deck[j] - deck[i]).Dot(along[i]) < -0.05) { deck[i] = ring[i]; deck[j] = ring[j]; }
            }
            return Area(deck) < Area(ring) * 0.3 ? null : deck;
        }

        /// <summary>Whether a set back outline stays inside and keeps its distance from every side. In a narrow wing it can turn inside out.</summary>
        public static bool KeepsAway(IList<Flat> ring, IList<Flat> deck, double by)
        {
            for (int i = 0; i < deck.Count; i++)
            {
                Flat a = deck[i], m = (a + deck[(i + 1) % deck.Count]) * 0.5;
                foreach (Flat p in new[] { a, m }) if (!Holds(ring, p.x, p.y) || ToEdge(ring, p.x, p.y) < by * 0.95) return false;
            }
            return true;
        }

        /// <summary>The same number from 0 to 1 every time for one building.</summary>
        public static double Roll(double index, double salt)
        {
            double v = Math.Sin(index * 12.9898 + salt * 78.233) * 43758.5453;
            return v - Math.Floor(v);
        }
    }
}
