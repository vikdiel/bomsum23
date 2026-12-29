using System;
using System.Collections;
using System.IO;
using System.Text;
using StoryCycling.WorldGen;
using StoryCycling.WorldGen.Editor;
using UnityEngine;
using UnityEngine.UI;

namespace StoryCycling
{
    // Weltbau auf dem Gerät (Prototyp): baut beim Start aus den Rohdaten in StreamingAssets/WorldGen/<Route> (route.gpx, osm.xml, dem.bytes, landcover.bytes)
    // Gelände, Straßen, Gebäude, Details, Vegetation und Verkehr — mit demselben Code wie der Editor (RouteWorldBuild). Zeigt den Fortschritt,
    // misst jeden Schritt und meldet Zeit und Speicher (Konsole/Xcode und am Ende eingeblendet). Die Szene (Licht, Fahrer, Menü) baut der Editor.
    public sealed class RuntimeWorldBuilder : MonoBehaviour
    {
        public RouteWorldConfig config;
        public AssetCatalog catalog;
        [Tooltip("URP Lit template (includes the shader and detail variant in the build)")] public Material litTemplate;
        public Material oceanSource;
        public string[] landmarkNames = new string[0];
        public GameObject[] landmarks = new GameObject[0];
        public Transform rider;
        [Tooltip("Build the StreamingAssets route at startup. When disabled, only imported GPX routes are built on demand.")]
        public bool buildOnStart = true;

        public static bool Building { get; private set; }
        // Gemeldet, sobald GpxRide die neu gebaute Fahrlinie enthält (hier hängt sich die eigene Fahrsteuerung ein).
        public static event Action RouteChanged;
        public string DataDir => Path.Combine(Application.streamingAssetsPath, "WorldGen", config != null ? config.routeName : "");

        private GameObject overlay;
        private Text title, stepText, detail;
        private RectTransform bar;
        private Action<float, string> externalProgress;

        private void Start()
        {
            if (!buildOnStart) return;
            if (config == null) { Debug.LogError("World build: no RouteWorldConfig assigned."); return; }
            StartCoroutine(Run());
        }

        private void OnDestroy() { Building = false; }

        private IEnumerator Run()
        {
            Building = true;
            BuildOverlay();
            SetProgress("Reading source data", 0f);
            yield return null;
            string dir = DataDir;
            var input = new RouteWorldInputs
            {
                Gpx = Path.Combine(dir, "route.gpx"), Osm = Path.Combine(dir, "osm.xml"),
                Dem = Path.Combine(dir, "dem.bytes"), LandCover = Path.Combine(dir, "landcover.bytes"),
            };
            if (!File.Exists(input.Gpx) || !File.Exists(input.Dem))
            {
                Fail($"Missing source files in {dir} (route.gpx, dem.bytes) — rebuild the world in the Editor with 'On-device world build' enabled.");
                yield break;
            }
            long mem0 = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
            var result = new RouteWorldResult();
            var it = RouteWorldBuild.Run(config, input, catalog, new Sink(this), result, checks: false);
            long maxObservedAllocation = mem0;
            double longestSliceMs = 0;
            var slice = new System.Diagnostics.Stopwatch();
            while (true)
            {
                bool more; Exception error = null;
                slice.Restart();
                try { more = it.MoveNext(); }
                catch (Exception e) { error = e; more = false; }
                slice.Stop();
                longestSliceMs = Math.Max(longestSliceMs, slice.Elapsed.TotalMilliseconds);
                maxObservedAllocation = Math.Max(maxObservedAllocation, UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong());
                if (error != null) { Debug.LogException(error); Fail("World build stopped: " + error.Message); yield break; }
                if (!more) break;
                yield return null;
            }

            SetProgress("Riding line and traffic", .95f);
            yield return null;
            var t0 = System.Diagnostics.Stopwatch.StartNew();
            if (result.BakedRoute != null && GpxRide.LoadBaked(result.BakedRoute)) RouteChanged?.Invoke();
            var traffic = TrafficWorld.Build(config, result.Net, result.Surface, catalog, result.CarPaint, rider, out var graph);
            if (traffic != null) traffic.preloaded = graph;
            result.Timings.Add(new System.Collections.Generic.KeyValuePair<string, double>("Riding line and traffic", t0.Elapsed.TotalSeconds));
            longestSliceMs = Math.Max(longestSliceMs, t0.Elapsed.TotalMilliseconds);
            maxObservedAllocation = Math.Max(maxObservedAllocation, UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong());
            double total = result.TotalSeconds + t0.Elapsed.TotalSeconds;
            GC.Collect();
            long mem1 = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();

            var sb = new StringBuilder();
            sb.Append($"World built in {total:0.0} s · Memory {mem1 / 1048576} MB (+{(mem1 - mem0) / 1048576} MB) · Device {SystemInfo.deviceModel}, {SystemInfo.systemMemorySize} MB RAM\n");
            sb.Append($"Longest synchronous build step: {longestSliceMs:0.0} ms · largest Unity allocation measured between stages: {maxObservedAllocation / 1048576} MiB (not peak RAM usage)\n");
            foreach (var kv in result.Timings) sb.Append($"  {kv.Key}: {kv.Value:0.0} s\n");
            Debug.Log("On-device world build — " + sb);
            Building = false;
            title.text = "World ready";
            stepText.text = $"{total:0} s";
            detail.text = sb.ToString();
            bar.anchorMax = new Vector2(1f, 1f);
            yield return new WaitForSecondsRealtime(6f);
            Destroy(overlay);
        }

