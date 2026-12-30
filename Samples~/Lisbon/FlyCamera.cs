using System.Collections.Generic;
using UnityEngine;

namespace OpenCities.Samples
{
    /// <summary>
    /// Fly with W, A, S, D, down and up with Q and E, faster with Shift, and look around by dragging. A click names a building.
    /// It reads Unity's interface events, so it works with the old and the new input system.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class FlyCamera : MonoBehaviour
    {
        public OpenCity city;
        public float speed = 120;
        readonly HashSet<KeyCode> held = new HashSet<KeyCode>();
        bool fast;
        float dragged;
        string found = "";

        void Update()
        {
            float Axis(KeyCode more, KeyCode less) => (held.Contains(more) ? 1 : 0) - (held.Contains(less) ? 1 : 0);
            var move = new Vector3(Axis(KeyCode.D, KeyCode.A), Axis(KeyCode.E, KeyCode.Q), Axis(KeyCode.W, KeyCode.S));
            transform.position += transform.rotation * move * (speed * (fast ? 4 : 1) * Time.deltaTime);
            if (!city || !city.IsLoaded) return;
            // Never below the ground.
            Vector3 own = city.transform.InverseTransformPoint(transform.position);
            own.y = Mathf.Max(own.y, city.GroundAt(own.x, own.z) + 2);
            transform.position = city.transform.TransformPoint(own);
        }

        void OnApplicationFocus(bool focused) { if (!focused) held.Clear(); }

        void OnGUI()
        {
            Event e = Event.current;
            fast = e.shift;
            if (e.type == EventType.KeyDown && e.keyCode != KeyCode.None) held.Add(e.keyCode);
            else if (e.type == EventType.KeyUp) held.Remove(e.keyCode);
            else if (e.type == EventType.MouseDown) dragged = 0;
            else if (e.type == EventType.MouseDrag)
            {
                dragged += e.delta.magnitude;
                Vector3 turn = transform.eulerAngles;
                float up = Mathf.Clamp(Mathf.DeltaAngle(0, turn.x) + e.delta.y * 0.15f, -85, 85);
                transform.rotation = Quaternion.Euler(up, turn.y + e.delta.x * 0.15f, 0);
            }
            else if (e.type == EventType.MouseUp && dragged < 5) Name(e.mousePosition);

            string text = !city ? "" : city.Error != null ? city.Error : city.IsLoading ? "Loading the city..." : found != "" ? found : "W A S D to fly, Q and E for down and up, Shift for faster. Drag to look, click a building for its name.";
            if (text != "") GUI.Box(new Rect(10, 10, Mathf.Min(Screen.width - 20, 640), 26), text);
        }

        void Name(Vector2 at)
        {
            found = "";
            if (!city || !city.IsLoaded) return;
            var ray = GetComponent<Camera>().ScreenPointToRay(new Vector3(at.x, Screen.height - at.y));
            if (!Physics.Raycast(ray, out var hit, 20000)) return;
            var building = city.BuildingAt(hit.point);
            if (building != null) found = $"{building.Name ?? "A building without a name on the map"}, {building.Height:0} m";
        }
    }
}
