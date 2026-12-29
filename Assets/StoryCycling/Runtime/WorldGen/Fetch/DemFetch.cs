using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
using StoryCycling.WorldGen.Editor;

namespace StoryCycling.WorldGen
{
    // Höhendaten-Abruf (AWS Terrain Tiles, Terrarium-PNG) für Editor und Gerät (ANF-21). Logik 1:1 aus dem früheren Editor-DemFetcher.
    // Entwurf Apex (Versuch 2), Integration Alfred: Cache-Pfad null-sicher, Cache-Lesen/-Schreiben ohne Ausnahme.
    public static class DemFetch
    {
        public const string TileUrl = "https://s3.amazonaws.com/elevation-tiles-prod/terrarium/{0}/{1}/{2}.png";
        public const int Zoom = 13;
        public const float Margin = DemGrid.FetchMargin;
        public const float Cell = 15f;
        public const double R = 6371000.0;
        public const int TimeoutSeconds = 60;
        // Kachel-Cache-Ordner; null = kein Cache. Editor setzt "Library/StoryCyclingDemCache".
        public static string CacheDir;
        // Kachel-URL, string.Format(TileUrl, Zoom, tx, ty)
        public static string TileUrlFor(int tx, int ty) => string.Format(TileUrl, Zoom, tx, ty);

        // Coroutine für Gerät und Editor. Wirft NIE; Ergebnis nur über done: done(null) = Erfolg, sonst deutsche Fehlermeldung.
        // Ablauf: GPX fehlt -> "GPX-Datei fehlt."; Parse-Fehler -> "GPX-Datei ungültig: " + e.Message; < 2 Punkte -> "GPX hat weniger als 2 Punkte.".
        // Bounding-Box/Grid/Kachelbereich exakt wie DemFetcher.
        // Je Kachel: progress(0.05f + 0.75f * done / total, $"Höhenkachel {done}/{total}"); wenn CacheDir != null und Datei
        // Path.Combine(CacheDir, $"{Zoom}_{tx}_{ty}.png") existiert -> lesen; sonst UnityWebRequest.Get(url), req.timeout = TimeoutSeconds,
        // yield return req.SendWebRequest(); bei Fehler done($"Höhendienst nicht erreichbar ({url}): {req.error}") und yield break;
        // danach (wenn CacheDir != null) Cache-Datei schreiben (Directory.CreateDirectory vorher).
        // PNG -> float[256*256] genau wie DemFetcher.LoadTile (Texture2D RGBA32 linear, LoadImage, 256x256 prüfen, Zeile umdrehen,
        // r*256 + g + b/256 - 32768, Textur per UnityEngine.Object.DestroyImmediate freigeben); Fehler als deutscher Text an done.
        // Resample: Schleife wie DemFetcher; alle 64 Zeilen progress(0.8f + 0.15f * iz / grid.Height, "Höhen umrechnen …") und yield return null.
        // Danach grid.Save(outPath) in try/catch -> Fehler "Höhendaten nicht gespeichert: " + e.Message; progress(1f, "Höhendaten geladen"); done(null).
        // WICHTIG: kein yield innerhalb eines try-Blocks, der ein catch hat. Datei-/Dekodier-Code in eigene Hilfsmethoden, die string-Fehler zurückgeben.
        public static IEnumerator Fetch(string gpxPath, string outPath, Action<float, string> progress, Action<string> done)
        {
            if (!File.Exists(gpxPath))
            {
                done("GPX file is missing.");
                yield break;
            }

            List<GeoPoint> pts;
            try
            {
                pts = GpxParser.Parse(File.ReadAllText(gpxPath));
            }
            catch (Exception e)
            {
                done("Invalid GPX file: " + e.Message);
                yield break;
            }

            if (pts.Count < 2)
            {
                done("GPX has fewer than two points.");
                yield break;
            }

            var local = GpxParser.ProjectToLocalMeters(pts);

            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            foreach (var p in local)
            {
                minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
                minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z);
            }
            minX -= Margin; minZ -= Margin; maxX += Margin; maxZ += Margin;

            double lat0 = pts[0].Lat * Math.PI / 180.0, lon0 = pts[0].Lon * Math.PI / 180.0;
            Func<float, float, Vector2d> toLatLon = (x, z) => new Vector2d(
                (lat0 + z / R) * 180.0 / Math.PI,
                (lon0 + x / (R * Math.Cos(lat0))) * 180.0 / Math.PI);

            var grid = new DemGrid
            {
                MinX = minX, MinZ = minZ, Cell = Cell,
                Width = Mathf.CeilToInt((maxX - minX) / Cell) + 1,
                Height = Mathf.CeilToInt((maxZ - minZ) / Cell) + 1,
                OriginLat = pts[0].Lat, OriginLon = pts[0].Lon
            };
            grid.Decimetres = new short[grid.Width * grid.Height];

            // Benötigte Kacheln aus den vier Ecken bestimmen.
            Vector2d sw = toLatLon(minX, minZ), ne = toLatLon(maxX, maxZ);
            int tx0 = TileX(sw.y), tx1 = TileX(ne.y), ty0 = TileY(ne.x), ty1 = TileY(sw.x);
            var tiles = new Dictionary<long, float[]>();
            int total = (tx1 - tx0 + 1) * (ty1 - ty0 + 1), loaded = 0;

