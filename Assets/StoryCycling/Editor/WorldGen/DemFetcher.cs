using System.IO;
using UnityEditor;
using UnityEngine;

namespace StoryCycling.WorldGen.Editor
{
    // Lädt echte Geländehöhen (AWS Open Data "Terrain Tiles", Terrarium-PNG, frei, ohne Key)
    // für die Route + Rand und resampelt sie in den lokalen ENU-Frame der GPX.
    // Die Logik liegt in Runtime/WorldGen/Fetch/DemFetch.cs und läuft auch auf dem iPad (ANF-21);
    // dieses Menü führt dieselbe Coroutine nur blockierend aus.
    public static class DemFetcher
    {
        public const string GpxPath = "Assets/StreamingAssets/Routes/Nordhoek.gpx";
        public const string DemPath = "Assets/StoryCycling/WorldGenData/Nordhoek.dem.bytes";
        private const string CacheDir = "Library/StoryCyclingDemCache";
        public const float Margin = DemFetch.Margin;   // = DemGrid.FetchMargin

        [MenuItem("Story Cycling/WorldGen/Fetch DEM for Nordhoek")]
        public static void Fetch() => Fetch(GpxPath, DemPath);

        // Für beliebige Strecken (RouteWorldConfig): GPX rein, Datei raus.
        public static void Fetch(string gpxPath, string outPath)
        {
            DemFetch.CacheDir = CacheDir;
            EditorFetchRunner.Run("DEM", (progress, done) => DemFetch.Fetch(gpxPath, outPath, progress, done));
            AssetDatabase.ImportAsset(outPath);
            var grid = DemGrid.Load(outPath);
            Debug.Log($"DEM saved: {outPath} ({grid.Width}×{grid.Height} @ {grid.Cell} m). Next, run 'Build Nordhoek GPX Ride'.");
        }
    }
}
