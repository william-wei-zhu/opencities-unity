using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Rendering;

namespace OpenCities
{
    /// <summary>
    /// Puts a real city under this object. One unit is a meter, x is east, y is up and z is north.
    /// The city data needs a visible credit, which the component shows by itself.
    /// </summary>
    [ExecuteAlways, DisallowMultipleComponent, AddComponentMenu("OpenCities/Open City")]
    public sealed class OpenCity : MonoBehaviour
    {
        [Tooltip("Which place to load, such as pt/lisbon. The list in the inspector has them all.")]
        public string place = "pt/lisbon";
        [Tooltip("Choose the middle yourself. Otherwise it is the best-known spot of the city, or the middle of the map when all of it loads.")]
        public bool customCenter;
        public double latitude = 38.7098;
        public double longitude = -9.136;
        [Min(0), Tooltip("Meters to the north, east, south and west of the middle. 0 loads the whole map, which can be more than ten kilometers wide.")]
        public float radius = 1500;
        [Tooltip("Load the city when the game starts.")]
        public bool loadOnStart = true;
        public bool trees = true;
        [Tooltip("Lets things stand on the ground and bump into buildings.")]
        public bool colliders = true;
        [Tooltip("The data's license (ODbL) requires a credit that people can see. Turn this off only if your game shows the text of Credit somewhere else that is easy to find.")]
        public bool showCredit = true;
        [Tooltip("Where the place folders are, if you serve your own copy.")]
        public string home = OpenCitiesPlaces.Home;
        public UnityEvent onLoaded = new UnityEvent();

        CityPlan plan;
        GameObject root;
        readonly List<UnityEngine.Object> made = new List<UnityEngine.Object>();
        int turn;

        public bool IsLoading { get; private set; }
        public bool IsLoaded => plan != null;
        /// <summary>Why the last load failed. Null when it didn't.</summary>
        public string Error { get; private set; }
        /// <summary>The name of the loaded place, such as "Lisbon".</summary>
        public string CityName => plan?.name;
        /// <summary>The credit that the data's license requires wherever people can see the city.</summary>
        public string Credit => plan?.credit;
        /// <summary>Meters above the sea where this object's height 0 is.</summary>
        public double Elevation => plan?.elevation ?? 0;
        /// <summary>Meters from the middle to each side of the loaded square.</summary>
        public float Reach => (float)(plan?.reach ?? 0);
        public IReadOnlyList<CityBuilding> Buildings => plan != null ? plan.buildings : (IReadOnlyList<CityBuilding>)Array.Empty<CityBuilding>();

        async void Start()
        {
            if (!Application.isPlaying || !loadOnStart || IsLoading || IsLoaded) return;
            try { await Load(); }
            catch (Exception e) { Debug.LogError($"OpenCities: {e.Message}", this); }
        }

        void OnDisable() { if (!Application.isPlaying) Clear(); }
        void OnDestroy() => Clear();

        /// <summary>Loads the place with these settings, in place of what was there. A later call replaces an earlier one that is still loading.</summary>
        public async Task Load()
        {
            int mine = ++turn;
            string id = (place ?? "").Trim(), from = (string.IsNullOrWhiteSpace(home) ? OpenCitiesPlaces.Home : home).TrimEnd('/');
            Error = null;
            IsLoading = true;
            try
            {
                if (!Regex.IsMatch(id, "^[a-z0-9-]+/[a-z0-9-]+$")) throw new ArgumentException($"\"{id}\" is not a place. Use an id such as pt/lisbon.");
                double? lat = customCenter ? latitude : (double?)null, lon = customCenter ? longitude : (double?)null;
                double wide = radius;
                bool withTrees = trees;
                string folder = $"{from}/{id}";
                var about = Json.Parse(await OpenCitiesPlaces.Text($"{folder}/place.json"));
                if (mine != turn || !this) return;
                string files = about["files"].Text(folder);
                var scene = OpenCitiesPlaces.Text($"{files}/scene.json");
                var edits = OpenCitiesPlaces.Text($"{folder}/edits.json", "{}");
                var facts = OpenCitiesPlaces.Text($"{folder}/facts.json", "{}");
                var forest = withTrees ? OpenCitiesPlaces.Bytes($"{files}/trees.bin", false) : Task.FromResult<byte[]>(null);
                await Task.WhenAll(scene, edits, facts, forest);
                if (mine != turn || !this) return;
                string styles = Resources.Load<TextAsset>("OpenCities/styles").text;
                CityPlan Work() => CityBuilder.Build(about, Json.Parse(scene.Result), Json.Parse(edits.Result), Json.Parse(facts.Result), Json.Parse(styles), forest.Result ?? new byte[0], lat, lon, wide, withTrees);
#if UNITY_WEBGL && !UNITY_EDITOR
                // A web page has only one thread.
                await Task.Yield();
                var own = Work();
#else
                var own = await Task.Run(Work);
#endif
                if (mine != turn || !this) return;
                Remove();
                Show(own);
                plan = own;
                if (Application.isPlaying) onLoaded?.Invoke();
            }
            catch (Exception e)
            {
                if (mine != turn) return;
                Error = e.Message;
                throw;
            }
            finally { if (mine == turn) IsLoading = false; }
        }

        /// <summary>Takes the city away and frees its memory.</summary>
        public void Clear()
        {
            turn++;
            IsLoading = false;
            Remove();
        }

        void Remove()
        {
            plan = null;
            foreach (var own in made) Away(own);
            made.Clear();
            Away(root);
            root = null;
        }
        static void Away(UnityEngine.Object own)
        {
            if (!own) return;
            if (Application.isPlaying) Destroy(own);
            else DestroyImmediate(own);
        }

