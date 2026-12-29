using System;
using System.IO;
using System.Text;
using StoryCycling.WorldGen;

static class GpxImportChecks
{
    static int checks;
    static void Check(bool success, string label)
    {
        if (!success) throw new Exception(label);
        checks++;
    }

    static GpxImport Parse(string xml, double km = 150)
    {
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml)))
            return GpxImport.Parse(stream, "Synthetisch", km);
    }

    static string Wrap(string children, string ns = "http://www.topografix.com/GPX/1/1")
        => "<gpx xmlns='" + ns + "'>" + children + "</gpx>";

    static string Route(string a, string b, string ele = "") =>
        "<rte><rtept lat='0' lon='" + a + "'>" + ele + "</rtept><rtept lat='0' lon='" + b + "'/></rte>";

    static void Reject(string xml, string message, double km = 150)
    {
        try { Parse(xml, km); }
        catch (InvalidDataException e) { Check(e.Message.Contains(message), e.Message); return; }
        throw new Exception("Invalid GPX accepted: " + message);
    }

    static void Main()
    {
        string track = "<trk><name>Teststrecke</name><trkseg><trkpt lat='0' lon='0'><ele>0</ele></trkpt>" +
            "<trkpt lat='0' lon='.01'><ele>12</ele></trkpt></trkseg><trkseg>" +
            "<trkpt lat='50' lon='12'><ele>800</ele></trkpt><trkpt lat='50' lon='12.01'><ele>805</ele></trkpt></trkseg></trk>";
        var parsed = Parse(Wrap(track));
        Check(parsed.Name == "Teststrecke", "track name");
        Check(parsed.Segments.Count == 2, "segment boundaries");
        Check(parsed.DistanceMeters > 1800 && parsed.DistanceMeters < 1850, "no segment jump");
        Check(parsed.AscentMeters == 17, "ascent omits discontinuities");
        Check(parsed.Segments[0][0].Elevation == 0, "explicit zero distinct from unknown");
        parsed = Parse(Wrap(Route("179.99", "-179.99"), "http://www.topografix.com/GPX/1/0"));
        Check(parsed.DistanceMeters > 2200 && parsed.DistanceMeters < 2250, "antimeridian");
        Check(parsed.Name == "Synthetisch" && parsed.AscentMeters == null && parsed.Segments[0][1].Elevation == null, "unknown elevation");
        Reject("<!DOCTYPE gpx [<!ENTITY x 'test'>]><gpx>&x;</gpx>", "XML");
        Reject("<unrelated>" + Route("0", ".01") + "</unrelated>", "GPX");
        Reject(Wrap("<wpt lat='1' lon='2'/>"), "route");
        Reject(Wrap(Route("0", "181")), "coordinates");
        Reject(Wrap(Route("NaN", "1")), "coordinates");
        Reject(Wrap("<rte><rtept lon='0'/><rtept lat='0' lon='.01'/></rte>"), "coordinates");
        Reject(Wrap(Route("0", ".01", "<ele>Infinity</ele>")), "elevation");
        Reject(Wrap(Route("0", "2")), "150");
        Reject(Wrap(Route("0", ".01")), "1 km", 1);
        Reject(Wrap(Route("0", "0")), "route");
        Reject(Wrap("<extensions>" + Route("0", ".01") + "</extensions>"), "route");
        Reject(Wrap(Route("0", ".01")) + "<garbage", "XML");
        Reject(new string(' ', GpxImport.MaxFileBytes + 1), "limit");
        var alpine = Parse(Wrap("<rte><rtept lat='46.123' lon='10.543'><ele>1400</ele></rtept>" +
            "<rtept lat='46.124' lon='10.543'><ele>1412</ele></rtept>" +
            "<rtept lat='46.125' lon='10.543'><ele>1404</ele></rtept></rte>"));
        Check(alpine.AscentMeters == 12 && alpine.DistanceMeters > 222 && alpine.DistanceMeters < 223, "synthetic alpine ascent excludes descent");
        var tropical = Parse(Wrap("<rte><rtept lat='-12.345' lon='132.345'><ele>-4</ele></rtept>" +
            "<rtept lat='-12.345' lon='132.355'><ele>0</ele></rtept>" +
            "<rtept lat='-12.345' lon='132.365'/></rte>"));
        Check(tropical.AscentMeters == null && tropical.Segments[0][0].Elevation == -4, "synthetic tropical height gap is not zero");
        Check(tropical.DistanceMeters > 2170 && tropical.DistanceMeters < 2180, "east-west distance at tropical latitude");
        string temp = Path.Combine(Path.GetTempPath(), "sc-library-" + Guid.NewGuid().ToString("N"));
        try
        {
            var library = new RouteLibrary(temp);
            Check(library.List().Count == 0, "fresh library");
            byte[] xml = Encoding.UTF8.GetBytes(Wrap(Route("0", ".01")));
            Guid id;
            using (var stream = new MemoryStream(xml)) id = library.Save(stream, "Küstenrunde • Süd", 150);
            Check(library.List().Count == 1 && library.List()[0] == id, "publish one item");
            var item = new RouteLibrary(temp).Open(id, 150);
            Check(item.route.Name == "Küstenrunde • Süd" && item.bytes == xml.Length, "reopen exact bytes and name");
            bool rejected = false;
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes("<invalid/>")))
                try { library.Save(stream, "Ungültig", 150); }
                catch (InvalidDataException) { rejected = true; }
            Check(rejected && Directory.GetDirectories(temp).Length == 1, "reject and remove staging directory");
        }
        finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
        Console.WriteLine("GPX: " + checks + "/" + checks);
    }
}
