using System.IO;
using UnityEngine;

namespace StoryCycling.WorldGen.Editor
{
    // Eine Strecke = ein Config-Asset. Neue Strecke: Rechtsklick > Create > Story Cycling > Route World,
    // GPX eintragen, dann im Menü "Fetch DEM/OSM/Land Cover for Selected Route" und "Build Selected Route World".
    [System.Serializable]
    public struct GeoBox { public string name; public double minLat, maxLat, minLon, maxLon; }

    // Straßenregeln der Strecke — ERGÄNZEN die OSM-Daten, ersetzen sie nicht: Spurzahl, Richtung und Breite kommen aus
    // den OSM-Tags (lanes, lanes:forward/backward, oneway, width, placement); diese Werte gelten nur, wo OSM nichts sagt,
    // plus unsere streckenspezifischen Zutaten (Seitenstreifen, Gehweg, Markierungsstil).
    [System.Serializable]
    public sealed class RoadRules
    {
        [Tooltip("Lane width (m) for trunk/primary/secondary roads when OSM has no width tag.")]
        public float laneWidthMajor = 3.5f;
        [Tooltip("Lane width (m) for tertiary roads.")]
        public float laneWidthMinor = 3.2f;
        [Tooltip("Lane width (m) for residential/unclassified/living_street/service roads.")]
        public float laneWidthLocal = 3.0f;
        [Tooltip("Lane width (m) on roundabouts. Wider lanes allow for turning vehicles.")]
        public float roundaboutLaneWidth = 4.5f;
        [Tooltip("Lane width (m) on one-way entrances and exits (links and bypasses).")]
        public float linkLaneWidth = 3.6f;
        [Tooltip("Use the OSM width tag as the carriageway width if plausible.")]
        public bool useWidthTag = true;
        [Tooltip("Paved shoulder width (m) on rural roads matching 'wideShoulderRoads', marked with a yellow line.")]
        public float wideShoulder = 2f;
        [Tooltip("Paved shoulder width (m) on rural main roads, with a yellow line at the lane edge.")]
        public float ruralShoulder = .4f;
        [Tooltip("Gutter width (m) between lane and kerb in built-up areas.")]
        public float urbanGutter = .2f;
        [Tooltip("Add a centre line to residential roads without a lanes tag (usually unmarked in South Africa).")]
        public bool markUntaggedLocalRoads = false;
        [Tooltip("Add stop lines at minor junctions, traffic lights and stop signs, and give-way lines at roundabouts.")]
        public bool stopLines = true;
    }

    // Tageszeit-Stimmung der Strecke. Alle Werte je Stimmung stehen in RouteWorldConfig.lighting (eine Tabelle, im Inspector
    // einstellbar); GpxSceneBuilder.Lighting/ColorGrade lesen nur daraus.
    public enum LightingPreset { Morning, Afternoon, EveningSun }

    [System.Serializable]
    public sealed class LightingSettings
    {
        public string name = "Nachmittag";
        [Header("Sun")]
        [Tooltip("Direction the sunlight comes from (0 = N, 90 = E, 180 = S, 270 = W). 300 = northwest over the Atlantic.")]
        [Range(0f, 360f)] public float sunAzimuth = 300f;
        [Tooltip("Elevation above the horizon (degrees).")]
        [Range(2f, 70f)] public float sunElevation = 24f;
        [Tooltip("Light colour temperature (Kelvin): 3500 = deep evening gold, 4800 = late afternoon, 5600 = daylight.")]
        [Range(2000f, 9000f)] public float sunTemperature = 4800f;
        [Tooltip("Additional tint applied to the temperature colour (white = no tint).")]
        public Color sunFilter = Color.white;
        [Tooltip("Sun intensity (linear). Less light reaches the ground when the sun is low, so use higher values.")]
        [Range(0f, 4f)] public float sunIntensity = 1.55f;
        [Range(0f, 1f)] public float shadowStrength = .85f;

        [Header("Sky & Haze")]
        public Color skyZenith = new Color(.22f, .47f, .78f);
        public Color skyHorizon = new Color(.93f, .83f, .68f);
        [Tooltip("Colour of the halo around the sun.")]
        public Color sunGlow = new Color(1f, .62f, .30f);
        [Range(0f, 1f)] public float sunGlowStrength = .22f;
        [Tooltip("Fog adds warm haze, blending distant scenery into the horizon.")]
        public Color fogColor = new Color(.90f, .80f, .66f);
        public float fogStart = 300f, fogEnd = 6000f;

        [Header("Ambient Light (Trilight)")]
        public Color ambientSky = new Color(.50f, .62f, .80f);
        public Color ambientEquator = new Color(.72f, .66f, .58f);
        public Color ambientGround = new Color(.38f, .33f, .27f);