        void Show(CityPlan own)
        {
            // In the editor the city is only a preview, so it never makes the scene file larger.
            var flags = Application.isPlaying ? HideFlags.None : HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild | HideFlags.NotEditable;
            root = new GameObject($"{own.name} (OpenCities)") { hideFlags = flags, layer = gameObject.layer };
            root.transform.SetParent(transform, false);
            var shader = Resources.Load<Shader>("OpenCities/OpenCitiesCity");
            var materials = new Dictionary<string, Material>();
            foreach (var layer in own.layers)
            {
                string kind = layer.order > 0 || layer.color.HasValue || layer.name == "Ground" ? layer.name : layer.name.Split(' ')[0];
                if (!materials.TryGetValue(kind, out var material))
                {
                    materials[kind] = material = new Material(shader) { name = $"OpenCities {kind}", hideFlags = flags };
                    material.SetColor("_BaseColor", layer.color.HasValue ? (Color)layer.color.Value : Color.white);
                    material.SetFloat("_UseVertexColor", layer.color.HasValue ? 0 : 1);
                    material.SetFloat("_Smoothness", layer.smooth);
                    material.SetFloat("_OffsetFactor", -layer.order);
                    material.SetFloat("_OffsetUnits", -4 * layer.order);
                    // Some landmarks have walls that are open at the back.
                    material.SetFloat("_Cull", (float)(layer.windows ? CullMode.Off : CullMode.Back));
                    made.Add(material);
                }
                var mesh = layer.mesh.Make(layer.name);
                mesh.hideFlags = flags;
                made.Add(mesh);
                var piece = new GameObject(layer.name) { hideFlags = flags, layer = gameObject.layer };
                piece.transform.SetParent(root.transform, false);
                piece.AddComponent<MeshFilter>().sharedMesh = mesh;
                var shown = piece.AddComponent<MeshRenderer>();
                shown.sharedMaterial = material;
                shown.shadowCastingMode = layer.shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                if (colliders && layer.solid) piece.AddComponent<MeshCollider>().sharedMesh = mesh;
                layer.mesh = null;
            }
        }

        /// <summary>The ground's height at a spot in this object's own space.</summary>
        public float GroundAt(float x, float z) => plan == null ? 0 : plan.ground.At(x, z);

        /// <summary>Where a latitude and longitude are in the world, this many meters above the ground.</summary>
        public Vector3 ToWorld(double latitude, double longitude, float above = 0)
        {
            if (plan == null) throw new InvalidOperationException("Load the city first.");
            double x = (longitude - plan.longitude) * CityBuilder.PerDegree * Math.Cos(plan.centerLatitude * Math.PI / 180), z = (latitude - plan.latitude) * CityBuilder.PerDegree;
            return transform.TransformPoint(new Vector3((float)x, plan.ground.At(x, z) + above, (float)z));
        }

        /// <summary>The latitude and longitude of a spot in the world.</summary>
        public (double latitude, double longitude) ToLatLon(Vector3 world)
        {
            if (plan == null) throw new InvalidOperationException("Load the city first.");
            Vector3 p = transform.InverseTransformPoint(world);
            return (plan.latitude + p.z / CityBuilder.PerDegree, plan.longitude + p.x / (CityBuilder.PerDegree * Math.Cos(plan.centerLatitude * Math.PI / 180)));
        }

        /// <summary>The building at a spot in the world, such as where a raycast ended. Null when there is none.</summary>
        public CityBuilding BuildingAt(Vector3 world)
        {
            if (plan == null) return null;
            Vector3 p = transform.InverseTransformPoint(world);
            CityBuilding best = null;
            // A raycast ends right on a wall, so a spot just outside counts too.
            double least = 0.8;
            foreach (var b in plan.buildings)
            {
                if (Mathf.Abs(b.Position.x - p.x) > b.Wide / 2 + 1 || Mathf.Abs(b.Position.z - p.z) > b.Wide / 2 + 1) continue;
                foreach (var ring in b.Outlines)
                {
                    double away = Shapes.Away(ring, p.x, p.z);
                    if (away < least) { least = away; best = b; }
                }
                if (best == b && least == 0) break;
            }
            return best;
        }

        // ---- The credit ----

        GUIStyle writing;
        void OnGUI()
        {
            if (!showCredit || plan == null || !Application.isPlaying) return;
            int size = Mathf.Max(11, Mathf.RoundToInt(Mathf.Min(Screen.width, Screen.height) / 72f));
            if (writing == null) writing = new GUIStyle(GUI.skin.label) { wordWrap = true, alignment = TextAnchor.LowerLeft };
            writing.fontSize = size;
            writing.normal.textColor = writing.hover.textColor = Color.white;
            var text = new GUIContent(plan.credit);
            float pad = size * 0.5f, wide = Mathf.Min(Screen.width - pad * 4, writing.CalcSize(text).x + 2), high = writing.CalcHeight(text, wide);
            var box = new Rect(pad, Screen.height - high - pad * 2, wide + pad * 2, high + pad);
            var before = GUI.color;
            GUI.color = new Color(0, 0, 0, 0.55f);
            GUI.DrawTexture(box, Texture2D.whiteTexture);
            GUI.color = Color.white;
            if (GUI.Button(new Rect(box.x + pad, box.y + pad / 2, wide, high), text, writing)) Application.OpenURL("https://opencities.dev");
            GUI.color = before;
        }
    }
}
