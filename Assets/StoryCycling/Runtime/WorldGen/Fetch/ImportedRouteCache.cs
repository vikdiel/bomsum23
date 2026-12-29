using System;
using System.Collections;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace StoryCycling.WorldGen
{
    // Cache je importierter Strecke unter persistentDataPath (ANF-23): route.gpx + osm.xml + dem.bytes + landcover.bytes — dieselben Dateien,
    // die der Editor-Weltbau liest. Schlüssel = SHA-256 der GPX-Bytes, vorhandene Dateien werden wiederverwendet.
    // Entwurf Apex (Versuch 1), Integration Alfred: fehlende Deklarationen FetchRoutine/StepResult ergänzt, Meldungstext.
    public static class ImportedRouteCache
    {
        private delegate IEnumerator FetchRoutine(string gpxPath, string outPath, Action<float, string> progress, Action<string> done);
        private sealed class StepResult { public string Error; }

        public const int FormatVersion = 1;
        public static string Root => Path.Combine(Application.persistentDataPath, "RouteWorlds");

        public static string KeyFor(byte[] gpxBytes)
        {
            using (SHA256 sha256 = SHA256.Create())
            {
                byte[] hashBytes = sha256.ComputeHash(gpxBytes);
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < 16; i++)
                {
                    sb.Append(hashBytes[i].ToString("x2"));
                }
                return sb.ToString();
            }
        }

        public sealed class Paths
        {
            public string Dir, Gpx, Osm, Dem, LandCover;
        }

        public static Paths PathsFor(string key)
        {
            string dir = Path.Combine(Root, "v" + FormatVersion + "-" + key);
            return new Paths
            {
                Dir = dir,
                Gpx = Path.Combine(dir, "route.gpx"),
                Osm = Path.Combine(dir, "osm.xml"),
                Dem = Path.Combine(dir, "dem.bytes"),
                LandCover = Path.Combine(dir, "landcover.bytes")
            };
        }

        public sealed class Result
        {
            public Paths Paths;
            public string Error;
            public string Warning;
            public bool FromCache;
        }

        public static IEnumerator Prepare(byte[] gpxBytes, Action<float, string> progress, Result result)
        {
            string key = KeyFor(gpxBytes);
            result.Paths = PathsFor(key);

            try
            {
                Directory.CreateDirectory(result.Paths.Dir);
                if (!File.Exists(result.Paths.Gpx))
                {
                    File.WriteAllBytes(result.Paths.Gpx, gpxBytes);
                }
            }
            catch (Exception e)
            {
                result.Error = "Could not save route: " + e.Message;
                yield break;
            }

            DemFetch.CacheDir = Path.Combine(Root, "dem-tiles");
            LandCoverFetch.CachePath = Path.Combine(Root, "landcover-tiles");

            result.FromCache = File.Exists(result.Paths.Osm) && File.Exists(result.Paths.Dem) && File.Exists(result.Paths.LandCover);

            StepResult stepResult = new StepResult();

            yield return Step(OsmFetch.Fetch, result.Paths.Gpx, result.Paths.Osm, "Map data (OpenStreetMap)", 0.00f, 0.40f, progress, stepResult);
            if (stepResult.Error != null)
            {
                result.Error = stepResult.Error;
                yield break;
            }

            yield return Step(DemFetch.Fetch, result.Paths.Gpx, result.Paths.Dem, "Elevation data", 0.40f, 0.70f, progress, stepResult);
            if (stepResult.Error != null)
            {
                result.Error = stepResult.Error;
                yield break;
            }

            yield return Step(LandCoverFetch.Fetch, result.Paths.Gpx, result.Paths.LandCover, "Land cover (ESA WorldCover)", 0.70f, 1.00f, progress, stepResult);
            if (stepResult.Error != null)
            {
                result.Warning = "Land cover unavailable (" + stepResult.Error + ") — vegetation will use only OSM and terrain data.";
            }

            progress(1f, "Data ready");
        }

        private static IEnumerator Step(FetchRoutine fetch, string gpx, string target, string title, float from, float to, Action<float, string> progress, StepResult r)
        {
            if (File.Exists(target))
            {
                progress(to, title + " from cache");
                yield break;
            }

            string part = target + ".part";
            try
            {
                File.Delete(part);
            }
            catch { }

            progress(from, "Downloading " + title + " …");

            Action<float, string> stepProgress = (t, what) => progress(from + (to - from) * t, title + ": " + what);
            Action<string> stepDone = e => r.Error = e;

            yield return fetch(gpx, part, stepProgress, stepDone);

            if (r.Error == null)
            {
                try
                {
                    if (File.Exists(target))
                    {
                        File.Delete(target);
                    }
                    File.Move(part, target);
                }
                catch (Exception e)
                {
                    r.Error = title + " could not be saved: " + e.Message;
                }
            }
            else
            {
                try
                {
                    File.Delete(part);
                }
                catch { }
            }
        }
    }
}
