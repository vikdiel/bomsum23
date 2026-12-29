using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Globalization;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

namespace StoryCycling.WorldGen.Editor
{
    // Fetches OSM (buildings, landuse/natural, parking, barriers, and point features:
    // signs, lamps, benches, bins, hydrants, trees, rocks) in a corridor around the route.
    public static class OsmFetcher
    {
        private const string GpxPath = "Assets/StreamingAssets/Routes/Nordhoek.gpx";
        private const string OutPath = "Assets/StreamingAssets/Osm/Nordhoek.osm.xml";

        [MenuItem("Story Cycling/WorldGen/Fetch OSM for Nordhoek")]
        public static void Fetch() => Fetch(GpxPath, OutPath);

        // Für beliebige Strecken (RouteWorldConfig): GPX rein, Datei raus.
        public static void Fetch(string gpxPath, string outPath)
        {
            if (!File.Exists(gpxPath)) throw new System.Exception("GPX missing: " + gpxPath);
            var pts = GpxParser.Parse(File.ReadAllText(gpxPath));
            if (pts.Count < 2) throw new System.Exception("GPX has <2 points.");

            string query = OsmFetch.BuildQuery(pts);   // gleicher Abfragetext wie auf dem Gerät

            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            EditorUtility.DisplayProgressBar("OSM", "Requesting Overpass data…", 0.3f);
            try
            {
                var form = new WWWForm(); form.AddField("data", query);
                using var req = UnityWebRequest.Post(OsmFetch.Endpoint, form);
                var op = req.SendWebRequest();
                while (!op.isDone) System.Threading.Thread.Sleep(50);
                if (req.result != UnityWebRequest.Result.Success) throw new System.Exception("Overpass failed: " + req.error);
                File.WriteAllText(outPath, req.downloadHandler.text, new UTF8Encoding(false));
            }
            finally { EditorUtility.ClearProgressBar(); }

            AssetDatabase.Refresh();
            string xml = File.ReadAllText(outPath);
            Debug.Log($"OSM data saved: {outPath} ({xml.Length / 1024} kB, " +
                      $"ways ~{Count(xml, "<way ")}, nodes ~{Count(xml, "<node ")}). Next, run 'Build Nordhoek GPX Ride'.");
        }

        private static int Count(string s, string sub)
        { int c = 0, i = 0; while ((i = s.IndexOf(sub, i, System.StringComparison.Ordinal)) >= 0) { c++; i += sub.Length; } return c; }
    }
}
