using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCities
{
    /// <summary>A shape that is still being worked out, which can happen away from Unity's main thread.</summary>
    internal sealed class MeshData
    {
        readonly List<Vector3> spots = new List<Vector3>(), normals = new List<Vector3>();
        readonly List<Color32> colors = new List<Color32>();
        readonly List<Vector2> windows = new List<Vector2>();
        readonly List<int> order = new List<int>();
        public int Count => spots.Count;
        public int Triangles => order.Count / 3;

        /// <summary>A corner whose light comes from the triangles around it.</summary>
        public int Corner(double x, double y, double z)
        {
            spots.Add(new Vector3((float)x, (float)y, (float)z));
            return spots.Count - 1;
        }

        public int Corner(Vector3 at, Vector3 normal, Color32 color, Vector2 window = default)
        {
            spots.Add(at);
            normals.Add(normal);
            colors.Add(color);
            windows.Add(window);
            return spots.Count - 1;
        }

        public void Color(Color32 color) => colors.Add(color);

        /// <summary>A triangle that faces the given way, whichever way round its corners are.</summary>
        public void Triangle(int a, int b, int c, float x, float y, float z)
        {
            bool turned = Vector3.Dot(Vector3.Cross(spots[b] - spots[a], spots[c] - spots[a]), new Vector3(x, y, z)) < 0;
            order.Add(a);
            order.Add(turned ? c : b);
            order.Add(turned ? b : c);
        }
        public void Triangle(int a, int b, int c, Vector3 facing) => Triangle(a, b, c, facing.x, facing.y, facing.z);

        /// <summary>Only on Unity's main thread.</summary>
        public Mesh Make(string name)
        {
            var mesh = new Mesh { name = name, indexFormat = spots.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(spots);
            if (colors.Count == spots.Count) mesh.SetColors(colors);
            if (windows.Count == spots.Count) mesh.SetUVs(0, windows);
            mesh.SetTriangles(order, 0);
            if (normals.Count == spots.Count) mesh.SetNormals(normals);
            else mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