        [Header("Color Grading (ACES)")]
        [Tooltip("Exposure in EV (negative = darker).")]
        [Range(-2f, 2f)] public float postExposure = -.15f;
        [Tooltip("White balance temperature: positive = warmer.")]
        [Range(-100f, 100f)] public float whiteBalanceTemperature = 12f;
        [Range(-100f, 100f)] public float whiteBalanceTint = 0f;
        [Range(-100f, 100f)] public float contrast = 8f;
        [Range(-100f, 100f)] public float saturation = 10f;
        [Tooltip("Split toning: cool shadows and warm highlights (50% grey = neutral).")]
        public Color shadowTint = new Color(.46f, .53f, .68f);
        public Color highlightTint = new Color(.62f, .53f, .42f);
        [Range(-100f, 100f)] public float splitBalance = 0f;
        [Header("Bloom / Vignette")]
        [Range(0f, 1f)] public float bloomIntensity = .18f;
        [Range(0f, 2f)] public float bloomThreshold = .9f;
        [Range(0f, 1f)] public float bloomScatter = .6f;
        public Color bloomTint = new Color(1f, .93f, .82f);
        [Range(0f, 1f)] public float vignetteIntensity = .2f;
        [Range(0f, 1f)] public float vignetteSmoothness = .4f;

