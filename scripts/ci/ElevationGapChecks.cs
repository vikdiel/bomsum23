using System;
using System.Collections.Generic;
using StoryCycling.WorldGen;

// dotnet-Prüfung der GPX-Höhenlückenfüllung (ANF-26): GeoElevation.FillGaps ohne Unity.
static class ElevationGapChecks
{
    static int failed, passed;
    static void Check(bool ok, string what) { if (ok) passed++; else { failed++; Console.WriteLine("ERROR: " + what); } }
    static bool Near(double a, double b, double eps = 1e-6) => Math.Abs(a - b) <= eps;
    static List<GeoPoint> Line(params double[] ele)
    {
        // gleichmäßig nach Norden, ~111 m je Punkt
        var pts = new List<GeoPoint>();
        for (int i = 0; i < ele.Length; i++) pts.Add(new GeoPoint(-34.0 + i * 0.001, 18.35, ele[i]));
        return pts;
    }
    const double N = double.NaN;

    static int Main()
    {
        int demCalls = 0;
        Func<double, double, double> dem = (lat, lon) => { demCalls++; return 1000.0 + (lat + 34.0) * 100000.0; };   // 1000 + 100 je Punkt

        // 1) innere Lücke: linear über die Distanz
        var a = Line(10, N, N, N, 50);
        int na = GeoElevation.FillGaps(a, dem);
        Check(na == 3, "internal gap: expected 3 filled, got " + na);
        Check(Near(a[1].Ele, 20, 1e-3) && Near(a[2].Ele, 30, 1e-3) && Near(a[3].Ele, 40, 1e-3), $"linear internal gap: {a[1].Ele} {a[2].Ele} {a[3].Ele}");
        Check(a[0].Ele == 10 && a[4].Ele == 50, "known endpoints unchanged");
        Check(demCalls == 0, "internal gap without DEM lookup");

        // ungleiche Abstände: Interpolation nach Distanz, nicht nach Index
        var u = new List<GeoPoint> { new GeoPoint(-34.0, 18.35, 0), new GeoPoint(-34.003, 18.35, N), new GeoPoint(-34.004, 18.35, 40) };
        GeoElevation.FillGaps(u, null);
        Check(Near(u[1].Ele, 30, 1e-3), "Interpolation by distance: " + u[1].Ele);

        // 2) Anfangs-/Endlücke aus dem DEM-Sampler
        demCalls = 0;
        var b = Line(N, N, 200, 210, N);
        int nb = GeoElevation.FillGaps(b, dem);
        Check(nb == 3, "edges: expected 3 filled, got " + nb);
        Check(Near(b[0].Ele, 1000, 1e-3) && Near(b[1].Ele, 1100, 1e-3) && Near(b[4].Ele, 1400, 1e-3), $"edges from DEM: {b[0].Ele} {b[1].Ele} {b[4].Ele}");
        Check(b[2].Ele == 200 && b[3].Ele == 210, "known values unchanged");
        Check(demCalls == 3, "DEM only for edge points: " + demCalls);

        // Ränder ohne DEM: nächste bekannte Höhe
        var c = Line(N, 200, N, 210, N);
        GeoElevation.FillGaps(c, null);
        Check(c[0].Ele == 200 && c[4].Ele == 210 && Near(c[2].Ele, 205, 1e-3), $"edges without DEM: {c[0].Ele} {c[2].Ele} {c[4].Ele}");

        // DEM liefert NaN -> nächste bekannte Höhe
        var d = Line(N, 300);
        GeoElevation.FillGaps(d, (lat, lon) => double.NaN);
        Check(d[0].Ele == 300, "DEM NaN -> nearest known: " + d[0].Ele);

        // 3) Strecke ganz ohne Höhe
        var e = Line(N, N, N);
        int ne = GeoElevation.FillGaps(e, dem);
        Check(ne == 3 && Near(e[0].Ele, 1000, 1e-3) && Near(e[2].Ele, 1200, 1e-3), $"missing elevations from DEM: {ne} {e[0].Ele} {e[2].Ele}");
        var f = Line(N, N);
        GeoElevation.FillGaps(f, null);
        Check(f[0].Ele == 0 && f[1].Ele == 0, "no elevation and no DEM: 0 m");
        Check(GeoElevation.CountMissing(e) == 0 && GeoElevation.CountMissing(Line(N, 1, N)) == 2, "CountMissing");

        // 4) vollständige Höhe: bitgleich, keine DEM-Abfrage
        demCalls = 0;
        var full = Line(12.3456789, -3.5, 1e-9, 2876.25, 0);
        var copy = new List<GeoPoint>(full);
        int nf = GeoElevation.FillGaps(full, dem);
        bool same = nf == 0 && demCalls == 0;
        for (int i = 0; i < full.Count; i++)
            same &= BitConverter.DoubleToInt64Bits(full[i].Ele) == BitConverter.DoubleToInt64Bits(copy[i].Ele) && full[i].Lat == copy[i].Lat && full[i].Lon == copy[i].Lon;
        Check(same, "complete elevations bit-identical");

        // Randfälle
        Check(GeoElevation.FillGaps(null, dem) == 0 && GeoElevation.FillGaps(new List<GeoPoint>(), dem) == 0, "null/empty");
        Check(new GeoPoint(0, 0, double.NaN).HasEle == false && new GeoPoint(0, 0, 0).HasEle, "HasEle");

        Console.WriteLine(failed == 0 ? $"OK {passed}/{passed} elevation gap checks" : $"{failed} of {passed + failed} checks failed");
        return failed == 0 ? 0 : 1;
    }
}