        // ---------------------------------------------------------------- Importierte GPX (ANF-23)
        // Gleiche Voreinstellungen wie ein neues 'Route World'-Asset im Editor (Create > Story Cycling > Route World), nur die Dateipfade
        // zeigen in den Routen-Cache. 'Build Selected Route World' liest genau diese Felder.
        internal static RouteWorldConfig ImportedConfig(string routeName, ImportedRouteCache.Paths paths)
        {
            var cfg = ScriptableObject.CreateInstance<RouteWorldConfig>();
            cfg.name = routeName;
            cfg.routeName = routeName;
            cfg.gpxPath = paths.Gpx; cfg.osmPath = paths.Osm; cfg.demPath = paths.Dem; cfg.landCoverPath = paths.LandCover;
            return cfg;
        }

        // Eingaben wie im Editor (GpxSceneBuilder): Gpx/Osm/Dem/LandCover aus der Config, osm2streets nur wenn eingeschaltet (Standard aus).
        internal static RouteWorldInputs InputsFor(RouteWorldConfig cfg) => new RouteWorldInputs
        {
            Gpx = cfg.gpxPath, Osm = cfg.osmPath, Dem = cfg.demPath, LandCover = cfg.LandCoverFile, Osm2StreetsJunctions = null,
        };

        internal sealed class BuiltWorld
        {
            public GameObject World, Traffic;
            public string BakedRoute;
            public RouteSpline Spline;
            public double Seconds;
        }

        // Baut die Welt einer importierten Strecke mit RouteWorldBuild (derselbe Code und dieselben Eingaben wie im Editor) plus Verkehr.
        // Die aktive Strecke bleibt unangetastet; bei Fehlern wird alles Neue verworfen. Übernahme macht der Aufrufer.
        internal IEnumerator BuildImported(RouteWorldConfig cfg, Action<float, string> progress, Action<string, BuiltWorld> done)
        {
            if (Building) { done("A world build is already in progress.", null); yield break; }
            if (catalog == null) { done("This scene has no asset catalog. Rebuild the scene in the Editor.", null); yield break; }
            Building = true;
            externalProgress = progress;
            var result = new RouteWorldResult();
            var it = RouteWorldBuild.Run(cfg, InputsFor(cfg), catalog, new Sink(this), result, checks: false);
            string error = null;
            while (true)
            {
                bool more;
                try { more = it.MoveNext(); }
                catch (Exception e) { Debug.LogException(e); error = "World build stopped: " + e.Message; more = false; }
                if (!more) break;
                yield return null;
            }
            TrafficSystem traffic = null;
            double seconds = result.TotalSeconds;
            if (error == null)
            {
                progress(.97f, "Traffic");
                yield return null;
                var t0 = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    traffic = TrafficWorld.Build(cfg, result.Net, result.Surface, catalog, result.CarPaint, rider, out var graph);
                    if (traffic != null) traffic.preloaded = graph;
                }
                catch (Exception e) { Debug.LogException(e); error = "Traffic generation stopped: " + e.Message; }
                seconds += t0.Elapsed.TotalSeconds;
            }
            externalProgress = null;
            Building = false;
            if (error == null && (result.World == null || result.Spline == null || result.Spline.Length <= 0f)) error = "The world build produced no rideable route.";
            if (error != null)
            {
                if (result.World != null) Destroy(result.World.gameObject);
                if (traffic != null) Destroy(traffic.gameObject);
                done(error, null);
                yield break;
            }
            Debug.Log($"World build (imported GPX '{cfg.routeName}'): {seconds:0.0} s, Memory {UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / 1048576} MB.");
            done(null, new BuiltWorld { World = result.World.gameObject, Traffic = traffic != null ? traffic.gameObject : null, BakedRoute = result.BakedRoute, Spline = result.Spline, Seconds = seconds });
        }

