using System.Text;
using Siemert.DataViewer.Core.Gps;

const string header = "<gpx xmlns='http://www.topografix.com/GPX/1/1' version='1.1'><trk>";
const string footer = "</trk></gpx>";
GpsTrack track = await Read(header + """
    <trkseg>
      <trkpt lat="52.1" lon="179.999"><ele>100</ele><time>2026-12-01T10:00:00Z</time></trkpt>
      <trkpt lat="52.1" lon="-179.999"><ele>120</ele><time>2026-12-01T11:00:01+01:00</time></trkpt>
    </trkseg>
    <trkseg><trkpt lat="52.101" lon="179.999" /></trkseg>
    """ + footer);
Check(track.Segments.Count == 2 && track.PointCount == 3, "Preserve segment boundaries.");
Check(track.Segments[1][0].Time is null && track.Segments[1][0].ElevationMeters is null,
    "Never fabricate time or elevation.");
Check(track.Segments[0][1].Time - track.Segments[0][0].Time == TimeSpan.FromSeconds(1),
    "Respect explicit timezone offsets.");
var route = GpsProjection.Project(track);
Check(Math.Abs(route[0][1].East) < 150 && Math.Abs(route[0][1].East) > 100,
    "Antimeridian crossing remains a short route.");
Check(route[0][1].Up == 20 && route[1][0].Up is null, "Keep measured relative heights and missing values.");

await Reject(header + "<trkseg><trkpt lat='91' lon='0' /></trkseg>" + footer);
await Reject(header + "<trkseg><trkpt lat='0' lon='-181' /></trkseg>" + footer);
await Reject(header + "<trkseg><trkpt lat='NaN' lon='0' /></trkseg>" + footer);
await Reject(header + "<trkseg><trkpt lat='0' lon='0'><ele>Infinity</ele></trkpt></trkseg>" + footer);
await Reject(header + "<trkseg><trkpt lat='0' lon='0'><time>2026-12-01T10:00:00</time></trkpt></trkseg>" + footer);
await Reject(header + "<trkseg><trkpt lat='0' lon='0'><ele>1</ele><ele>2</ele></trkpt></trkseg>" + footer);
await Reject(header + footer);
await Reject("<!DOCTYPE gpx [<!ENTITY x SYSTEM 'file:///etc/passwd'>]>" + header + "&x;" + footer);
Console.WriteLine("GPX import, geographic projection and validation checks passed.");

static async Task<GpsTrack> Read(string xml)
{
    using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
    return await GpxTrackReader.ReadAsync(stream);
}

static async Task Reject(string xml)
{
    try
    {
        await Read(xml);
        throw new InvalidOperationException("Expected invalid GPX to be rejected.");
    }
    catch (InvalidDataException) { }
}

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
