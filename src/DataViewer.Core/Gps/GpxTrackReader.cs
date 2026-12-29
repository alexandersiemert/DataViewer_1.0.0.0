using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Siemert.DataViewer.Core.Gps;

/// <summary>Reads GPX 1.0/1.1 track segments, not routes, waypoints or vendor-specific extensions.</summary>
public static class GpxTrackReader
{
    public const int MaxPoints = 200_000;
    private const int MaxCharacters = 24_000_000;

    public static async Task<GpsTrack> ReadAsync(Stream source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        var settings = new XmlReaderSettings
        {
            Async = true,
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaxCharacters,
            CloseInput = false
        };
        try
        {
            using XmlReader reader = XmlReader.Create(source, settings);
            XDocument document = await XDocument.LoadAsync(reader, LoadOptions.SetLineInfo, cancellationToken)
                .ConfigureAwait(false);
            return Parse(document, cancellationToken);
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException("GPX-Datei ist ungültig oder zu groß.", ex);
        }
    }

    private static GpsTrack Parse(XDocument document, CancellationToken cancellationToken)
    {
        XElement root = document.Root ?? throw new InvalidDataException("GPX-Datei ist leer.");
        XNamespace ns = root.Name.Namespace;
        if (root.Name.LocalName != "gpx" ||
            (ns.NamespaceName != "http://www.topografix.com/GPX/1/1" &&
             ns.NamespaceName != "http://www.topografix.com/GPX/1/0"))
            throw new InvalidDataException("Nur GPX 1.0 und 1.1 werden unterstützt.");

        var segments = new List<List<GpsFix>>();
        int count = 0;
        foreach (XElement segment in root.Elements(ns + "trk").Elements(ns + "trkseg"))
        {
            var fixes = new List<GpsFix>();
            foreach (XElement point in segment.Elements(ns + "trkpt"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (++count > MaxPoints)
                    throw new InvalidDataException($"GPX enthält mehr als {MaxPoints} Trackpunkte.");
                double latitude = Number((string?)point.Attribute("lat"), "Breitengrad", point);
                double longitude = Number((string?)point.Attribute("lon"), "Längengrad", point);
                XElement? ele = OptionalElement(point, ns + "ele");
                XElement? time = OptionalElement(point, ns + "time");
                double? altitude = ele is null ? null : Number(ele.Value, "Höhe", point);
                DateTimeOffset? timestamp = time is null ? null : ParseTime(time);
                try
                {
                    fixes.Add(new(latitude, longitude, altitude, timestamp));
                }
                catch (ArgumentOutOfRangeException ex)
                {
                    throw Error(point, "GPS-Koordinate außerhalb des gültigen Bereichs.", ex);
                }
            }
            if (fixes.Count > 0) segments.Add(fixes);
        }

        if (segments.Count == 0)
            throw new InvalidDataException("GPX-Datei enthält keine aufgezeichneten Trackpunkte.");
        return new(segments);
    }

    private static XElement? OptionalElement(XElement point, XName name)
    {
        XElement[] elements = point.Elements(name).Take(2).ToArray();
        if (elements.Length > 1)
            throw Error(point, $"Mehrere Werte für {name.LocalName}.");
        return elements.FirstOrDefault();
    }

    private static double Number(string? value, string label, XElement point)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double result) ||
            !double.IsFinite(result))
            throw Error(point, $"Ungültiger Wert für {label}.");
        return result;
    }

    private static DateTimeOffset ParseTime(XElement element)
    {
        string value = element.Value.Trim();
        // An absent time zone must not become the viewing computer's local time zone.
        bool explicitZone = value.EndsWith("Z", StringComparison.Ordinal) ||
            (value.Length >= 6 && (value[^6] is '+' or '-') && value[^3] == ':');
        if (!explicitZone)
            throw Error(element, "GPX-Zeitstempel benötigt eine explizite Zeitzone.");
        try
        {
            return XmlConvert.ToDateTimeOffset(value);
        }
        catch (FormatException ex)
        {
            throw Error(element, "Ungültiger GPX-Zeitstempel.", ex);
        }
        catch (ArgumentException ex)
        {
            throw Error(element, "Ungültiger GPX-Zeitstempel.", ex);
        }
    }

    private static InvalidDataException Error(XElement element, string message, Exception? inner = null)
    {
        int line = ((IXmlLineInfo)element).LineNumber;
        return new($"{message} (Zeile {line})", inner);
    }
}
