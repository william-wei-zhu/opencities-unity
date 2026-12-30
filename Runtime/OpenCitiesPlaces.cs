using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine.Networking;

namespace OpenCities
{
    /// <summary>One of the places on OpenCities.</summary>
    public sealed class PlaceSummary
    {
        /// <summary>What a city component takes, such as "pt/lisbon".</summary>
        public string Id { get; internal set; }
        public string Name { get; internal set; }
        /// <summary>Its state or province. Null when it has none.</summary>
        public string Region { get; internal set; }
        public double Latitude { get; internal set; }
        public double Longitude { get; internal set; }
        /// <summary>"Portland, Maine", or "Lisbon" alone.</summary>
        public string Label => string.IsNullOrEmpty(Region) || Region == Name ? Name : $"{Name}, {Region}";
    }

    /// <summary>Finds places, and reads their files.</summary>
    public static class OpenCitiesPlaces
    {
        public const string Home = "https://opencities.dev/places";

        /// <summary>Every place on OpenCities.</summary>
        public static async Task<List<PlaceSummary>> List(string home = Home)
        {
            var all = Json.Parse(await Text($"{home}/index.json"));
            var own = new List<PlaceSummary>();
            foreach (var p in all.Items)
            {
                double[] at = p["center"].Numbers;
                if (at.Length == 2) own.Add(new PlaceSummary { Id = p["id"].Text(), Name = p["name"].Text(), Region = p["region"].Text(), Latitude = at[0], Longitude = at[1] });
            }
            own.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase));
            return own;
        }

        /// <summary>A file, or null when it isn't there and doesn't have to be.</summary>
        internal static async Task<byte[]> Bytes(string url, bool needed = true)
        {
            using (var request = UnityWebRequest.Get(url))
            {
                request.timeout = 120;
                var done = new TaskCompletionSource<bool>();
                request.SendWebRequest().completed += _ => done.TrySetResult(true);
                await done.Task;
                if (request.result == UnityWebRequest.Result.Success) return request.downloadHandler.data ?? new byte[0];
                // A file on this computer that is missing has no code.
                if (!needed && (request.responseCode == 404 || url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))) return null;
                throw new InvalidOperationException(request.responseCode == 404 ? $"There is no {url}." : $"{url} could not be loaded: {request.error}");
            }
        }

        internal static async Task<string> Text(string url, string otherwise = null)
        {
            byte[] own = await Bytes(url, otherwise == null);
            return own == null ? otherwise : System.Text.Encoding.UTF8.GetString(own);
        }
    }
}