        // Sonnenrichtung (Einheitsvektor ZUR Sonne) in Weltkoordinaten: +x Ost, +z Nord.
        public Vector3 ToSun()
        {
            float az = sunAzimuth * Mathf.Deg2Rad, el = sunElevation * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(az) * Mathf.Cos(el), Mathf.Sin(el), Mathf.Cos(az) * Mathf.Cos(el)).normalized;
        }
    }

    [CreateAssetMenu(fileName = "Route", menuName = "Story Cycling/Route World")]
    public sealed class RouteWorldConfig : ScriptableObject
    {
        [Header("Files")]
        public string routeName = "Nordhoek";
        public string gpxPath = "Assets/StreamingAssets/Routes/Nordhoek.gpx";
        public string osmPath = "Assets/StreamingAssets/Osm/Nordhoek.osm.xml";
        public string demPath = "Assets/StoryCycling/WorldGenData/Nordhoek.dem.bytes";
        [Tooltip("Land cover (ESA WorldCover 10 m, CC BY 4.0), generated by 'Fetch Land Cover'. Leave blank to use the file next to the DEM (…landcover.bytes). " +
                 "If the file is missing, the world is built using OSM and terrain heuristics.")]
        public string landCoverPath = "";
        public string scenePath = "Assets/StoryCycling/Scenes/NordhoekGpxTest.unity";

        [Header("Road")]
        [Tooltip("Snap the route to the OSM road network (recommended). Disable to use the GPX track directly.")]
        public bool useOsmRoadNetwork = true;
        [Tooltip("Build the route and side roads as a single network with junction surfaces (recommended).")]
        public bool useRoadNetwork = true;
        [Tooltip("Optionally use junction surfaces from osm2streets (Tools/osm2streets, requires Node.js). Off by default: the built-in " +
                 "lane model is equivalent, and osm2streets does not detect left-hand traffic around Cape Town.")]
        public bool useOsm2StreetsJunctions = false;

        public string Osm2StreetsPath => Osm2StreetsGeometry.OutputPathFor(osmPath);

        // Landbedeckungsdatei dieser Strecke (explizit oder abgeleitet aus dem DEM-Pfad).
        public string LandCoverFile
        {
            get
            {
                if (!string.IsNullOrEmpty(landCoverPath)) return landCoverPath;
                string dir = Path.GetDirectoryName(demPath) ?? "", stem = Path.GetFileName(demPath);
                int dot = stem.IndexOf(".dem.", System.StringComparison.OrdinalIgnoreCase);
                if (dot > 0) stem = stem.Substring(0, dot); else stem = Path.GetFileNameWithoutExtension(stem);
                return (dir.Length > 0 ? dir + "/" : "") + stem + ".landcover.bytes";
            }
        }
        [Tooltip("Regex for OSM name/ref. Matching roads get wide shoulders with a yellow line at the lane edge.")]
        public string wideShoulderRoads = "Victoria Road|^M6$";
        [Tooltip("Use wide shoulders only within these areas (latitude/longitude). Leave empty to apply wherever the name matches.")]
        public GeoBox[] wideShoulderZones = { new GeoBox { name = "Sea Point – Camps Bay", minLat = -33.953, maxLat = -33.895, minLon = 18.360, maxLon = 18.420 } };
        [Tooltip("Lane widths, shoulders and markings that supplement OSM tags.")]
        public RoadRules roadRules = new RoadRules();
        [Tooltip("Build rockfall shelters over the road (OSM tunnel=avalanche_protector, e.g. Chapman's Peak).")]
        public bool buildGalleries = true;
        [Tooltip("On standard roads, place the yellow line at the edge of the carriageway (South African standard).")]
        public bool edgeLinesOnNormalRoads = true;

        [Header("Lighting & Mood")]
        [Tooltip("Time-of-day preset. The table below lists settings in this order: Morning, Afternoon, EveningSun.")]
        public LightingPreset lightingPreset = LightingPreset.Afternoon;
        public LightingSettings[] lighting = DefaultLightingTable();

        [Header("Traffic")]
        [Tooltip("Build background traffic. The lane graph is saved alongside the route; cars drive at runtime.")]
        public bool buildTraffic = true;
        [Tooltip("Number of cars that can be active at once (pool size).")]
        [Range(0, 64)] public int trafficCars = 24;
        [Tooltip("Cars spawn this far ahead of the rider (m), never in view.")]
        public float trafficSpawnMin = 120f, trafficSpawnMax = 450f;
        [Tooltip("Cars behind the rider are removed beyond this distance (m).")]
        public float trafficDespawn = 500f;
        [Tooltip("Target speed when OSM has no maxspeed tag (km/h).")]
        public float urbanSpeedKmh = 50f, ruralSpeedKmh = 70f;

        [Header("Buildings")]
        [Range(0, 100)] public int syntyModularShare = 70;     // erste Reihe: Baukasten vs. verputzte Villen
        [Range(0, 100)] public int glassTowerShare = 60;        // große/hohe OSM-Gebäude als Synty-Glasbauten
        public float frontRowDistance = 55f;
        public bool backgroundFill = true;

        [Header("Vegetation")]
        [Tooltip("Near range (m from the route): dense plant clusters with full-detail models.")]
        public float vegetationNearDistance = 150f;
        [Tooltip("Middle range (m): larger clusters at the lowest level of detail. Beyond this range, only terrain textures and tree silhouettes appear where land cover indicates trees.")]
        public float vegetationMidDistance = 800f;
        [Tooltip("Maximum distance (m) for woodland and forest tree silhouettes; 0 = off.")]
        public float farTreeDistance = 3400f;
        [Tooltip("Maximum number of distant tree silhouettes to limit scene size.")]
        public int farTreeMax = 14000;
        [Tooltip("Overall plant cluster density (1 = default).")]
        [Range(.3f, 2f)] public float vegetationDensity = 1f;

        // Liegt ein lokaler Punkt (m, Ursprung = erster GPX-Punkt) in einer der wideShoulderZones? Keine Zonen = überall.
        public System.Func<Vector2, bool> WideShoulderZone(double lat0, double lon0)
        {
            if (wideShoulderZones == null || wideShoulderZones.Length == 0) return p => true;
            const double R = 6371000.0;
            double c = System.Math.Cos(lat0 * System.Math.PI / 180.0);
            var zones = wideShoulderZones;
            return p =>
            {
                double lat = lat0 + p.y / R * 180.0 / System.Math.PI, lon = lon0 + p.x / (R * c) * 180.0 / System.Math.PI;
                foreach (var z in zones) if (lat >= z.minLat && lat <= z.maxLat && lon >= z.minLon && lon <= z.maxLon) return true;
                return false;
            };
        }

        public LightingSettings ActiveLighting
        {
            get
            {
                var table = lighting != null && lighting.Length > (int)lightingPreset ? lighting : DefaultLightingTable();
                return table[(int)lightingPreset];
            }
        }

        // Werkseinstellungen der drei Stimmungen (eine Tabelle). Nachmittag = Standard: Sonne tief aus Nordwest, warmes Licht,
        // kühle Schatten. Bei flacher Sonne fällt weniger Licht auf den Boden, deshalb steigt die Intensität mit sinkender Sonne.
        public static LightingSettings[] DefaultLightingTable() => new[]
        {
            new LightingSettings
            {
                name = "Morgen", sunAzimuth = 105f, sunElevation = 19f, sunTemperature = 5300f, sunIntensity = 1.45f, shadowStrength = .8f,
                skyZenith = new Color(.26f, .50f, .80f), skyHorizon = new Color(.88f, .83f, .78f),
                sunGlow = new Color(1f, .72f, .45f), sunGlowStrength = .16f,
                fogColor = new Color(.83f, .80f, .78f), fogStart = 260f, fogEnd = 5500f,
                ambientSky = new Color(.50f, .63f, .82f), ambientEquator = new Color(.68f, .66f, .62f), ambientGround = new Color(.36f, .34f, .30f),
                postExposure = -.1f, whiteBalanceTemperature = 6f, whiteBalanceTint = 0f, contrast = 6f, saturation = 8f,
                shadowTint = new Color(.46f, .54f, .70f), highlightTint = new Color(.58f, .52f, .44f), splitBalance = 0f,
                bloomIntensity = .16f, bloomThreshold = .9f, bloomScatter = .6f, bloomTint = new Color(1f, .95f, .88f),
                vignetteIntensity = .18f, vignetteSmoothness = .4f
            },
            new LightingSettings
            {
                name = "Nachmittag", sunAzimuth = 300f, sunElevation = 24f, sunTemperature = 4800f, sunIntensity = 1.55f, shadowStrength = .85f,
                skyZenith = new Color(.22f, .47f, .78f), skyHorizon = new Color(.93f, .83f, .68f),
                sunGlow = new Color(1f, .62f, .30f), sunGlowStrength = .22f,
                fogColor = new Color(.90f, .80f, .66f), fogStart = 300f, fogEnd = 6000f,
                ambientSky = new Color(.50f, .62f, .80f), ambientEquator = new Color(.72f, .66f, .58f), ambientGround = new Color(.38f, .33f, .27f),
                postExposure = -.15f, whiteBalanceTemperature = 12f, whiteBalanceTint = 0f, contrast = 8f, saturation = 10f,
                shadowTint = new Color(.46f, .53f, .68f), highlightTint = new Color(.62f, .53f, .42f), splitBalance = 0f,
                bloomIntensity = .18f, bloomThreshold = .9f, bloomScatter = .6f, bloomTint = new Color(1f, .93f, .82f),
                vignetteIntensity = .2f, vignetteSmoothness = .4f
            },
            new LightingSettings
            {
                name = "Abendsonne", sunAzimuth = 286f, sunElevation = 9f, sunTemperature = 3700f, sunIntensity = 2.1f, shadowStrength = .9f,
                skyZenith = new Color(.20f, .38f, .68f), skyHorizon = new Color(.96f, .72f, .48f),
                sunGlow = new Color(1f, .50f, .18f), sunGlowStrength = .34f,
                fogColor = new Color(.92f, .68f, .48f), fogStart = 240f, fogEnd = 5200f,
                ambientSky = new Color(.42f, .52f, .72f), ambientEquator = new Color(.70f, .55f, .44f), ambientGround = new Color(.34f, .27f, .22f),
                postExposure = -.2f, whiteBalanceTemperature = 14f, whiteBalanceTint = 3f, contrast = 10f, saturation = 12f,
                shadowTint = new Color(.42f, .48f, .66f), highlightTint = new Color(.66f, .52f, .38f), splitBalance = -8f,
                bloomIntensity = .24f, bloomThreshold = .85f, bloomScatter = .65f, bloomTint = new Color(1f, .88f, .72f),
                vignetteIntensity = .24f, vignetteSmoothness = .45f
            }
        };

        [Header("On-Device World Generation (Prototype)")]
        [Tooltip("When enabled, the editor builds only the lighting, rider, camera and menu. The device builds the terrain, roads, buildings, vegetation and traffic at startup " +
                 "from the raw data in StreamingAssets/WorldGen/<Route> (GPX, OSM, elevation and land cover).")]
        public bool buildWorldOnDevice = false;
        public string DeviceDataDir => "Assets/StreamingAssets/WorldGen/" + routeName;

        public string BakedRoutePath => Path.ChangeExtension(gpxPath, ".route.txt");
        public string BakedTrafficPath => Path.ChangeExtension(gpxPath, ".traffic.txt");

        public const string DefaultPath = "Assets/StoryCycling/WorldGenData/Nordhoek.route.asset";

#if UNITY_EDITOR
        public static RouteWorldConfig LoadOrCreateDefault()
        {
            var cfg = UnityEditor.AssetDatabase.LoadAssetAtPath<RouteWorldConfig>(DefaultPath);
            if (cfg != null) return cfg;
            cfg = CreateInstance<RouteWorldConfig>();
            Directory.CreateDirectory(Path.GetDirectoryName(DefaultPath));
            UnityEditor.AssetDatabase.CreateAsset(cfg, DefaultPath);
            UnityEditor.AssetDatabase.SaveAssets();
            return cfg;
        }

        public static RouteWorldConfig Selected()
        {
            var cfg = UnityEditor.Selection.activeObject as RouteWorldConfig;
            if (cfg == null) Debug.LogWarning("No route configuration selected in the Project window. Using Nordhoek.");
            return cfg != null ? cfg : LoadOrCreateDefault();
        }
#endif
    }
}
