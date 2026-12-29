using System;
using System.Collections.Generic;

namespace StoryCycling.WorldGen
{
    // Ein Spur-/Routenpunkt in WGS84 + Höhe (Meter). Ele = double.NaN: GPX-Punkt ohne <ele> (GpxParser).
    public struct GeoPoint
    {
        public double Lat, Lon, Ele;
        public GeoPoint(double lat, double lon, double ele) { Lat = lat; Lon = lon; Ele = ele; }
        public bool HasEle => !double.IsNaN(Ele) && !double.IsInfinity(Ele);
    }

    // Füllt fehlende GPX-Höhen vor dem Weltbau (ANF-26). Ohne Unity-Bezug, damit dotnet es prüfen kann (scripts/ci/test-elevation-gaps.sh).
    public static class GeoElevation
    {
        public const double EarthRadius = 6371000.0;   // wie GpxParser.ProjectToLocalMeters

        public static int CountMissing(List<GeoPoint> pts)
        {
            if (pts == null) return 0;
            int n = 0;
            for (int i = 0; i < pts.Count; i++) if (!pts[i].HasEle) n++;
            return n;
        }

        // Füllt Punkte ohne Höhe in place; Rückgabe = Anzahl gefüllter Punkte. Bekannte Höhen werden nie verändert
        // (Strecke ohne Lücke: Liste unberührt, bitgleich).
        // Innere Lücken: linear zwischen den bekannten Nachbarn über die horizontale Strecke.
        // Vor dem ersten / nach dem letzten bekannten Punkt und Strecken ganz ohne Höhe: demAt(lat, lon) (absolute Höhe);
        // ohne Sampler oder bei ungültigem Wert die nächste bekannte Höhe, gibt es keine: 0 m.
        public static int FillGaps(List<GeoPoint> pts, Func<double, double, double> demAt)
        {
            if (CountMissing(pts) == 0) return 0;
            int n = pts.Count, first = -1, last = -1;
            for (int i = 0; i < n; i++)
                if (pts[i].HasEle) { if (first < 0) first = i; last = i; }

            // kumulative horizontale Distanz, equirektangulär um pts[0] (wie die lokale Projektion)
            var d = new double[n];
            double lat0 = pts[0].Lat * Math.PI / 180.0, cos0 = Math.Cos(lat0);
            for (int i = 1; i < n; i++)
            {
                double dx = EarthRadius * (pts[i].Lon - pts[i - 1].Lon) * Math.PI / 180.0 * cos0;
                double dz = EarthRadius * (pts[i].Lat - pts[i - 1].Lat) * Math.PI / 180.0;
                d[i] = d[i - 1] + Math.Sqrt(dx * dx + dz * dz);
            }

            int filled = 0, a = -1;
            for (int i = 0; i < n; i++)
            {
                if (pts[i].HasEle) { a = i; continue; }
                double ele;
                if (a >= 0 && i < last)
                {
                    int b = i + 1;
                    while (!pts[b].HasEle) b++;
                    double ea = pts[a].Ele, eb = pts[b].Ele, span = d[b] - d[a];
                    ele = span > 0 ? ea + (eb - ea) * (d[i] - d[a]) / span : ea;
                }
                else
                {
                    double fallback = first < 0 ? 0.0 : (i < first ? pts[first].Ele : pts[last].Ele);
                    ele = fallback;
                    if (demAt != null)
                    {
                        double s = demAt(pts[i].Lat, pts[i].Lon);
                        if (!double.IsNaN(s) && !double.IsInfinity(s)) ele = s;
                    }
                }
                pts[i] = new GeoPoint(pts[i].Lat, pts[i].Lon, ele);
                filled++;
            }
            return filled;
        }
    }
}
