using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;
using StoryCycling.WorldGen.Editor;

namespace StoryCycling.WorldGen
{
    // ESA-WorldCover-Abruf (Terrascope-WMS) für Editor und Gerät (ANF-22). Logik 1:1 aus dem früheren Editor-LandCoverFetcher:
    // Endpunkte der Reihe nach, Ebenenname aus GetCapabilities, Achsenreihenfolge per Probekachel, Kacheln auf dem nativen Raster.
    // Reine Helfer (MapUrl, ProbePoints, Hash, DecodePng, Ebenen-Regex) wörtlich aus der Referenz übernommen (Alfred).
    // Coroutinen: Entwurf Apex (Versuch 3), Integration Alfred (Fehlerunterscheidung Dienst/Transport wie Referenz, GPX-Prüfung, Logs).
    public static class LandCoverFetch
    {
        public const string Attribution = "ESA WorldCover 10 m 2021 v200, © ESA WorldCover project / Contains modified Copernicus Sentinel data (2021) processed by ESA WorldCover consortium, CC BY 4.0";

        public static string[] Endpoints =
            {
                "https://titiler.terrascope.be/wms",
                "https://services.terrascope.be/wms/v2",
                "https://mapproxy.terrascope.be/mapproxy/service",
            };
        public static string[] LayerCandidates = { "esa-worldcover-map-10m-2021-v2_map", "WORLDCOVER_2021_MAP" };

        public const float Cell = 10f;                 // Zielraster (m)
        public const double NativeRes = 1.0 / 12000.0;  // Grad je Pixel im WorldCover-Raster
        public static int TileSize = 1024;              // Pixel je WMS-Anfrage und Seite
        public const float Margin = DemFetch.Margin;
        public static int TimeoutSeconds = 120;        // je Anfrage
        public const int ProbeTimeoutSeconds = 25;     // Dienstprüfung: toter Server soll nicht Stunden kosten
        public static string CachePath;                // null = kein Cache; Editor setzt "Library/StoryCyclingLandCoverCache"

        public enum WmsVariant { V130LatLon, V111LonLat, V130Crs84 }
        public struct Service { public string Endpoint, Layer; public WmsVariant Variant; }
        public sealed class Image { public int Width, Height; public byte[] Rgba; }   // Zeile 0 = OBEN

        // ServiceError: Server hat geantwortet, aber abgelehnt (ServiceException) -> nächste Variante/Ebene. Sonst Transportfehler.
        public sealed class HttpResult { public byte[] Bytes; public string Error; public bool ServiceError; }
        public sealed class LoadResult { public Image Image; public string Error; public bool ServiceError; }
        public sealed class ProbeResult { public bool Found; public Service Service; public string Error; }

        // ---------------------------------------------------------------- Abruf (Coroutine, wirft nie)
        public static IEnumerator Fetch(string gpxPath, string outPath, Action<float, string> progress, Action<string> done)
        {
            if (!File.Exists(gpxPath)) { done("GPX file is missing."); yield break; }
            List<GeoPoint> pts = null; string error = null;
            try { pts = GpxParser.Parse(File.ReadAllText(gpxPath)); }
            catch (Exception e) { error = "Invalid GPX file: " + e.Message; }
            if (error == null && (pts == null || pts.Count < 2)) error = "GPX has fewer than two points.";
            if (error != null) { done(error); yield break; }

            var local = GpxParser.ProjectToLocalMeters(pts);
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            foreach (var p in local) { minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x); minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z); }
            minX -= Margin; minZ -= Margin; maxX += Margin; maxZ += Margin;
            int gw = Mathf.CeilToInt((maxX - minX) / Cell) + 1, gh = Mathf.CeilToInt((maxZ - minZ) / Cell) + 1;

            double lat0 = pts[0].Lat * Math.PI / 180.0;
            LandCoverResample.LatLonOf(pts[0].Lat, pts[0].Lon, minX, minZ, out double latMin, out double lonMin);
            LandCoverResample.LatLonOf(pts[0].Lat, pts[0].Lon, maxX, maxZ, out double latMax, out double lonMax);

            // auf das native Raster ausrichten (+1 Pixel Rand)
            double west = Math.Floor(lonMin / NativeRes) * NativeRes - NativeRes, south = Math.Floor(latMin / NativeRes) * NativeRes - NativeRes;
            int rw = (int)Math.Ceiling((lonMax - west) / NativeRes) + 2, rh = (int)Math.Ceiling((latMax - south) / NativeRes) + 2;
            double north = south + rh * NativeRes;
            var raster = new LatLonClassRaster(rw, rh, west, north, NativeRes, NativeRes);

