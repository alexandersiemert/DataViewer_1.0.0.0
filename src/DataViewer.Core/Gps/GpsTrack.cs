namespace Siemert.DataViewer.Core.Gps;

/// <summary>A GPS fix from an external track. Missing time/elevation stay unknown.</summary>
public readonly record struct GpsFix
{
    public GpsFix(double latitude, double longitude, double? elevationMeters = null,
        DateTimeOffset? time = null)
    {
        if (!double.IsFinite(latitude) || latitude is < -90 or > 90)
            throw new ArgumentOutOfRangeException(nameof(latitude));
        if (!double.IsFinite(longitude) || longitude is < -180 or > 180)
            throw new ArgumentOutOfRangeException(nameof(longitude));
        if (elevationMeters is double altitude && (!double.IsFinite(altitude) || Math.Abs(altitude) > 100_000))
            throw new ArgumentOutOfRangeException(nameof(elevationMeters));

        Latitude = latitude;
        Longitude = longitude;
        ElevationMeters = elevationMeters;
        Time = time;
    }

    public double Latitude { get; }
    public double Longitude { get; }
    public double? ElevationMeters { get; }
    public DateTimeOffset? Time { get; }
}

/// <summary>Segments are separate paths; there is no inferred line across a recording gap.</summary>
public sealed class GpsTrack
{
    public GpsTrack(IEnumerable<IEnumerable<GpsFix>> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);
        Segments = Array.AsReadOnly(segments.Select(segment =>
            (IReadOnlyList<GpsFix>)Array.AsReadOnly(segment.ToArray()))
            .Where(segment => segment.Count > 0).ToArray());
        if (Segments.Count == 0)
            throw new ArgumentException("Der GPS-Track enthält keine Punkte.", nameof(segments));
    }

    public IReadOnlyList<IReadOnlyList<GpsFix>> Segments { get; }
    public int PointCount => Segments.Sum(segment => segment.Count);
    public bool HasElevation => Segments.Any(segment => segment.Any(fix => fix.ElevationMeters.HasValue));
}

/// <summary>Local east/north coordinates and optional relative elevation, in meters.</summary>
public readonly record struct LocalGpsPoint(double East, double North, double? Up);

/// <summary>Local tangent projection for short routes, not a navigation map.</summary>
public static class GpsProjection
{
    private const double EarthRadiusM = 6371008.8;
    private static double Radians(double degrees) => degrees * Math.PI / 180;

    public static IReadOnlyList<IReadOnlyList<LocalGpsPoint>> Project(GpsTrack track)
    {
        ArgumentNullException.ThrowIfNull(track);
        GpsFix origin = track.Segments[0][0];
        double lat0 = Radians(origin.Latitude);
        double lon0 = Radians(origin.Longitude);
        double? elevation0 = track.Segments.SelectMany(s => s)
            .Select(fix => fix.ElevationMeters).FirstOrDefault(height => height.HasValue);
        LocalGpsPoint ProjectFix(GpsFix fix)
        {
            double lat = Radians(fix.Latitude);
            double deltaLon = Radians(fix.Longitude) - lon0;
            // Cartesian surface coordinates projected on the tangent basis. Handles crossing 180°.
            double east = EarthRadiusM * Math.Cos(lat) * Math.Sin(deltaLon);
            double north = EarthRadiusM * (Math.Cos(lat0) * Math.Sin(lat)
                - Math.Sin(lat0) * Math.Cos(lat) * Math.Cos(deltaLon));
            return new(east, north, fix.ElevationMeters - elevation0);
        }

        return Array.AsReadOnly(track.Segments.Select(segment =>
            (IReadOnlyList<LocalGpsPoint>)Array.AsReadOnly(segment.Select(ProjectFix).ToArray())).ToArray());
    }
}
