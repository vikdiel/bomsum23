# bomsum23

Procedural world generation for Unity: turns a GPX track into a rideable 3D world with terrain, roads and
junctions, buildings, vegetation, signs, traffic lights and background traffic. Extracted from the Story Cycling app.

## How it works

| Step | Code (`Assets/StoryCycling/Runtime/WorldGen/`) |
| --- | --- |
| Read and clean the GPX | `GpxParser`, `GpxImport`, `RoutePreprocessor`, `RouteSpline` |
| Download OSM, elevation and land cover | `Fetch/` |
| Match the track to the OSM road network | `Pipeline/RouteMatcher` |
| Roads, junctions, markings, signals | `Pipeline/RoadNet`, `RoadSurface`, `RoadNetMesher`, `RoadSigns`, `SignalAssembly` |
| Terrain and ground texture | `Pipeline/DemGrid`, `WorldTerrain`, `TerrainPaint` |
| Buildings and street details | `Pipeline/OsmBuildingPlacer`, `ProceduralHouses`, `OsmDetailPlacer` |
| Vegetation by ecotope | `Pipeline/EcotopeMap`, `VegetationScatter`, `VegetationBuilder` |
| Background traffic | `Pipeline/TrafficGraphBuilder`, `TrafficSim`, `TrafficSystem` |

`Pipeline/RouteWorldBuild.Run` ties the steps together. The editor (`GpxSceneBuilder`) and the device
(`RuntimeWorldBuilder`) both call it.

## Requirements

- Unity **6000.6.2f1** with the **Universal Render Pipeline** and the uGUI package
- For buildings, props and plants: your own licensed copies of Synty **PolygonCity**, **PolygonGeneric** and
  **PolygonNatureBiomes** under `Assets/Synty/`. They are not part of this repository. Without them, catalog-based
  buildings and vegetation are skipped.

## Usage

1. Copy `Assets/StoryCycling` into a URP project.
2. With the Synty packs installed: **Story Cycling → WorldGen → Build Catalog from Synty**.
   Optional: **Build Landmarks** (Cape Town landmarks made from primitives).
3. Create a route asset (**Create → Story Cycling → Route World**), set its name and file paths, and put your GPX at `gpxPath`.
4. With the asset selected, run **Fetch OSM**, **Fetch DEM** and **Fetch Land Cover for Selected Route**.
5. Run **Build Selected Route World**.

The defaults are tuned for the first test route near Cape Town (left-hand traffic, fynbos vegetation).

## Connecting your own ride

The scene contains an empty `Rider` object at the start of the route, with the camera attached. Move it with
`GpxRide.Position(distance, offset, height)` and report progress with `GpxRide.ReportRide(distance, speed)` so traffic
reacts to the rider. After an on-device build, `RuntimeWorldBuilder.RouteChanged` signals that the new riding line is loaded.

## Checks

Pure C# checks that run without Unity (need a .NET 8 SDK):

```
bash scripts/ci/test-gpx-import.sh
bash scripts/ci/test-elevation-gaps.sh
```

Data sources and third-party code: [CREDITS.md](CREDITS.md).

## License

Copyright 2026 vikdiel. Licensed under the [Apache License 2.0](LICENSE).

Exceptions: LibTessDotNet keeps its own license (SGI Free Software License B 2.0). Downloaded map data and Synty assets
are subject to their own terms, see [CREDITS.md](CREDITS.md).
