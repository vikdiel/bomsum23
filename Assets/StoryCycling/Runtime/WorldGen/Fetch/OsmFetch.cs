using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace StoryCycling.WorldGen
{
    // OSM-Abruf für Editor und Gerät (ANF-20). Entwurf Apex (qwen2.5-coder:14b, Versuch 2), Integration Alfred.
    public static class OsmFetch
    {
        public const string Endpoint = "https://overpass-api.de/api/interpreter";
        public const int MaxCoords = 300;
        public const int StreetRadius = 160;
        public const int TimeoutSeconds = 300;

        public static string BuildQuery(List<GeoPoint> pts)
        {
            string c = BuildCoordList(pts);
            return "[out:xml][timeout:300];\n(\n" +
                   $"  way[\"building\"](around:200,{c});\n" +
                   $"  way[\"landuse\"](around:400,{c});\n" +
                   $"  way[\"natural\"](around:400,{c});\n" +
                   $"  way[\"amenity\"=\"parking\"](around:60,{c});\n" +
                   $"  way[\"barrier\"~\"fence|hedge|wall\"](around:60,{c});\n" +
                   $"  way[\"highway\"~\"^(trunk|primary|secondary|tertiary|residential|unclassified|living_street|trunk_link|primary_link|secondary_link|tertiary_link)$\"](around:{StreetRadius},{c});\n" +
                   $"  node[\"highway\"~\"traffic_signals|street_lamp|bus_stop|stop|give_way\"](around:40,{c});\n" +
                   $"  node[\"amenity\"~\"bench|waste_basket|post_box|parking_meter\"](around:40,{c});\n" +
                   $"  node[\"emergency\"=\"fire_hydrant\"](around:40,{c});\n" +
                   $"  node[\"natural\"~\"tree|stone|rock\"](around:120,{c});\n" +
                   ");\nout geom;";
        }

        public static string BuildCoordList(List<GeoPoint> pts)
        {
            int stride = Mathf.Max(1, pts.Count / MaxCoords);
            List<string> coords = new List<string>();
            for (int i = 0; i < pts.Count; i += stride)
            {
                coords.Add($"{pts[i].Lat.ToString("F6", CultureInfo.InvariantCulture)},{pts[i].Lon.ToString("F6", CultureInfo.InvariantCulture)}");
            }
            return string.Join(",", coords);
        }

        public static IEnumerator Fetch(string gpxPath, string outPath, Action<float, string> progress, Action<string> done)
        {
            if (!File.Exists(gpxPath))
            {
                done("GPX file is missing.");
                yield break;
            }

            List<GeoPoint> pts = null; string error = null;
            try { pts = GpxParser.Parse(File.ReadAllText(gpxPath)); }
            catch (Exception e) { error = "Invalid GPX file: " + e.Message; }
            if (error == null && (pts == null || pts.Count < 2)) error = "GPX has fewer than two points.";
            if (error != null) { done(error); yield break; }

            progress(0.1f, "Requesting map data …");
            string query = BuildQuery(pts);
            // bis zu FetchRetry.Attempts Versuche mit Pausen 1/3/8/15 s; je Versuch ein neues Formular/eine neue Anfrage
            var resp = new FetchRetry.Response();
            yield return FetchRetry.Send(() =>
            {
                WWWForm form = new WWWForm();
                form.AddField("data", query);
                return UnityWebRequest.Post(Endpoint, form);
            }, TimeoutSeconds, FetchRetry.Attempts, "Overpass", resp);

            if (resp.Error != null)
            {
                done("Map service unavailable: " + resp.Error);
                yield break;
            }

            string saveError = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                File.WriteAllText(outPath, resp.Text, new UTF8Encoding(false));
            }
            catch (Exception e) { saveError = "Map data could not be saved: " + e.Message; }
            if (saveError != null) { done(saveError); yield break; }
            progress(1f, "Map data loaded");
            done(null);
        }
    }
}
