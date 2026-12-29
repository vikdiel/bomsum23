using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace StoryCycling.WorldGen
{
    internal static class ImportedProjection
    {
        public static List<Vector3> Build(GpxImport route)
        {
            if (route.Segments.Count != 1)
                throw new InvalidDataException("Select one continuous GPX segment to ride.");
            var points = route.Segments[0];
            // Use an unwrapped longitude so a crossing of ±180° stays local.
            var geo = new List<GeoPoint>();
            double previous = points[0].Longitude, longitude = previous;
            double height = 0;
            foreach (var pt in points) if (pt.Elevation.HasValue) { height = pt.Elevation.Value; break; }
            foreach (var pt in points)
            {
                double delta = pt.Longitude - previous;
                longitude += delta > 180 ? delta - 360 : delta < -180 ? delta + 360 : delta;
                previous = pt.Longitude;
                height = pt.Elevation ?? height;
                if (Math.Abs(height) > 12000) throw new InvalidDataException("GPX elevation is outside the supported range.");
                if (geo.Count > 0 && geo[geo.Count-1].Lat == pt.Latitude && geo[geo.Count-1].Lon == longitude) continue;
                geo.Add(new GeoPoint(pt.Latitude, longitude, height));
            }
            return GpxParser.ProjectToLocalMeters(geo);
        }
    }
}