            // Server/Variante mit einer kleinen Probekachel auf Land (Route) bestimmen
            progress(.02f, "Checking land cover service …");
            var probe = new ProbeResult();
            yield return Probe(ProbePoints(pts), probe);
            if (!probe.Found) { done("Land cover service unavailable: " + probe.Error); yield break; }
            var svc = probe.Service;
            Debug.Log($"Land cover: WMS {svc.Endpoint}, layer '{svc.Layer}', {svc.Variant}; grid {rw}×{rh} px ({rw * NativeRes * 111320 * Math.Cos(lat0) / 1000:0.0}×{rh * NativeRes * 111320 / 1000:0.0} km).");

            int tw = (rw + TileSize - 1) / TileSize, th = (rh + TileSize - 1) / TileSize, loaded = 0, total = tw * th;
            for (int ty = 0; ty < th; ty++)
            for (int tx = 0; tx < tw; tx++)
            {
                progress(.05f + .85f * ++loaded / total, $"Land cover tile {loaded}/{total}");
                int px0 = tx * TileSize, py0 = ty * TileSize;
                int w = Math.Min(TileSize, rw - px0), h = Math.Min(TileSize, rh - py0);
                double tWest = west + px0 * NativeRes, tNorth = north - py0 * NativeRes;
                string url = MapUrl(svc, tWest, tNorth - h * NativeRes, tWest + w * NativeRes, tNorth, w, h);
                var tile = new LoadResult();
                yield return Load(url, true, FetchRetry.Attempts, TimeoutSeconds, tile);
                if (tile.Error != null) { done("Land cover service: " + tile.Error); yield break; }
                if (tile.Image.Width != w || tile.Image.Height != h)
                { done($"WMS returned {tile.Image.Width}×{tile.Image.Height} instead of {w}×{h} ({url})."); yield break; }
                LandCoverResample.DecodeRgba(tile.Image.Rgba, w, h, raster, px0, py0);
            }
            progress(.92f, "Converting land cover …");
            yield return null;
            // Antialiasing/Interpolation am Klassenrand liefert Mischfarben (= unbekannt): vom Rand her mit der Nachbarklasse füllen.
            int filled = LandCoverResample.FillUnknown(raster, 2);
            var grid = LandCoverResample.ToLocalGrid(raster, pts[0].Lat, pts[0].Lon, minX, minZ, gw, gh, Cell);
            grid.Shares(out float knownShare);
            Debug.Log($"Land cover: {knownShare:P0} of local grid covered ({filled} edge pixels filled from neighboring classes; open water remains empty).");
            // Offenes Meer ist oft "keine Daten": Küstenrouten haben legitim viel Unbekanntes. Darunter stimmt etwas nicht (Stil/Legende).
            if (knownShare < .12f)
            { done($"Only {knownShare:P0} of land cover recognized (WMS style or legend changed?). Nothing saved."); yield break; }

