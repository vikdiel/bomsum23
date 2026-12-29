using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace StoryCycling.WorldGen
{
    // Größenprüfung und deutsche Fehlermeldungen für den Weltbau importierter GPX-Strecken (ANF-24).
    // Entwurf Apex (Versuch 1), Integration Alfred: leere Rohmeldung ohne "()".
    public static class ImportedWorldMessages
    {
        public const double MaxRouteKm = 70;
        public const double MaxSpanKm = 25;
        public enum Kind { Network, Service, Length, Data, Build }

        public static void SpanKm(GpxImport route, out double northSouthKm, out double eastWestKm)
        {
            var points = route.Segments.SelectMany(segment => segment);
            var minLat = points.Min(p => p.Latitude);
            var maxLat = points.Max(p => p.Latitude);
            var minLon = points.Min(p => p.Longitude);
            var maxLon = points.Max(p => p.Longitude);
            var avgLat = (minLat + maxLat) / 2;

            northSouthKm = (maxLat - minLat) * 111.32;
            eastWestKm = (maxLon - minLon) * 111.32 * Math.Cos(avgLat * Math.PI / 180);
        }

        public static string CheckSize(GpxImport route)
        {
            SpanKm(route, out double northSouthKm, out double eastWestKm);
            var distanceKm = route.DistanceMeters / 1000;

            if (distanceKm > MaxRouteKm)
            {
                return $"The route is {distanceKm.ToString("N1", CultureInfo.GetCultureInfo("en-US"))} km long. Full world generation on iPad currently supports up to {MaxRouteKm} km.";
            }
            if (northSouthKm > MaxSpanKm || eastWestKm > MaxSpanKm)
            {
                return $"The route spans {northSouthKm.ToString("N1", CultureInfo.GetCultureInfo("en-US"))} × {eastWestKm.ToString("N1", CultureInfo.GetCultureInfo("en-US"))} km. Full world generation on iPad currently supports up to {MaxSpanKm} km in each direction.";
            }
            return null;
        }

        public static Kind Classify(string raw)
        {
            if (raw == null || string.IsNullOrEmpty(raw)) return Kind.Build;
            raw = raw.ToLowerInvariant();

            if (Application.internetReachability == NetworkReachability.NotReachable ||
                raw.Contains("resolve") || raw.Contains("connect") || raw.Contains("timeout") || raw.Contains("timed out") || raw.Contains("offline") || raw.Contains("ssl") || raw.Contains("network") || raw.Contains("internet"))
                return Kind.Network;

            if (raw.Contains("http") || raw.Contains("wms") || raw.Contains("unavailable") || raw.Contains("service") || raw.Contains("429") || raw.Contains("500") || raw.Contains("502") || raw.Contains("503") || raw.Contains("504") || raw.Contains("overpass"))
                return Kind.Service;

            if (raw.Contains("gpx"))
                return Kind.Data;

            return Kind.Build;
        }

        public static string ForUser(Kind kind, string raw)
        {
            var message = "";
            var hint = "";

            switch (kind)
            {
                case Kind.Network:
                    message = "No internet connection.";
                    hint = "The first build downloads map, elevation and land cover data. After that, you can ride offline.";
                    break;
                case Kind.Service:
                    message = "A map service is not responding.";
                    hint = "Try again later. Downloaded data stays in the cache.";
                    break;
                case Kind.Length:
                    message = "This route is too large for full world generation.";
                    hint = "Choose a shorter GPX route or ride offline with roads only.";
                    break;
                case Kind.Data:
                    message = "This GPX file cannot be used.";
                    hint = "Choose another file.";
                    break;
                case Kind.Build:
                    message = "World generation failed.";
                    hint = "Your current route is still active.";
                    break;
            }

            if (!string.IsNullOrEmpty(raw) && raw.Length > 300)
                raw = raw.Substring(0, 300) + "…";

            return string.IsNullOrEmpty(raw) ? $"{message}\n{hint}" : $"{message}\n{hint}\n({raw})";
        }

        public static string ForUser(string raw) => ForUser(Classify(raw), raw);
    }
}
