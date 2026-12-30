using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace OpenCities
{
    internal sealed class LayerPlan
    {
        public string name;
        public MeshData mesh = new MeshData();
        /// <summary>One color for all of it. Null when each corner has its own.</summary>
        public Color32? color;
        public float smooth;
        /// <summary>Layers on the ground are painted in this order, because from far away the graphics chip can't tell them apart.</summary>
        public int order;
        public bool windows, shadows, solid;
    }

    internal sealed class CityPlan
    {
        public string id, name, credit;
        public double latitude, longitude, reach, centerLatitude, centerLongitude, zeroEast, zeroNorth, elevation;
        public Ground ground;
        public readonly List<LayerPlan> layers = new List<LayerPlan>();
        public readonly List<CityBuilding> buildings = new List<CityBuilding>();
    }

    /// <summary>Turns the files of a place into shapes. It uses nothing that needs Unity's main thread.</summary>
    internal sealed class CityBuilder
    {
        internal const double PerDegree = 111320;
        const float Step = 0.06f;
        const double Floor = 3.3, Chunk = 1000;
        const int Plain = 0, Windows = 1, Glass = 2;

        readonly Json scene, edits, facts, look;
        readonly byte[] trees;
        readonly CityPlan plan = new CityPlan();
        readonly double reach, zeroEast, zeroNorth, wide;
        readonly Dictionary<string, LayerPlan> chunks = new Dictionary<string, LayerPlan>();
        readonly Dictionary<string, Color32> colors = new Dictionary<string, Color32>();
        readonly Color32[] walls, roofs, tiles;
        readonly double glass;
        int painted;

        CityBuilder(Json place, Json scene, Json edits, Json facts, Json styles, byte[] trees, double? latitude, double? longitude, double radius)
        {
            this.scene = scene; this.edits = edits; this.facts = facts; this.trees = trees;
            double lat0 = place["center"].Numbers[0], lon0 = place["center"].Numbers[1], whole = place["reach"].Number();
            wide = PerDegree * Math.Cos(lat0 * Math.PI / 180);
            plan.id = place["id"].Text();
            plan.name = place["name"].Text();
            plan.centerLatitude = lat0;
            plan.centerLongitude = lon0;
            // A part of a city starts where its opening view on opencities.dev looks, which is its best-known spot.
            double[] known = radius > 0 && place["view"]["at"].Count == 2 ? place["view"]["at"].Numbers : place["center"].Numbers;
            plan.latitude = latitude ?? known[0];
            plan.longitude = longitude ?? known[1];
            plan.zeroEast = zeroEast = (plan.longitude - lon0) * wide;
            plan.zeroNorth = zeroNorth = (plan.latitude - lat0) * PerDegree;
            plan.reach = reach = radius > 0 ? radius : whole;
            if (Math.Max(Math.Abs(zeroEast), Math.Abs(zeroNorth)) - reach >= whole) throw new ArgumentException($"That spot is outside the map of {plan.name}.");
            plan.elevation = scene["hills"]["low"].Number(place["elevation"].Number());
            plan.credit = CreditOf(place);
            look = place["look"].Exists ? place["look"] : styles[place["style"].Text("city")].Exists ? styles[place["style"].Text("city")] : styles["city"];
            walls = Palette(look["walls"]);
            roofs = Palette(look["roofs"]);
            tiles = Palette(look["tiles"].Exists ? look["tiles"] : look["clay"]);
            glass = look["glass"].Number(1);
        }

        public static CityPlan Build(Json place, Json scene, Json edits, Json facts, Json styles, byte[] trees, double? latitude, double? longitude, double radius, bool withTrees)
        {
            var own = new CityBuilder(place, scene, edits, facts, styles, trees, latitude, longitude, radius);
            own.Land();
            own.Bridges();
            own.Buildings();
            if (withTrees) own.Trees();
            own.plan.layers.RemoveAll(l => l.mesh.Triangles == 0);
            return own.plan;
        }

        /// <summary>The same credit as in the npm package: OpenCities, then every source whose license asks for a name.</summary>
        internal static string CreditOf(Json place)
        {
            var names = place["sources"].Items.Where(s => s["license"].Text("").IndexOf("public domain", StringComparison.OrdinalIgnoreCase) < 0).Select(s => s["name"].Text("")).Where(s => s != "").Distinct();
            return $"Map: OpenCities (opencities.dev), {string.Join(", ", names.Select(n => "© " + n))}, data under the ODbL (opendatacommons.org/licenses/odbl)";
        }

        // ---- Reading ----

        Color32 Paint(string hex)
        {
            if (hex == null || hex.Length != 7 || hex[0] != '#') return new Color32(200, 196, 188, 255);
            if (!colors.TryGetValue(hex, out var own))
            {
                int all = int.TryParse(hex.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v) ? v : 0xc8c4bc;
                colors[hex] = own = new Color32((byte)(all >> 16), (byte)(all >> 8), (byte)all, 255);
            }
            return own;
        }
        Color32[] Palette(Json list) => list.Items.Select(c => Paint(c.Text())).ToArray();

        /// <summary>The corners of an outline that starts at the given number of a list, in meters from the middle and counterclockwise.</summary>
        List<Flat> Ring(double[] list, int from = 0)
        {
            var ring = new List<Flat>((list.Length - from) / 2);
            for (int i = from; i + 1 < list.Length; i += 2)
            {
                var p = new Flat(list[i] / 2 - zeroEast, list[i + 1] / 2 - zeroNorth);
                if (ring.Count == 0 || (p - ring[ring.Count - 1]).Length > 0.01) ring.Add(p);
            }
            while (ring.Count > 1 && (ring[0] - ring[ring.Count - 1]).Length <= 0.01) ring.RemoveAt(ring.Count - 1);
            if (Shapes.Area(ring) < 0) ring.Reverse();
            return ring;
        }

        static Flat Middle(List<Flat> ring)
        {
            Flat sum = default;
            foreach (Flat p in ring) sum += p;
            return sum * (1.0 / Math.Max(1, ring.Count));
        }
        bool Inside(Flat p) => Math.Abs(p.x) <= reach && Math.Abs(p.y) <= reach;

        // ---- The ground and what lies on it ----

        LayerPlan Layer(string name, Color32? color, float smooth = 0, bool solid = false)
        {
            var own = new LayerPlan { name = name, color = color, smooth = smooth, order = painted++, solid = solid };
            plan.layers.Add(own);
            return own;
        }

        void Land()
        {
            Color32 water = Paint("#3d6278"), sand = Paint("#e0d3b5"), soil = Paint(look["ground"].Text()), green = Paint(look["green"].Text());
            bool coastal = !scene["inland"].IsTrue && scene["land"].Items.Length > 0;
            var shores = coastal ? scene["land"].Items.Select(r => Ring(r.Numbers)).Where(r => r.Count > 2).ToList() : null;
            var ground = plan.ground = new Ground(scene["hills"], zeroEast, zeroNorth, reach, shores);

            bool mixed = ground.dry != null;
            var floor = Layer("Ground", mixed ? (Color32?)null : coastal ? water : soil, coastal && !mixed ? 0.6f : 0, true);
            // The real shore is drawn by the land layer. The coarse grid below keeps one corner away from it, or its steps would show.
            bool Dry(int k)
            {
                int i = k % ground.Row, j = k / ground.Row;
                for (int b = Math.Max(0, j - 1); b <= Math.Min(ground.Row - 1, j + 1); b++) for (int a = Math.Max(0, i - 1); a <= Math.Min(ground.Row - 1, i + 1); a++) if (!ground.dry[b * ground.Row + a]) return false;
                return true;
            }
            for (int k = 0; k < ground.up.Length; k++)
            {
                Flat p = ground.Corner(k);
                floor.mesh.Corner(p.x, ground.up[k], p.y);
                // The ground below the land has its color too, so the sea can't show through a hillside.
                if (mixed) { Color32 own = Dry(k) ? soil : water; own.a = 0; floor.mesh.Color(own); }
            }
            for (int j = 0; j + 1 < ground.Row; j++) for (int i = 0; i + 1 < ground.Row; i++)
            {
                int k = j * ground.Row + i;
                floor.mesh.Triangle(k, k + 1, k + ground.Row, 0, 1, 0);
                floor.mesh.Triangle(k + 1, k + ground.Row, k + ground.Row + 1, 0, 1, 0);
            }

            float above = 0;
            void Lay(string name, string field, Color32 color, float smooth = 0)
            {
                above += Step;
                Fill(Layer(name, color, smooth), scene[field], above);
            }
            if (coastal) Lay("Land", "land", soil);
            Lay("Parks", "green", green);
            // Beaches go below the water, because one around a lagoon is often drawn right across it.
            Lay("Sand", "sand", sand);
            Lay("Water", "water", water, 0.6f);
            Lay("Islands", "islands", green);
            Lay("Piers", "piers", soil);
            above += Step;
            Roads(Layer("Roads", Paint(look["road"].Text())), above);
        }

        void Fill(LayerPlan into, Json rings, float lift)
        {
            var spots = new List<Flat>();
            foreach (var item in rings.Items)
            {
                var ring = Shapes.Clip(Ring(item.Numbers), reach);
                if (ring == null) continue;
                foreach (int i in Shapes.Triangulate(ring)) spots.Add(ring[i]);
            }
            plan.ground.Drape(spots, lift, into.mesh);
        }

        void Roads(LayerPlan into, float lift)
        {
            var spots = new List<Flat>();
            foreach (var road in scene["roads"].Items)
            {
                double[] line = road.Numbers;
                for (int i = 1; i + 3 < line.Length; i += 2)
                {
                    Flat a = new Flat(line[i] / 2 - zeroEast, line[i + 1] / 2 - zeroNorth), b = new Flat(line[i + 2] / 2 - zeroEast, line[i + 3] / 2 - zeroNorth), d = b - a;
                    double length = d.Length;
                    if (length < 0.1 || !Cut(ref a, ref b)) continue;
                    d *= 1 / length;
                    // Each piece runs slightly long, so bends have no gaps.
                    Flat on = d * (line[0] * 0.3), side = new Flat(-d.y, d.x) * (line[0] / 2);
                    a -= on;
                    b += on;
                    foreach (Flat p in new[] { a - side, b - side, b + side, a - side, b + side, a + side }) spots.Add(p);
                }
            }
            plan.ground.Drape(spots, lift, into.mesh);
        }

        /// <summary>Keeps the part of a line inside the square. False when there is none.</summary>
        bool Cut(ref Flat a, ref Flat b)
        {
            double from = 0, to = 1;
            Flat d = b - a;
            if (!Side(a.x, d.x, ref from, ref to) || !Side(a.y, d.y, ref from, ref to) || from >= to) return false;
            Flat start = a;
            a = start + d * from;
            b = start + d * to;
            return true;
        }
        bool Side(double at, double by, ref double from, ref double to)
        {
            if (by == 0) return Math.Abs(at) <= reach;
            double p = (-reach - at) / by, q = (reach - at) / by;
            from = Math.Max(from, Math.Min(p, q));
            to = Math.Min(to, Math.Max(p, q));
            return true;
        }

        // ---- Pieces of the city, a square kilometer each, so a camera only draws what it sees ----

        MeshData Piece(string kind, Flat at, bool windows)
        {
            string name = $"{kind} {Math.Floor(at.x / Chunk)} {Math.Floor(at.y / Chunk)}";
            if (!chunks.TryGetValue(name, out var own))
            {
                chunks[name] = own = new LayerPlan { name = name, windows = windows, shadows = true, solid = kind != "Trees", smooth = kind == "Buildings" ? 0.1f : 0 };
                plan.layers.Add(own);
            }
            return own.mesh;
        }

        static readonly Vector3 Up = Vector3.up;
        static Vector3 At(Flat p, double up) => new Vector3((float)p.x, (float)up, (float)p.y);

        static void Quad(MeshData into, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 facing, Color32 color, Vector2 low = default, Vector2 high = default)
        {
            int i = into.Corner(a, facing, color, low);
            into.Corner(b, facing, color, new Vector2(high.x, low.y));
            into.Corner(c, facing, color, high);
            into.Corner(d, facing, color, new Vector2(low.x, high.y));
            into.Triangle(i, i + 1, i + 2, facing);
            into.Triangle(i, i + 2, i + 3, facing);
        }

        static void Beam(MeshData into, Vector3 a, Vector3 b, float half, Color32 color)
        {
            Vector3 along = (b - a).normalized, side = Vector3.Cross(along, Mathf.Abs(along.y) > 0.9f ? Vector3.right : Vector3.up).normalized, over = Vector3.Cross(side, along);
            for (int k = 0; k < 4; k++)
            {
                Vector3 n = k == 0 ? side : k == 1 ? over : k == 2 ? -side : -over, m = k % 2 == 0 ? over : side;
                Quad(into, a + (n + m) * half, a + (n - m) * half, b + (n - m) * half, b + (n + m) * half, n, color);
            }
        }

        void Bridges()
        {
            var decks = scene["decks"].Items;
            var paints = scene["deckColors"];
            var solid = new HashSet<int>(scene["banks"].Numbers.Select(v => (int)v));
            Color32 road = Bare(Paint(look["road"].Text())), concrete = Bare(Paint("#a3a29d"));
            for (int index = 0; index < decks.Length; index++)
            {
                double[] line = decks[index].Numbers;
                double width = line[0];
                bool cable = width < 2;
                float half = (float)(cable ? 0.3 : width / 2 + 0.8), thick = cable ? 0.6f : 1.4f;
                string own = paints[index].Text("");
                Color32 paint = own == "" ? concrete : Bare(Paint(own));
                var spots = new List<Vector3>();
                for (int i = 1; i + 2 < line.Length; i += 3) spots.Add(new Vector3((float)(line[i] / 2 - zeroEast), (float)(line[i + 2] / 2), (float)(line[i + 1] / 2 - zeroNorth)));
                for (int i = 0; i + 1 < spots.Count; i++)
                {
                    Vector3 a = spots[i], b = spots[i + 1];
                    var middle = new Flat((a.x + b.x) / 2, (a.z + b.z) / 2);
                    if (!Inside(middle) || (b - a).sqrMagnitude < 0.01f) continue;
                    var into = Piece("Bridges", middle, false);
                    Vector3 s = Across(spots, i) * half, t = Across(spots, i + 1) * half;
                    float Down(Vector3 p) => solid.Contains(index) ? Mathf.Min(p.y - 0.4f, plan.ground.At(p.x, p.z) - 1.5f) : p.y - thick;
                    Vector3 al = a - s, ar = a + s, bl = b - t, br = b + t;
                    Vector3 Under(Vector3 p) => new Vector3(p.x, Down(p), p.z);
                    Quad(into, al, ar, br, bl, Up, cable ? paint : road);
                    if (!solid.Contains(index)) Quad(into, Under(al), Under(ar), Under(br), Under(bl), -Up, paint);
                    Quad(into, Under(al), Under(bl), bl, al, -s.normalized, paint);
                    Quad(into, Under(ar), Under(br), br, ar, s.normalized, paint);
                }
            }
            foreach (var post in scene["posts"].Items)
            {
                double[] p = post.Numbers;
                if (p.Length < 3) continue;
                var at = new Flat(p[0] / 2 - zeroEast, p[1] / 2 - zeroNorth);
                if (!Inside(at)) continue;
                double low = plan.ground.At(at.x, at.y) - 1, high = p[2] / 2;
                if (high > low) Beam(Piece("Bridges", at, false), At(at, low), At(at, high), 0.9f, concrete);
            }
        }

        static Vector3 Across(List<Vector3> line, int i)
        {
            Vector3 d = line[Math.Min(line.Count - 1, i + 1)] - line[Math.Max(0, i - 1)];
            var side = new Vector3(d.z, 0, -d.x);
            return side.sqrMagnitude > 1e-8f ? side.normalized : Vector3.right;
        }

        // ---- Buildings ----

        /// <summary>One upright block of a building. Heights are in meters above the ground at the building.</summary>
        sealed class Part
        {
            public double top, bottom, rise;
            /// <summary>0 flat, 1 pointed, 2 dome, 3 gable, 4 slope, 5 mansard.</summary>
            public int roof;
            public double turn;
            /// <summary>0 likely, 1 glass, 2 bands, 3 none, 4 windows, 5 lit.</summary>
            public int look;
            public string wall, cover;
            public List<Flat> ring;
        }

        void Buildings()
        {
            var shaped = new Dictionary<string, Json>();
            foreach (var pair in edits["buildings"].Fields) if (pair.Value["sections"].Items.Length > 0) shaped[pair.Value["id"].Text(pair.Key)] = pair.Value;

            var plain = scene["buildings"].Items;
            for (int i = 0; i < plain.Length; i++)
            {
                string id = plain[i][0].Text();
                if (id != null && shaped.ContainsKey(id)) continue;
                var ring = Ring(plain[i].Numbers, 2);
                if (ring.Count < 3 || !Inside(Middle(ring))) continue;
                var own = new Part { top = plain[i].Numbers[1] / 2, ring = ring };
                Pitch(own, i);
                Add(id, i, new List<Part> { own }, true);
            }

            var groups = new Dictionary<int, List<Part>>();
            var ids = new Dictionary<int, string>();
            foreach (var part in scene["parts"].Items)
            {
                string id = part[9].Text();
                if (id != null && shaped.ContainsKey(id)) continue;
                double[] p = part.Numbers;
                var ring = Ring(p, 10);
                if (ring.Count < 3) continue;
                int group = (int)p[8];
                if (!groups.TryGetValue(group, out var own)) { groups[group] = own = new List<Part>(); ids[group] = id; }
                own.Add(new Part { top = p[0] / 2, bottom = p[1] / 2, roof = (int)p[2], rise = p[3] / 2, turn = p[4], look = (int)p[5], wall = part[6].Text(""), cover = part[7].Text(""), ring = ring });
            }
            foreach (var pair in groups) if (Inside(Middle(pair.Value.SelectMany(p => p.ring).ToList()))) Add(ids[pair.Key], 100000 + pair.Key, pair.Value, false);

            int number = 200000;
            foreach (var pair in shaped)
            {
                var own = new List<Part>();
                foreach (var s in pair.Value["sections"].Items)
                {
                    var ring = s["outline"].Items.Select(p => ToFlat(p.Numbers[0], p.Numbers[1])).ToList();
                    if (ring.Count < 3) continue;
                    if (Shapes.Area(ring) < 0) ring.Reverse();
                    int roof = Array.IndexOf(new[] { "flat", "pointed", "dome", "gable", "slope" }, s["roof"].Text("flat"));
                    int windows = Array.IndexOf(new[] { "auto", "glass", "bands", "none", "separate", "lit" }, s["windows"].Text("auto"));
                    own.Add(new Part { top = s["top"].Number(), bottom = s["base"].Number(), roof = Math.Max(0, roof), rise = s["roofHeight"].Number(), turn = roof == 3 ? (s["ridge"].Text() == "short" ? 1 : 0) : s["slopeToward"].Number(), look = Math.Max(0, windows), wall = s["wall"].Text(""), cover = s["roofColor"].Text(""), ring = ring });
                }
                number++;
                if (own.Count > 0 && Inside(Middle(own.SelectMany(p => p.ring).ToList()))) Add(pair.Key, number, own, false);
            }

            var models = scene["models"].Items;
            for (int i = 0; i < models.Length; i++) if (models[i]["id"].Text() is var id && (id == null || !shaped.ContainsKey(id))) Model(models[i], id, i);
            foreach (var taper in scene["tapers"].Items) Taper(taper, number++);
            foreach (var beam in scene["beams"].Items)
            {
                double[] b = beam.Numbers;
                if (b.Length < 8) continue;
                Vector3 from = new Vector3((float)(b[2] / 2 - zeroEast), (float)(b[4] / 2), (float)(b[3] / 2 - zeroNorth)), to = new Vector3((float)(b[5] / 2 - zeroEast), (float)(b[7] / 2), (float)(b[6] / 2 - zeroNorth));
                var middle = new Flat((from.x + to.x) / 2, (from.z + to.z) / 2);
                if (Inside(middle)) Beam(Piece("Buildings", middle, true), from, to, (float)b[1], Bare(Paint(beam[0].Text())));
            }
            foreach (var bowl in scene["stadiums"].Items) Stadium(bowl.Numbers);
        }

        Flat ToFlat(double latitude, double longitude) => new Flat((longitude - plan.centerLongitude) * wide - zeroEast, (latitude - plan.centerLatitude) * PerDegree - zeroNorth);

        CityBuilding Record(string id, double height, List<Flat[]> outlines, double foot)
        {
            double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
            foreach (var ring in outlines) foreach (Flat p in ring) { x0 = Math.Min(x0, p.x); x1 = Math.Max(x1, p.x); y0 = Math.Min(y0, p.y); y1 = Math.Max(y1, p.y); }
            var fact = id == null ? null : facts[id];
            string name = id == null ? null : edits["buildings"][id]["name"].Text() ?? fact["name"].Text();
            var own = new CityBuilding(id, name, fact?["use"].Text(), (float)height, new Vector3((float)((x0 + x1) / 2), (float)foot, (float)((y0 + y1) / 2)), (float)Math.Max(x1 - x0, y1 - y0), outlines);
            plan.buildings.Add(own);
            return own;
        }

        /// <summary>Gives a small, simple, low house a pitched tile roof. Typical of the place, not recorded for each building.</summary>
        void Pitch(Part p, int index)
        {
            if (tiles.Length == 0 || p.top > 10) return;
            double area = Shapes.Area(p.ring);
            if (area > 1100) return;
            Flat along = Longest(p.ring, out _);
            Span(p.ring, along, out double a, out double b);
            Span(p.ring, new Flat(-along.y, along.x), out double c, out double d);
            double narrow = Math.Min(b - a, d - c);
            if (narrow > 26 || area < (b - a) * (d - c) * 0.78 || Shapes.Roll(index, 7) > 0.85) return;
            p.rise = Math.Min(3.4, narrow * 0.2);
            p.top += p.rise;
            p.roof = 1;
        }

        static Flat Longest(List<Flat> ring, out double length)
        {
            Flat best = new Flat(1, 0);
            length = 0;
            for (int i = 0; i < ring.Count; i++)
            {
                Flat d = ring[(i + 1) % ring.Count] - ring[i];
                double l = d.Length;
                if (l > length) { length = l; best = d * (1 / l); }
            }
            return best;
        }
        static void Span(List<Flat> ring, Flat axis, out double low, out double high)
        {
            low = double.MaxValue; high = double.MinValue;
            foreach (Flat p in ring) { double v = p.Dot(axis); low = Math.Min(low, v); high = Math.Max(high, v); }
        }

        void Add(string id, int number, List<Part> parts, bool drawnPlain)
        {
            // Sections of one building share its footing, or they would step apart on a slope.
            double foot = double.MaxValue, sum = 0, height = 0;
            int count = 0;
            bool standing = parts.Any(p => p.bottom <= 0);
            foreach (var p in parts)
            {
                height = Math.Max(height, p.top);
                if (standing && p.bottom > 0) continue;
                foreach (Flat q in p.ring) { double g = plan.ground.At(q.x, q.y); foot = Math.Min(foot, g); sum += g; count++; }
            }
            double lift = sum / count - foot, seed = number * 7.31 % 97, roll = Shapes.Roll(number, drawnPlain ? 1 : 5);
            var into = Piece("Buildings", Middle(parts[0].ring), true);
            foreach (var p in parts)
            {
                int kind = p.look == 1 ? Glass : p.look == 3 ? Plain : p.look != 0 ? Windows : roll < GlassShare(height) * glass && string.IsNullOrEmpty(p.wall) ? Glass : Windows;
                Block(into, p, foot, p.bottom > 0 ? p.bottom + lift : 0, p.top + lift, kind, seed, height, number);
            }
            Record(id, height, parts.Select(p => p.ring.ToArray()).ToList(), foot);
        }

        static double GlassShare(double height) => height > 60 ? 0.42 : height > 18 ? 0.14 : 0.03;

        /// <summary>The color of a wall or roof that nobody recorded is typical of the place. A recorded one is only made a little softer.</summary>
        Color32 Tone(string recorded, bool roof, double seed, double height, int kind)
        {
            double r, g, b;
            if (!string.IsNullOrEmpty(recorded))
            {
                Color32 own = Paint(recorded);
                double gray = (own.r * 0.3 + own.g * 0.59 + own.b * 0.11) * 0.25;
                r = own.r * 0.75 + gray; g = own.g * 0.75 + gray; b = own.b * 0.75 + gray;
            }
            else
            {
                var list = roof ? roofs : walls;
                double pick = Shapes.Roll(seed, 1.7), shade = 0.93 + 0.14 * Shapes.Roll(seed, 8.1);
                Color32 own = list[(int)(pick * list.Length)];
                r = own.r * shade; g = own.g * shade; b = own.b * shade;
                if (!roof)
                {
                    // Towers are mostly stone, concrete and metal, rarely brick.
                    double t = Math.Min(1, Math.Max(0, (height - 40) / 35)), k = t * t * (3 - 2 * t) * 0.8, gray = (r * 0.3 + g * 0.59 + b * 0.11) * 0.7 + 51;
                    r += (gray * 1.03 - r) * k; g += (gray - g) * k; b += (gray * 0.95 - b) * k;
                    if (kind == Glass) { r = r * 0.45 + 63; g = g * 0.45 + 77; b = b * 0.45 + 88; }
                }
            }
            return new Color32(Byte(r), Byte(g), Byte(b), (byte)(roof || kind == Plain ? 0 : 255));
        }
        static byte Byte(double v) => (byte)Math.Min(255, Math.Max(0, Math.Round(v)));
        /// <summary>A color without windows on it.</summary>
        static Color32 Bare(Color32 c) => new Color32(c.r, c.g, c.b, 0);

        void Block(MeshData into, Part p, double foot, double bottom, double top, int kind, double seed, double height, int number)
        {
            var ring = p.ring;
            double rise = Math.Min(p.rise, top - bottom), eaves = top - rise;
            Color32 wall = Tone(p.wall, false, seed, height, kind), plainWall = Bare(wall);
            Color32 cover = !string.IsNullOrEmpty(p.cover) ? Bare(Tone(p.cover, true, seed, height, kind)) : p.roof == 0 ? Tone(null, true, seed, height, kind)
                : tiles.Length > 0 && p.roof != 5 && height < 25 && string.IsNullOrEmpty(p.wall) ? Bare(tiles[(int)(Shapes.Roll(number, 8) * tiles.Length)]) : p.roof == 5 ? Tone(null, true, seed, height, kind) : plainWall;
            Flat c = Middle(ring);
            int n = ring.Count;

            void Face(Flat a, double ua, Flat b, double ub, Flat d, double ud)
            {
                Vector3 pa = At(a, ua + foot), pb = At(b, ub + foot), pd = At(d, ud + foot), normal = Vector3.Cross(pb - pa, pd - pa);
                if (normal.sqrMagnitude < 1e-6f) return;
                normal.Normalize();
                double away = normal.x * ((a.x + b.x + d.x) / 3 - c.x) + normal.z * ((a.y + b.y + d.y) / 3 - c.y);
                if (Mathf.Abs(normal.y) > 0.02f ? normal.y < 0 : away < 0) normal = -normal;
                int i = into.Corner(pa, normal, cover);
                into.Corner(pb, normal, cover);
                into.Corner(pd, normal, cover);
                into.Triangle(i, i + 1, i + 2, normal);
            }
            void Cover(List<Flat> shape, Func<Flat, double> up)
            {
                var order = Shapes.Triangulate(shape);
                for (int i = 0; i < order.Count; i += 3) Face(shape[order[i]], up(shape[order[i]]), shape[order[i + 1]], up(shape[order[i + 1]]), shape[order[i + 2]], up(shape[order[i + 2]]));
            }

            Flat along = Longest(ring, out double longest), across = new Flat(-along.y, along.x);
            Span(ring, along, out double l0, out double l1);
            Span(ring, across, out double w0, out double w1);
            if ((p.roof == 1 || p.roof == 3) && (w1 - w0 > l1 - l0) != (p.roof == 3 && p.turn == 1))
            {
                (along, across) = (across, along);
                (l0, l1, w0, w1) = (w0, w1, l0, l1);
            }
            var outline = ring;
            Func<Flat, double> upTo = _ => eaves;
            int roof = rise > 0 ? p.roof : 0;
            // One ridge doesn't fit an L or a building around a courtyard. Those slope at the edges and are flat on top.
            bool bent = roof == 1 && Shapes.Area(ring) < (l1 - l0) * (w1 - w0) * 0.62;
            if (roof == 5 || bent)
            {
                // A mansard is steep on the sides that face a street, with nearly flat metal above. Walls shared with a neighbor go straight up.
                var free = new bool[n];
                for (int i = 0; i < n; i++) free[i] = bent || Math.Floor(p.turn / Math.Pow(2, i)) % 2 == 0;
                List<Flat> deck = null;
                for (double by = rise * (bent ? 1.3 : 0.45); deck == null && by > 0.4; by *= bent ? 0.6 : 0)
                {
                    deck = Shapes.SetBack(ring, free, by);
                    if (bent && deck != null && !Shapes.KeepsAway(ring, deck, by)) deck = null;
                }
                if (deck == null) roof = 0;
                else
                {
                    for (int i = 0; i < n; i++)
                    {
                        int j = (i + 1) % n;
                        Face(ring[i], eaves, ring[j], eaves, deck[j], top);
                        Face(ring[i], eaves, deck[j], top, deck[i], top);
                    }
                    Cover(deck, _ => top);
                }
            }
            if (roof == 4)
            {
                double bearing = p.turn * Math.PI / 180;
                var down = new Flat(Math.Sin(bearing), Math.Cos(bearing));
                Span(ring, down, out double low, out double high);
                upTo = q => eaves + rise * (high - q.Dot(down)) / Math.Max(1e-6, high - low);
                Cover(ring, upTo);
            }
            else if (roof == 3)
            {
                double ridge = (w0 + w1) / 2, half = Math.Max(1e-6, (w1 - w0) / 2);
                upTo = q => eaves + rise * (1 - Math.Min(1, Math.Abs(q.Dot(across) - ridge) / half));
                // Split the outline where the ridge crosses it, so both slopes stay flat.
                outline = new List<Flat>(n + 4);
                for (int i = 0; i < n; i++)
                {
                    Flat a = ring[i], b = ring[(i + 1) % n];
                    double f = a.Dot(across) - ridge, g = b.Dot(across) - ridge;
                    outline.Add(a);
                    if (f * g < -1e-6) outline.Add(a + (b - a) * (f / (f - g)));
                }
                foreach (int s in new[] { 1, -1 }) Cover(outline.Where(q => (q.Dot(across) - ridge) * s > -1e-3).ToList(), upTo);
            }
            else if (roof == 1 && !bent)
            {
                double length = (l1 - l0) / 2, width = (w1 - w0) / 2, ridge = length > width * 1.4 ? length - width : 0, mid = (l0 + l1) / 2;
                Flat Tip(Flat q) => ridge == 0 ? c : along * (mid + Math.Max(-ridge, Math.Min(ridge, q.Dot(along) - mid))) + across * ((w0 + w1) / 2);
                for (int i = 0; i < n; i++)
                {
                    Flat a = ring[i], b = ring[(i + 1) % n], ta = Tip(a), tb = Tip(b);
                    Face(a, eaves, b, eaves, tb, top);
                    Face(a, eaves, tb, top, ta, top);
                }
            }
            else if (roof == 2)
            {
                const int rows = 7;
                for (int k = 0; k < rows; k++)
                {
                    double t = k * Math.PI / 2 / rows, u = (k + 1) * Math.PI / 2 / rows, low = eaves + rise * Math.Sin(t), high = eaves + rise * Math.Sin(u);
                    for (int i = 0; i < n; i++)
                    {
                        Flat a = ring[i] - c, b = ring[(i + 1) % n] - c;
                        Face(c + a * Math.Cos(t), low, c + b * Math.Cos(t), low, c + b * Math.Cos(u), high);
                        Face(c + a * Math.Cos(t), low, c + b * Math.Cos(u), high, c + a * Math.Cos(u), high);
                    }
                }
            }
            else if (roof == 0)
            {
                upTo = _ => top;
                // A flat roof sits a little below the top of a wide wall.
                double deck = top - bottom > 7 && longest > 9 && kind != Plain ? top - 1 : top;
                int first = into.Count;
                foreach (Flat q in ring) into.Corner(At(q, deck + foot), Up, cover);
                var order = Shapes.Triangulate(ring);
                for (int i = 0; i < order.Count; i += 3) into.Triangle(first + order[i], first + order[i + 1], first + order[i + 2], Up);
            }
            if (bottom > 0)
            {
                // Something may stand on legs or hang over a street, so it has an underside.
                int first = into.Count;
                foreach (Flat q in ring) into.Corner(At(q, bottom + foot), -Up, plainWall);
                var order = Shapes.Triangulate(ring);
                for (int i = 0; i < order.Count; i += 3) into.Triangle(first + order[i], first + order[i + 1], first + order[i + 2], -Up);
            }

            double bay = kind == Glass ? 1.9 : 3.2, bays = 0;
            for (int i = 0; i < outline.Count; i++)
            {
                Flat a = outline[i], b = outline[(i + 1) % outline.Count], d = b - a;
                double length = d.Length;
                if (length < 0.01) continue;
                // Each long wall holds a whole number of windows. Short pieces of a curve share them.
                bool whole = length > bay * 1.5;
                double from = whole ? Math.Ceiling(bays) : bays, to = from + (whole ? Math.Round(length / bay) : length / bay), ha = upTo(a), hb = upTo(b);
                var normal = new Vector3((float)(d.y / length), 0, (float)(-d.x / length));
                int k = into.Corner(At(a, bottom + foot), normal, wall, new Vector2((float)from, (float)(bottom / Floor)));
                into.Corner(At(b, bottom + foot), normal, wall, new Vector2((float)to, (float)(bottom / Floor)));
                into.Corner(At(b, hb + foot), normal, wall, new Vector2((float)to, (float)(hb / Floor)));
                into.Corner(At(a, ha + foot), normal, wall, new Vector2((float)from, (float)(ha / Floor)));
                into.Triangle(k, k + 1, k + 2, normal);
                into.Triangle(k, k + 2, k + 3, normal);
                bays = to;
            }
        }

        /// <summary>A landmark's true shape. Its heights count from the map's zero.</summary>
        void Model(Json model, string id, int index)
        {
            double[] steps = model["corners"].Numbers;
            var at = new Vector3[steps.Length / 3];
            double e = 0, u = 0, h = 0, high = double.MinValue;
            var middle = new List<Flat>(at.Length);
            for (int i = 0; i < at.Length; i++)
            {
                e += steps[i * 3]; u += steps[i * 3 + 1]; h += steps[i * 3 + 2];
                var p = new Flat(e / 10 - zeroEast, h / 10 - zeroNorth);
                at[i] = At(p, u / 10);
                high = Math.Max(high, u / 10);
                middle.Add(p);
            }
            Flat center = Middle(middle);
            if (at.Length == 0 || !Inside(center)) return;
            double foot = model["foot"].Number() / 10;
            var into = Piece("Buildings", center, true);
            var faces = model["faces"].Items;
            // Faces that meet gently share their light, so domes look round.
            var around = new List<Vector3>[at.Length];
            foreach (var face in faces)
            {
                double[] f = face.Numbers;
                for (int i = 2; i + 2 < f.Length; i += 3)
                {
                    Vector3 cross = Facing(at, f, i);
                    for (int k = 0; k < 3; k++) (around[(int)f[i + k]] ??= new List<Vector3>()).Add(cross);
                }
            }
            var outlines = new List<Flat[]>();
            float gentle = Mathf.Cos(38 * Mathf.Deg2Rad);
            foreach (var face in faces)
            {
                double[] f = face.Numbers;
                string kind = face[1].Text("plain");
                bool windows = kind == "windows" || kind == "glass" || kind == "bands" || kind == "stone";
                Color32 paint = Tone(face[0].Text(""), false, 11 + index % 89, high - foot, kind == "glass" ? Glass : windows ? Windows : Plain);
                for (int i = 2; i + 2 < f.Length; i += 3)
                {
                    Vector3 cross = Facing(at, f, i), normal = cross.normalized;
                    if (normal == Vector3.zero) continue;
                    Color32 own = Mathf.Abs(normal.y) > 0.5f ? Bare(paint) : paint;
                    float side = Mathf.Max(0.2f, Mathf.Sqrt(normal.x * normal.x + normal.z * normal.z));
                    int first = into.Count;
                    for (int k = 0; k < 3; k++)
                    {
                        int v = (int)f[i + k];
                        Vector3 light = Vector3.zero, p = at[v];
                        foreach (Vector3 other in around[v]) if (Vector3.Dot(other.normalized, normal) > gentle) light += other;
                        into.Corner(p, light.sqrMagnitude > 0 ? light.normalized : normal, own, new Vector2((p.x * normal.z - p.z * normal.x) / side / 3.2f, (float)((p.y - foot) / Floor)));
                    }
                    into.Triangle(first, first + 1, first + 2, normal);
                    if (Mathf.Abs(normal.y) > 0.05f) outlines.Add(new[] { middle[(int)f[i]], middle[(int)f[i + 1]], middle[(int)f[i + 2]] });
                }
            }
            Record(id, high - foot, outlines.Count > 0 ? outlines : new List<Flat[]> { middle.ToArray() }, foot);
        }
        /// <summary>Which way a triangle faces, as long as twice its area. Unity's axes are a mirror image of the file's, so the corners go the other way round.</summary>
        static Vector3 Facing(Vector3[] at, double[] f, int i) => Vector3.Cross(at[(int)f[i + 2]] - at[(int)f[i]], at[(int)f[i + 1]] - at[(int)f[i]]);

        /// <summary>A tower that narrows smoothly.</summary>
        void Taper(Json taper, int number)
        {
            var levels = taper["levels"].Items;
            if (levels.Length < 2) return;
            var rings = levels.Select(l => { var ring = new List<Flat>(); for (int i = 1; i + 1 < l.Numbers.Length; i += 2) ring.Add(new Flat(l.Numbers[i] / 2 - zeroEast, l.Numbers[i + 1] / 2 - zeroNorth)); return ring; }).ToArray();
            Flat c = Middle(rings[0]);
            int n = rings[0].Count;
            if (n < 3 || !Inside(c) || rings.Any(r => r.Count != n)) return;
            double foot = plan.ground.At(rings[0][0].x, rings[0][0].y), top = levels[levels.Length - 1].Numbers[0] / 2;
            Color32 paint = Paint(taper["color"].Text());
            var into = Piece("Buildings", c, true);
            for (int l = 0; l + 1 < rings.Length; l++)
            {
                double low = levels[l].Numbers[0] / 2, high = levels[l + 1].Numbers[0] / 2, along = 0;
                for (int i = 0; i < n; i++)
                {
                    int j = (i + 1) % n;
                    Vector3 a = At(rings[l][i], low + foot), b = At(rings[l][j], low + foot), d = At(rings[l + 1][j], high + foot), e = At(rings[l + 1][i], high + foot);
                    Vector3 normal = Vector3.Cross(b - a, e - a);
                    if (normal.sqrMagnitude < 1e-8f) normal = Vector3.Cross(b - a, d - a);
                    normal.Normalize();
                    if (Vector3.Dot(normal, a - At(c, low + foot)) < 0) normal = -normal;
                    double to = along + (rings[0][j] - rings[0][i]).Length / 1.9;
                    Quad(into, a, b, d, e, normal, paint, new Vector2((float)along, (float)(low / Floor)), new Vector2((float)to, (float)(high / Floor)));
                    along = to;
                }
            }
            var last = rings[rings.Length - 1];
            int first = into.Count;
            foreach (Flat q in last) into.Corner(At(q, top + foot), Up, Bare(paint));
            var order = Shapes.Triangulate(last);
            for (int i = 0; i < order.Count; i += 3) into.Triangle(first + order[i], first + order[i + 1], first + order[i + 2], Up);
            Record(null, top, new List<Flat[]> { rings[0].ToArray() }, foot);
        }

        /// <summary>An outside wall, then seating that slopes down to the field.</summary>
        void Stadium(double[] bowl)
        {
            var ring = Ring(bowl, 1);
            if (ring.Count < 3) return;
            Flat c = Middle(ring);
            if (!Inside(c)) return;
            double foot = ring.Min(p => (double)plan.ground.At(p.x, p.y)), tall = bowl[0];
            Color32 wall = Tone(null, false, 11, 30, Windows), seats = Bare(Paint("#9a9c9e"));
            var into = Piece("Buildings", c, true);
            for (int i = 0; i < ring.Count; i++)
            {
                Flat a = ring[i], b = ring[(i + 1) % ring.Count], d = b - a;
                double length = d.Length;
                if (length < 0.01) continue;
                var normal = new Vector3((float)(d.y / length), 0, (float)(-d.x / length));
                Quad(into, At(a, foot), At(b, foot), At(b, foot + tall), At(a, foot + tall), normal, wall, Vector2.zero, new Vector2((float)Math.Round(length / 3.2), (float)(tall / Floor)));
                Flat ia = c + (a - c) * 0.62, ib = c + (b - c) * 0.62;
                Quad(into, At(a, foot + tall), At(b, foot + tall), At(ib, foot + 2), At(ia, foot + 2), new Vector3(-normal.x * 0.4f, 0.9f, -normal.z * 0.4f).normalized, seats);
            }
            Record(null, tall, new List<Flat[]> { ring.ToArray() }, foot);
        }

        // ---- Trees ----

        void Trees()
        {
            bool conifers = look["conifers"].IsTrue;
            Color32 bark = Paint("#6b5a48"), palm = Paint("#6d8748");
            Color32[] crowns = { Paint("#5f7a45"), Paint("#56713f"), Paint("#6b8449") }, needles = { Paint("#45603f"), Paint("#3e583b") };
            for (int i = 0; i + 5 < trees.Length; i += 6)
            {
                double x = (short)(trees[i] | trees[i + 1] << 8) / 2.0, y = (short)(trees[i + 2] | trees[i + 3] << 8) / 2.0;
                int about = (short)(trees[i + 4] | trees[i + 5] << 8);
                var at = new Flat(x - zeroEast, y - zeroNorth);
                if (!Inside(at)) continue;
                float tall = about % 1000 / 10f, size = tall * (float)(0.85 + 0.3 * Shapes.Roll(x, y)), foot = plan.ground.At(at.x, at.y), turn = (float)(Shapes.Roll(y, x) * 6.28);
                // The numbers are the shapes of trees.bin: 0 is usual for the place, 2 is a cone and 3 is a palm.
                int shape = about / 1000;
                bool isPalm = shape == 3, isCone = shape == 2 || (shape == 0 && conifers);
                double pick = Shapes.Roll(x + y, 3);
                Color32 tone = isPalm ? palm : isCone ? needles[(int)(pick * needles.Length)] : crowns[(int)(pick * crowns.Length)];
                var into = Piece("Trees", at, false);
                Vector3 root = At(at, foot);
                Spike(into, root, 0, isPalm ? 0.9f * tall : 0.45f * tall, size * 0.028f, size * 0.016f, 3, turn, bark);
                if (isPalm) Crown(into, root, 0.8f * tall, 0.9f * tall, tall, size * 0.26f, turn, tone);
                else if (isCone) Crown(into, root, 0.12f * tall, 0.2f * tall, tall, size * 0.2f, turn, tone);
                else Crown(into, root, 0.3f * tall, 0.62f * tall, tall, size * 0.3f, turn, tone);
            }
        }

        static void Spike(MeshData into, Vector3 root, float low, float high, float wide, float narrow, int sides, float turn, Color32 color)
        {
            int first = into.Count;
            for (int k = 0; k < sides; k++)
            {
                float a = turn + k * Mathf.PI * 2 / sides;
                var n = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                into.Corner(root + n * wide + Up * low, n, color);
                into.Corner(root + n * narrow + Up * high, n, color);
            }
            for (int k = 0; k < sides; k++)
            {
                int a = first + k * 2, b = first + (k + 1) % sides * 2;
                float m = turn + (k + 0.5f) * Mathf.PI * 2 / sides;
                var n = new Vector3(Mathf.Cos(m), 0, Mathf.Sin(m));
                into.Triangle(a, b, b + 1, n);
                into.Triangle(a, b + 1, a + 1, n);
            }
        }

        static void Crown(MeshData into, Vector3 root, float low, float middle, float high, float wide, float turn, Color32 color)
        {
            const int sides = 6;
            int first = into.Count;
            into.Corner(root + Up * low, -Up, color);
            into.Corner(root + Up * high, Up, color);
            for (int ring = 0; ring < 2; ring++) for (int k = 0; k < sides; k++)
            {
                float a = turn + (k + ring * 0.5f) * Mathf.PI * 2 / sides, r = ring == 0 ? wide : wide * 0.72f, y = ring == 0 ? middle : middle + (high - middle) * 0.62f;
                if (high - middle > wide * 2.5f && ring == 1) r = wide * 0.38f;
                var n = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                into.Corner(root + n * r + Up * y, (n + Up * (ring == 0 ? 0.1f : 0.8f)).normalized, color);
            }
            for (int k = 0; k < sides; k++)
            {
                int a = first + 2 + k, b = first + 2 + (k + 1) % sides, c = a + sides, d = b + sides;
                float m = turn + (k + 0.5f) * Mathf.PI * 2 / sides;
                var n = new Vector3(Mathf.Cos(m), 0, Mathf.Sin(m));
                into.Triangle(first, a, b, n - Up);
                into.Triangle(a, b, c, n + Up * 0.2f);
                into.Triangle(b, d, c, n + Up * 0.2f);
                into.Triangle(c, d, first + 1, n + Up);
            }
        }
    }
}
