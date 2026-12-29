using System;
using System.IO;
using System.IO.Compression;
using UnityEngine;

namespace StoryCycling.WorldGen.Editor
{
    // Höhenraster (DEM) im SELBEN lokalen ENU-Frame wie GPX/OSM (Ursprung = erster GPX-Punkt).
    // Werte sind ABSOLUTE Meereshöhen in Metern; der Szenen-Builder zieht die Höhe des
    // ersten GPX-Punkts ab (GpxParser rechnet y relativ zum Start).
    // Datei: gzip( "SCDEM1" | w | h | minX | minZ | cell | lat0 | lon0 | short[w*h] Dezimeter ).
    public sealed class DemGrid
    {
        public const float FetchMargin = 5000f;    // Gelände rund um die Route (Berge im Hintergrund!) — DemFetcher holt so viel, WorldTerrain nutzt es
        public int Width, Height;
        public float MinX, MinZ, Cell;
        public double OriginLat, OriginLon;
        public short[] Decimetres;

        public float MaxX => MinX + (Width - 1) * Cell;
        public float MaxZ => MinZ + (Height - 1) * Cell;

        public float Raw(int ix, int iz)
        {
            ix = Mathf.Clamp(ix, 0, Width - 1);
            iz = Mathf.Clamp(iz, 0, Height - 1);
            return Decimetres[iz * Width + ix] * 0.1f;
        }

        // Bilinear, absolute Höhe in Metern. Außerhalb des Rasters: Randwert.
        public float Sample(float x, float z)
        {
            float fx = (x - MinX) / Cell, fz = (z - MinZ) / Cell;
            int ix = Mathf.FloorToInt(fx), iz = Mathf.FloorToInt(fz);
            float tx = fx - ix, tz = fz - iz;
            float a = Raw(ix, iz), b = Raw(ix + 1, iz), c = Raw(ix, iz + 1), d = Raw(ix + 1, iz + 1);
            return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), tz);
        }

        // Absolute Höhe an Breite/Länge (Grad): gleiche Projektion wie GpxParser.ProjectToLocalMeters um den Raster-Ursprung.
        public float SampleLatLon(double lat, double lon)
        {
            const double R = 6371000.0;
            double lat0 = OriginLat * Math.PI / 180.0, lon0 = OriginLon * Math.PI / 180.0;
            float x = (float)(R * (lon * Math.PI / 180.0 - lon0) * Math.Cos(lat0));
            float z = (float)(R * (lat * Math.PI / 180.0 - lat0));
            return Sample(x, z);
        }

        // Uniform absolute height, deliberately not a reconstruction of terrain.
        // GPX heights are retained independently for the road spline.
        internal static DemGrid FlatFallback(System.Collections.Generic.List<GeoPoint> points)
        {
            var local = GpxParser.ProjectToLocalMeters(points);
            const float margin = 1500f;
            float minX = 0, minZ = 0, maxX = 0, maxZ = 0;
            foreach (var point in local)
            {
                minX = Mathf.Min(minX, point.x); maxX = Mathf.Max(maxX, point.x);
                minZ = Mathf.Min(minZ, point.z); maxZ = Mathf.Max(maxZ, point.z);
            }
            float cell = Mathf.Ceil(Mathf.Max(maxX - minX + 2 * margin, maxZ - minZ + 2 * margin) / 63f);
            int width = Mathf.CeilToInt((maxX - minX + 2 * margin) / cell) + 1;
            int height = Mathf.CeilToInt((maxZ - minZ + 2 * margin) / cell) + 1;
            var grid = new DemGrid
            {
                OriginLat = points[0].Lat, OriginLon = points[0].Lon,
                MinX = minX - margin, MinZ = minZ - margin, Cell = cell,
                Width = width, Height = height, Decimetres = new short[width * height]
            };
            // Store a representable surface in Int16 decimetres; the spline preserves elevations.
            short flat = ToDecimetres((float)points[0].Ele);
            for (int i = 0; i < grid.Decimetres.Length; i++) grid.Decimetres[i] = flat;
            return grid;
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var fs = File.Create(path))
            using (var gz = new GZipStream(fs, System.IO.Compression.CompressionLevel.Optimal))
            using (var w = new BinaryWriter(gz))
            {
                w.Write("SCDEM1");
                w.Write(Width); w.Write(Height);
                w.Write(MinX); w.Write(MinZ); w.Write(Cell);
                w.Write(OriginLat); w.Write(OriginLon);
                for (int i = 0; i < Decimetres.Length; i++) w.Write(Decimetres[i]);
            }
        }

        public static DemGrid Load(string path)
        {
            using (var fs = File.OpenRead(path))
            using (var gz = new GZipStream(fs, CompressionMode.Decompress))
            using (var r = new BinaryReader(gz))
            {
                if (r.ReadString() != "SCDEM1") throw new InvalidDataException("Kein DEM-File: " + path);
                var g = new DemGrid
                {
                    Width = r.ReadInt32(), Height = r.ReadInt32(),
                    MinX = r.ReadSingle(), MinZ = r.ReadSingle(), Cell = r.ReadSingle(),
                    OriginLat = r.ReadDouble(), OriginLon = r.ReadDouble()
                };
                g.Decimetres = new short[g.Width * g.Height];
                for (int i = 0; i < g.Decimetres.Length; i++) g.Decimetres[i] = r.ReadInt16();
                return g;
            }
        }

        public static short ToDecimetres(float metres)
        {
            return (short)Mathf.Clamp(Mathf.RoundToInt(metres * 10f), short.MinValue + 1, short.MaxValue);
        }

        public bool MatchesOrigin(GeoPoint origin)
        {
            return Math.Abs(origin.Lat - OriginLat) < 1e-6 && Math.Abs(origin.Lon - OriginLon) < 1e-6;
        }
    }
}
