using System.Text;
using UnityEditor;
using UnityEngine;

namespace StoryCycling.WorldGen.Editor
{
    // Lädt die ESA-WorldCover-Karte (10 m, 2021, v200, CC BY 4.0) für die Route + Rand über den öffentlichen Terrascope-WMS
    // und legt sie als kleines gzip-Klassenraster im lokalen ENU-Frame der GPX ab (wie DemFetcher für die Höhen).
    // Die Logik liegt in Runtime/WorldGen/Fetch/LandCoverFetch.cs und läuft auch auf dem iPad (ANF-22);
    // dieses Menü führt dieselbe Coroutine nur blockierend aus. Fehlt die Datei, baut der Weltbauer mit OSM + Gelände-Heuristik weiter.
    public static class LandCoverFetcher
    {
        public const string Attribution = LandCoverFetch.Attribution;
        private const string CacheDir = "Library/StoryCyclingLandCoverCache";

        public static void Fetch(string gpxPath, string outPath)
        {
            LandCoverFetch.CachePath = CacheDir;
            EditorFetchRunner.Run("Land cover", (progress, done) => LandCoverFetch.Fetch(gpxPath, outPath, progress, done));
            AssetDatabase.ImportAsset(outPath);
            var grid = LandCoverGrid.Load(outPath);
            var sh = grid.Shares(out float known);
            var sb = new StringBuilder();
            foreach (var e in LandCoverClass.Legend) if (sh[e.cls] >= .005f) sb.Append($"{e.name} {sh[e.cls]:P0}, ");
            Debug.Log($"Land cover saved: {outPath} ({grid.Width}×{grid.Height} @ {grid.Cell} m, known coverage {known:P0}): {sb}" +
                      $"Source: {Attribution}. Next, run 'Build Selected Route World'.");
        }
    }
}
