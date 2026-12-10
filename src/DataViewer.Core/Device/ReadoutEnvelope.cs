using System.Globalization;
using System.Text;
using Siemert.DataViewer.Core.Model;
using Siemert.DataViewer.Core.Protocol;

namespace Siemert.DataViewer.Core.Device;

/// <summary>Ergebnis eines Auslesevorgangs, vor jeder Auswertung.</summary>
public sealed class ReadoutResult
{
    /// <summary>Die vollstaendige Antwort des Geraets, unveraendert.</summary>
    public required string RawResponse { get; init; }

    /// <summary>Nur die Nutzdaten (ohne Echo, Adressen und Geraetekopf).</summary>
    public required string Payload { get; init; }

    /// <summary>Der Geraetekopf, sofern die Antwort einen enthielt.</summary>
    public DeviceInfo? DeviceInfo { get; init; }

    public int? StartAddress { get; init; }

    public int? EndAddress { get; init; }

    public TimeSpan Duration { get; init; }
}

internal static class ReadoutEnvelope
{
    internal static ReadoutResult Parse(string response, string portName, TimeSpan duration)
    {
        string[] lines = response.Split(["\r\n"], StringSplitOptions.None);

        int? start = null;
        int? end = null;
        DeviceInfo? info = null;
        int payloadLine = 0;

        if (lines.Length > 0 && TryParseAddress(lines[0], out int s))
        {
            start = s;
            payloadLine = 1;
        }

        if (lines.Length > payloadLine && TryParseAddress(lines[payloadLine], out int e))
        {
            end = e;
            payloadLine++;
        }

        // Der naechste Block ist der Geraetekopf - der wurde frueher einfach weggeworfen,
        // obwohl er Modell, Seriennummer und Produktionsdatum enthaelt.
        if (lines.Length > payloadLine &&
            lines[payloadLine].Length == LoggerProtocol.HeaderHexLength &&
            !lines[payloadLine].Contains(LoggerProtocol.MarkerRecordingStart, StringComparison.Ordinal))
        {
            if (HeaderParser.TryParse(lines[payloadLine], out DeviceInfo? parsed, out _))
            {
                info = parsed;
                info!.Source = portName;
            }

            payloadLine++;
        }

        var payload = new StringBuilder();
        for (int i = payloadLine; i < lines.Length; i++)
        {
            payload.Append(lines[i]);
        }

        return new ReadoutResult
        {
            RawResponse = response,
            Payload = payload.ToString(),
            DeviceInfo = info,
            StartAddress = start,
            EndAddress = end,
            Duration = duration
        };
    }

    internal static bool TryParseAddress(string line, out int address)
    {
        address = 0;
        string t = line.Trim();
        if (t.Length >= 5 && char.IsLetter(t[0]))
        {
            t = t[1..];
        }

        return t.Length >= 4 &&
               int.TryParse(t.AsSpan(0, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address);
    }

}