            for (int tx = tx0; tx <= tx1; tx++)
            {
                for (int ty = ty0; ty <= ty1; ty++)
                {
                    string tileUrl = TileUrlFor(tx, ty);
                    string cachePath = CacheDir != null ? Path.Combine(CacheDir, $"{Zoom}_{tx}_{ty}.png") : null;
                    float[] heights;
                    byte[] cached = ReadCache(cachePath);

                    if (cached != null)
                    {
                        string error = DecodeTile(cached, cachePath, out heights);
                        if (error != null)
                        {
                            done(error);
                            yield break;
                        }
                    }
                    else
                    {
                        // bis zu FetchRetry.Attempts Versuche mit Pausen 1/3/8/15 s (iPad: "Curl error 92 HTTP/2 stream reset")
                        var resp = new FetchRetry.Response();
                        yield return FetchRetry.Send(() => UnityWebRequest.Get(tileUrl), TimeoutSeconds, FetchRetry.Attempts, "Elevation tile", resp);
                        if (resp.Error != null)
                        {
                            done($"Elevation service unavailable ({tileUrl}): {resp.Error}");
                            yield break;
                        }
                        byte[] png = resp.Data;
                        string error = DecodeTile(png, tileUrl, out heights);
                        if (error != null)
                        {
                            done(error);
                            yield break;
                        }
                        WriteCache(cachePath, png);   // Cache ist optional: Schreibfehler brechen den Abruf nicht ab
                    }

                    tiles[Key(tx, ty)] = heights;
                    loaded++;
                    progress(0.05f + 0.75f * loaded / total, $"Elevation tile {loaded}/{total}");
                }
            }

            for (int iz = 0; iz < grid.Height; iz++)
            {
                if (iz % 64 == 0)
                {
                    progress(0.8f + 0.15f * iz / grid.Height, "Converting elevations …");
                    yield return null;
                }
                for (int ix = 0; ix < grid.Width; ix++)
                {
                    Vector2d ll = toLatLon(minX + ix * Cell, minZ + iz * Cell);
                    grid.Decimetres[iz * grid.Width + ix] = DemGrid.ToDecimetres(SampleMercator(tiles, ll.x, ll.y));
                }
            }

            try
            {
                grid.Save(outPath);
            }
            catch (Exception e)
            {
                done("Elevation data could not be saved: " + e.Message);
                yield break;
            }

            progress(1f, "Elevation data loaded");
            done(null);
        }

        // ---- Web-Mercator / Terrarium --------------------------------------------------
        private struct Vector2d { public double x, y; public Vector2d(double x, double y) { this.x = x; this.y = y; } }

        private static double N => 1 << Zoom;
        private static int TileX(double lon) => (int)Math.Floor((lon + 180.0) / 360.0 * N);
        private static int TileY(double lat)
        {
            double r = lat * Math.PI / 180.0;
            return (int)Math.Floor((1.0 - Math.Log(Math.Tan(r) + 1.0 / Math.Cos(r)) / Math.PI) / 2.0 * N);
        }
        private static long Key(int tx, int ty) => ((long)tx << 32) | (uint)ty;

        private static float SampleMercator(Dictionary<long, float[]> tiles, double lat, double lon)
        {
            double r = lat * Math.PI / 180.0;
            double px = (lon + 180.0) / 360.0 * N * 256.0 - 0.5;
            double py = (1.0 - Math.Log(Math.Tan(r) + 1.0 / Math.Cos(r)) / Math.PI) / 2.0 * N * 256.0 - 0.5;
            int x0 = (int)Math.Floor(px), y0 = (int)Math.Floor(py);
            float tx = (float)(px - x0), ty = (float)(py - y0);
            float a = Pixel(tiles, x0, y0), b = Pixel(tiles, x0 + 1, y0);
            float c = Pixel(tiles, x0, y0 + 1), d = Pixel(tiles, x0 + 1, y0 + 1);
            return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), ty);
        }

        // Globale Pixelkoordinate (y von oben) -> Höhe. Fehlende Kachel = Meer (0 m).
        private static float Pixel(Dictionary<long, float[]> tiles, int gx, int gy)
        {
            int tx = gx >> 8, ty = gy >> 8;
            if (!tiles.TryGetValue(Key(tx, ty), out float[] t) || t == null) return 0f;
            return t[(gy & 255) * 256 + (gx & 255)];
        }

        private static byte[] ReadCache(string path)
        {
            if (path == null) return null;
            try { return File.Exists(path) ? File.ReadAllBytes(path) : null; }
            catch (Exception) { return null; }
        }

        private static void WriteCache(string path, byte[] png)
        {
            if (path == null) return;
            try { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllBytes(path, png); }
            catch (Exception e) { Debug.LogWarning("Could not cache DEM tile: " + e.Message); }
        }

        // Liefert 256×256 Höhen, Zeile 0 = OBEN (wie im PNG).
        private static string DecodeTile(byte[] png, string source, out float[] heights)
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            try
            {
                if (!tex.LoadImage(png))
                {
                    heights = null;
                    return "Could not read PNG: " + source;
                }
                if (tex.width != 256 || tex.height != 256)
                {
                    heights = null;
                    return "Unexpected tile size: " + source;
                }
                Color32[] px = tex.GetPixels32(); // Unity: Zeile 0 = UNTEN
                heights = new float[256 * 256];
                for (int row = 0; row < 256; row++)
                {
                    for (int col = 0; col < 256; col++)
                    {
                        Color32 c = px[(255 - row) * 256 + col];
                        heights[row * 256 + col] = c.r * 256f + c.g + c.b / 256f - 32768f;
                    }
                }
                return null;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }
    }
}
