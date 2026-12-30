using System.Collections.Generic;
using UnityEngine;

namespace OpenCities
{
    /// <summary>A building of a loaded city.</summary>
    public sealed class CityBuilding
    {
        /// <summary>Its OpenStreetMap id, such as "w123" for way 123. Null for a few that have none.</summary>
        public string Id { get; }
        /// <summary>Null when the map has no name for it.</summary>
        public string Name { get; }
        /// <summary>What it is used for, where the map says so.</summary>
        public string Use { get; }
        /// <summary>Meters above the ground. Measured where a place has a laser scan, and otherwise from the map or estimated.</summary>
        public float Height { get; }
        /// <summary>The middle of it, on the ground, in the city's own space.</summary>
        public Vector3 Position { get; }
        internal readonly float Wide;
        internal readonly List<Flat[]> Outlines;

        internal CityBuilding(string id, string name, string use, float height, Vector3 position, float wide, List<Flat[]> outlines)
        {
            Id = id; Name = name; Use = use; Height = height; Position = position; Wide = wide; Outlines = outlines;
        }
    }
}
