using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace StoryCycling.WorldGen
{
    // Customer import only; editor world generation retains its existing parser.
    public sealed class GpxImport
    {
        public const int MaxFileBytes = 8 * 1024 * 1024;
        public const double DefaultMaxKm = 150;
        private const int MaxPoints = 100000;

        public readonly struct Point
        {
            public readonly double Latitude, Longitude, DistanceMeters;
            public readonly double? Elevation;

            internal Point(double lat, double lon, double? elevation, double distance)
            {
                Latitude = lat; Longitude = lon; Elevation = elevation; DistanceMeters = distance;
            }
        }

        public string Name { get; private set; }
        public double DistanceMeters { get; private set; }
        public double? AscentMeters { get; private set; } = 0;
        public IReadOnlyList<IReadOnlyList<Point>> Segments { get; private set; }

        private GpxImport() { }

        public static GpxImport Parse(Stream input, string fallbackName, double maxKm = DefaultMaxKm)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            if (!Finite(maxKm) || maxKm <= 0) throw new ArgumentOutOfRangeException(nameof(maxKm));
            XDocument doc;
            using (var bytes = new MemoryStream())
            {
                var chunk = new byte[16384];
                int n;
                while ((n = input.Read(chunk, 0, chunk.Length)) > 0)
                {
                    if (bytes.Length + n > MaxFileBytes) throw new InvalidDataException("GPX file exceeds the 8 MiB limit.");
                    bytes.Write(chunk, 0, n);
                }
                bytes.Position = 0;
                var settings = new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    MaxCharactersInDocument = MaxFileBytes
                };
                try
                {
                    using (var reader = XmlReader.Create(bytes, settings))
                        doc = XDocument.Load(reader);
                }
                catch (XmlException ex) { throw new InvalidDataException("Invalid GPX XML.", ex); }
            }

            var root = doc.Root;
            XNamespace ns = root.Name.Namespace;
            if (root.Name != ns + "gpx" ||
                (ns != "http://www.topografix.com/GPX/1/1" && ns != "http://www.topografix.com/GPX/1/0" && ns != XNamespace.None))
                throw new InvalidDataException("Unsupported GPX file.");

            var result = new GpxImport();
            var segments = new List<IReadOnlyList<Point>>();
            int totalPoints = 0;
            foreach (var path in root.Elements())
            {
                if (path.Name == ns + "trk")
                    foreach (var segment in path.Elements(ns + "trkseg"))
                        Add(segment, ns + "trkpt", path);
                else if (path.Name == ns + "rte") Add(path, ns + "rtept", path);
            }

            if (segments.Count == 0) throw new InvalidDataException("GPX contains no rideable route with at least two distinct points.");
            string name = result.Name ?? ((string)root.Element(ns + "metadata")?.Element(ns + "name"))?.Trim()
                ?? ((string)root.Element(ns + "name"))?.Trim();
            if (string.IsNullOrWhiteSpace(name)) name = fallbackName;
            if (string.IsNullOrWhiteSpace(name)) name = "GPX route";
            result.Name = name.Length > 120 ? name.Substring(0, 120) : name;
            result.Segments = segments.AsReadOnly();
            return result;

            void Add(XElement segment, XName pointName, XElement path)
            {
                var points = new List<Point>();
                double distance = 0;
                double? ascent = 0;
                foreach (var node in segment.Elements(pointName))
                {
                    if (++totalPoints > MaxPoints) throw new InvalidDataException("GPX exceeds the limit of 100,000 points.");
                    if (!Number((string)node.Attribute("lat"), out double lat) || Math.Abs(lat) > 90 ||
                        !Number((string)node.Attribute("lon"), out double lon) || Math.Abs(lon) > 180)
                        throw new InvalidDataException("GPX coordinates are missing or invalid.");
                    double? elevation = null;
                    var ele = node.Element(ns + "ele");
                    if (ele != null)
                    {
                        if (!Number(ele.Value, out double value) || Math.Abs(value) > float.MaxValue)
                            throw new InvalidDataException("GPX contains invalid elevation values.");
                        elevation = value;
                    }
                    else ascent = null;
                    if (points.Count > 0)
                    {
                        var prev = points[points.Count - 1];
                        distance += HaversineDistance(prev, lat, lon);
                        if (prev.Elevation.HasValue && elevation.HasValue)
                            ascent += Math.Max(0, elevation.Value - prev.Elevation.Value);
                        if (result.DistanceMeters + distance > maxKm * 1000)
                            throw new InvalidDataException("GPX route exceeds " + maxKm.ToString("G", CultureInfo.GetCultureInfo("en-US")) + " km.");
                    }
                    points.Add(new Point(lat, lon, elevation, result.DistanceMeters + distance));
                }
                if (distance <= 0.001) return;
                segments.Add(points.AsReadOnly());
                result.DistanceMeters += distance;
                result.AscentMeters += ascent;
                var title = ((string)path.Element(ns + "name"))?.Trim();
                if (result.Name == null && !string.IsNullOrEmpty(title)) result.Name = title;
            }
        }

        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        private static bool Number(string text, out double value) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && Finite(value);

        private static double HaversineDistance(Point previous, double latitude, double longitude)
        {
            const double R = 6371000;
            const double rad = Math.PI / 180;
            double dLat = (latitude - previous.Latitude) * rad;
            double dLon = (longitude - previous.Longitude) * rad;
            double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                       Math.Cos(previous.Latitude * rad) * Math.Cos(latitude * rad) *
                       Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return 2 * R * Math.Asin(Math.Sqrt(Math.Max(0, Math.Min(1, a))));
        }
    }
}