            try { grid.Save(outPath); }
            catch (Exception e) { error = "Land cover could not be saved: " + e.Message; }
            if (error != null) { done(error); yield break; }
            progress(1f, "Land cover data loaded");
            done(null);
        }

        // ---------------------------------------------------------------- WMS
        public static string MapUrl(Service s, double west, double south, double east, double north, int w, int h)
        {
            var ci = CultureInfo.InvariantCulture;
            Func<double, string> f = v => v.ToString("0.########", ci);
            string common = $"SERVICE=WMS&REQUEST=GetMap&LAYERS={Uri.EscapeDataString(s.Layer)}&STYLES=&WIDTH={w}&HEIGHT={h}&FORMAT=image%2Fpng&TRANSPARENT=TRUE";
            string sep = s.Endpoint.Contains("?") ? "&" : "?";
            switch (s.Variant)
            {
                case WmsVariant.V111LonLat:
                    return $"{s.Endpoint}{sep}VERSION=1.1.1&{common}&SRS=EPSG:4326&BBOX={f(west)},{f(south)},{f(east)},{f(north)}";
                case WmsVariant.V130Crs84:
                    return $"{s.Endpoint}{sep}VERSION=1.3.0&{common}&CRS=CRS:84&BBOX={f(west)},{f(south)},{f(east)},{f(north)}";
                default:   // WMS 1.3.0 + EPSG:4326: Achsenreihenfolge Breite,Länge
                    return $"{s.Endpoint}{sep}VERSION=1.3.0&{common}&CRS=EPSG:4326&BBOX={f(south)},{f(west)},{f(north)},{f(east)}";
            }
        }

        public static List<GeoPoint> ProbePoints(List<GeoPoint> pts)
        {
            var result = new List<GeoPoint>();
            int n = pts.Count, minGap = Math.Max(1, n / 12);
            var order = new List<int>();
            for (int i = 0; i < n; i++) order.Add(i);
            order.Sort((a, b) => Math.Abs(a - n / 2).CompareTo(Math.Abs(b - n / 2)));
            var taken = new List<int>();
            foreach (int pass in new[] { 0, 1 })
                foreach (int i in order)
                {
                    if (result.Count >= 4) break;
                    if (pass == 0 && !(pts[i].Ele >= 15.0)) continue;   // ohne GPS-Höhe (NaN) wie bisher 0 m: erst im 2. Durchgang
                    bool near = false;
                    foreach (int t in taken) if (Math.Abs(t - i) < minGap) { near = true; break; }
                    if (near) continue;
                    taken.Add(i); result.Add(pts[i]);
                }
            return result;
        }

        public static IEnumerator Probe(List<GeoPoint> probePoints, ProbeResult result)
        {
            var errors = new StringBuilder();
            const int n = 64;
            foreach (string endpoint in Endpoints)
            {
                var layers = new List<string>(LayerCandidates);
                bool transportFailed = false;
                var caps = new HttpResult();
                yield return HttpGet(CapabilitiesUrl(endpoint), ProbeTimeoutSeconds, caps);
                if (caps.Bytes != null)
                {
                    List<string> found = null;
                    try { found = ParseLayers(Encoding.UTF8.GetString(caps.Bytes)); }
                    catch (Exception e) { errors.Append($"\n  {endpoint}: GetCapabilities — {e.Message}"); }
                    if (found != null) foreach (string l in found) if (!layers.Contains(l)) layers.Insert(0, l);
                }
                else
                {
                    errors.Append($"\n  {endpoint}: GetCapabilities — {caps.Error}");
                    if (!caps.ServiceError) transportFailed = true;
                }
                foreach (string layer in layers)
                foreach (WmsVariant variant in new[] { WmsVariant.V130LatLon, WmsVariant.V111LonLat, WmsVariant.V130Crs84 })
                {
                    if (transportFailed) break;
                    var s = new Service { Endpoint = endpoint, Layer = layer, Variant = variant };
                    foreach (var pt in probePoints)
                    {
                        double west = Math.Floor(pt.Lon / NativeRes) * NativeRes - n / 2 * NativeRes, south = Math.Floor(pt.Lat / NativeRes) * NativeRes - n / 2 * NativeRes;
                        string url = MapUrl(s, west, south, west + n * NativeRes, south + n * NativeRes, n, n);
                        var r = new LoadResult();
                        yield return Load(url, false, 1, ProbeTimeoutSeconds, r);
                        if (r.Error != null)
                        {
                            errors.Append($"\n  {endpoint} {layer} {variant}: {r.Error}");
                            if (!r.ServiceError) transportFailed = true;
                            break;
                        }
                        var img = r.Image;
                        if (img.Width != n || img.Height != n) { errors.Append($"\n  {endpoint} {layer} {variant}: image {img.Width}×{img.Height} instead of {n}×{n}"); break; }
                        int known = 0;
                        for (int i = 0; i < n * n; i++)
                            if (LandCoverResample.ClassOfPixel(img.Rgba, i * 4) != LandCoverClass.Unknown) known++;
                        if (known > n * n * .4) { result.Found = true; result.Service = s; yield break; }
                        errors.Append($"\n  {endpoint} {layer} {variant}: only {known * 100 / (n * n)}% recognized pixels at {pt.Lat:0.000},{pt.Lon:0.000}");
                    }
                }
            }
            result.Error = "No usable WorldCover WMS available:" + errors +
                "\nCheck the endpoint and layer in LandCoverFetch.Endpoints/LayerCandidates (open GetCapabilities in a browser). " +
                "Without land cover, world generation uses less detailed OSM and terrain data.";
        }

        public static string CapabilitiesUrl(string endpoint)
        {
            string sep = endpoint.Contains("?") ? "&" : "?";
            return $"{endpoint}{sep}SERVICE=WMS&REQUEST=GetCapabilities";
        }

        // Ebenennamen der WorldCover-2021-Karte aus GetCapabilities (Name enthält worldcover + 2021 + map).
        public static List<string> ParseLayers(string xml)
        {
            var result = new List<string>();
            foreach (Match m in Regex.Matches(xml, @"<(?:\w+:)?Name>\s*([^<\s]+)\s*</(?:\w+:)?Name>"))
            {
                string n = m.Groups[1].Value, low = n.ToLowerInvariant();
                if (low.Contains("worldcover") && low.Contains("2021") && low.Contains("map") && !result.Contains(n)) result.Add(n);
            }
            return result;
        }

        // Wie Referenz-Load: Cache, bis zu attempts Versuche mit Pausen FetchRetry.DelayAfter (1/3/8/15 s; HTTP-Ablehnungen zählen als Fehlversuch, wie im Editor),
        // ServiceException-XML/JSON statt Bild = ServiceError, dann PNG dekodieren.
        public static IEnumerator Load(string url, bool cache, int attempts, int timeoutSeconds, LoadResult result)
        {
            byte[] png = null; string file = null;
            if (cache && CachePath != null)
            {
                file = Path.Combine(CachePath, Hash(url) + ".png");
                try { if (File.Exists(file)) png = File.ReadAllBytes(file); }
                catch (Exception) { png = null; }
            }
            if (png == null)
            {
                string last = null;
                for (int attempt = 0; attempt < attempts && png == null; attempt++)
                {
                    var http = new HttpResult();
                    yield return HttpGet(url, timeoutSeconds, http);
                    if (http.Bytes != null) png = http.Bytes; else last = http.Error;
                    if (png == null && attempt + 1 < attempts)
                    {
                        Debug.LogWarning($"Land cover: Attempt {attempt + 1}/{attempts} failed ({last}), retrying in {FetchRetry.DelayAfter(attempt + 1)} s.");
                        yield return new WaitForSecondsRealtime(FetchRetry.DelayAfter(attempt + 1));
                    }
                }
                if (png == null) { result.Error = "WMS request failed: " + (last ?? url); yield break; }
                // ServiceException-XML (oder JSON) statt Bild: lesbare Meldung
                if (png.Length > 4 && (png[0] == '<' || png[0] == '{'))
                {
                    result.ServiceError = true;
                    result.Error = "WMS error: " + Regex.Replace(Encoding.UTF8.GetString(png, 0, Math.Min(png.Length, 300)), @"\s+", " ");
                    yield break;
                }
                if (file != null)
                {
                    try { Directory.CreateDirectory(CachePath); File.WriteAllBytes(file, png); }
                    catch (Exception e) { Debug.LogWarning("Could not cache land cover tile: " + e.Message); }
                }
            }
            Image img = null;
            try { img = DecodePng(png); } catch (Exception) { img = null; }
            if (img == null) result.Error = "Could not read PNG: " + url;
            else result.Image = img;
        }

        // Wie Referenz-DefaultHttpGet, als Coroutine: ProtocolError = Server antwortet (Anfrageform falsch), sonst Transportfehler.
        public static IEnumerator HttpGet(string url, int timeoutSeconds, HttpResult result)
        {
            using (var req = UnityWebRequest.Get(url))
            {
                req.timeout = timeoutSeconds;
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.ProtocolError)
                {
                    string body = req.downloadHandler != null && req.downloadHandler.data != null
                        ? Regex.Replace(Encoding.UTF8.GetString(req.downloadHandler.data, 0, Math.Min(req.downloadHandler.data.Length, 200)), @"\s+", " ") : "";
                    result.ServiceError = true;
                    result.Error = $"HTTP {req.responseCode} {req.error} {body}";
                }
                else if (req.result != UnityWebRequest.Result.Success)
                    result.Error = $"{req.error} ({url})";
                else
                    result.Bytes = req.downloadHandler.data;
            }
        }

        public static string Hash(string s)
        {
            ulong h = 1469598103934665603UL;
            foreach (char c in s) { h ^= c; h *= 1099511628211UL; }
            return h.ToString("x16");
        }

        public static Image DecodePng(byte[] png)
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            try
            {
                if (!tex.LoadImage(png)) return null;
                Color32[] px = tex.GetPixels32();               // Unity: Zeile 0 = UNTEN
                int w = tex.width, h = tex.height;
                var rgba = new byte[w * h * 4];
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    Color32 c = px[(h - 1 - y) * w + x]; int o = (y * w + x) * 4;
                    rgba[o] = c.r; rgba[o + 1] = c.g; rgba[o + 2] = c.b; rgba[o + 3] = c.a;
                }
                return new Image { Width = w, Height = h, Rgba = rgba };
            }
            finally { UnityEngine.Object.DestroyImmediate(tex); }
        }
    }
}