        private void Fail(string msg)
        {
            Debug.LogError("World build: " + msg);
            Building = false;
            if (title != null) { title.text = "World build failed"; stepText.text = ""; detail.text = msg; }
        }

        private void SetProgress(string what, float t)
        {
            if (externalProgress != null) { externalProgress(t, what); return; }
            if (stepText == null) return;
            stepText.text = what;
            bar.anchorMax = new Vector2(Mathf.Clamp01(t), 1f);
        }

        // ---------------------------------------------------------------- Ladeanzeige
        private void BuildOverlay()
        {
            overlay = new GameObject("Weltbau", typeof(Canvas), typeof(CanvasScaler));
            var canvas = overlay.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 500;
            var scaler = overlay.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.referenceResolution = new Vector2(1440, 900); scaler.matchWidthOrHeight = .5f;
            var bg = Box(overlay.transform, Vector2.zero, Vector2.one, new Color(.035f, .095f, .125f, .96f));
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            title = Label(bg, font, "Building your world", 44, new Vector2(.1f, .62f), new Vector2(.9f, .72f), new Color(.96f, .94f, .86f));
            stepText = Label(bg, font, "", 26, new Vector2(.1f, .54f), new Vector2(.9f, .61f), new Color(.15f, .66f, .62f));
            var track = Box(bg, new Vector2(.1f, .50f), new Vector2(.9f, .515f), new Color(.16f, .25f, .28f));
            bar = Box(track, Vector2.zero, new Vector2(0f, 1f), new Color(.15f, .66f, .62f));
            detail = Label(bg, font, "Creating terrain, roads, buildings and vegetation from the route’s map data.", 18, new Vector2(.1f, .12f), new Vector2(.9f, .47f), new Color(.72f, .82f, .82f));
            detail.alignment = TextAnchor.UpperLeft;
        }
        private static RectTransform Box(Transform parent, Vector2 min, Vector2 max, Color c)
        {
            var r = new GameObject("Box", typeof(RectTransform)).GetComponent<RectTransform>();
            r.SetParent(parent, false); r.anchorMin = min; r.anchorMax = max; r.offsetMin = r.offsetMax = Vector2.zero;
            r.gameObject.AddComponent<Image>().color = c;
            return r;
        }
        private static Text Label(Transform parent, Font font, string value, int size, Vector2 min, Vector2 max, Color c)
        {
            var r = new GameObject("Text", typeof(RectTransform)).GetComponent<RectTransform>();
            r.SetParent(parent, false); r.anchorMin = min; r.anchorMax = max; r.offsetMin = r.offsetMax = Vector2.zero;
            var t = r.gameObject.AddComponent<Text>(); t.font = font; t.fontSize = size; t.color = c; t.text = value; t.alignment = TextAnchor.MiddleCenter;
            t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Overflow; t.raycastTarget = false;
            return t;
        }

        // ---------------------------------------------------------------- Ausgabe in den Speicher
        private sealed class Sink : IWorldSink
        {
            private readonly RuntimeWorldBuilder owner;
            public Sink(RuntimeWorldBuilder o) { owner = o; }
            public Mesh Mesh(Mesh mesh) => mesh;
            public Texture2D Texture(Texture2D tex, string name, bool repeat, int maxSize)
            {
                tex.name = name; tex.wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear; tex.anisoLevel = repeat ? 4 : 1;
                tex.Apply(tex.mipmapCount > 1, true);                                   // Mipmaps, CPU-Kopie freigeben
                return tex;
            }
            public T Asset<T>(T asset) where T : UnityEngine.Object => asset;
            public Material NewLit()
            {
                Material m;
                if (owner.litTemplate != null) m = new Material(owner.litTemplate);
                else
                {
                    var shader = Shader.Find("Universal Render Pipeline/Lit");
                    if (shader == null) throw new InvalidOperationException("The build is missing the URP Lit shader. Assign litTemplate.");
                    m = new Material(shader);
                }
                m.DisableKeyword("_DETAIL_MULX2"); m.SetTexture("_DetailAlbedoMap", null);
                m.SetTexture("_BaseMap", null); m.mainTexture = null;
                return m;
            }
            public Material OceanSource() => owner.oceanSource;
            public GameObject Landmark(string name)
            {
                for (int i = 0; i < owner.landmarkNames.Length && i < owner.landmarks.Length; i++) if (owner.landmarkNames[i] == name) return owner.landmarks[i];
                return null;
            }
            public void Progress(string what, float t) => owner.SetProgress(what, t);
        }
    }
}
