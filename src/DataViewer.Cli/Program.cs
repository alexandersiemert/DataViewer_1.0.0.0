using System.Globalization;
using System.Text;
using System.Text.Json;
using Siemert.DataViewer.Core.Analysis;
using Siemert.DataViewer.Core.Device;
using Siemert.DataViewer.Core.Io;
using Siemert.DataViewer.Core.Protocol;
using Siemert.DataViewer.Core.Units;

if (args.Length == 0 || args is ["--help"] or ["-h"])
{
    Usage(Console.Out);
    return 0;
}

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancellation.Cancel();
};
CancellationToken token = cancellation.Token;

try
{
    switch (args)
    {
        case ["inspect", string input]:
        {
            RecordingInput source = await RecordingInput.OpenAsync(input, token);
            Report(source);
            var result = new
            {
                recordings = source.Data.Recordings.Select((r, i) =>
                {
                    JumpMetrics? metrics = source.Data.HasErrors || source.IntegrityWarning is not null
                        ? null : JumpAnalyzer.Analyze(r, source.Reference);
                    return new
                    {
                        number = i + 1,
                        samples = r.Samples.Count,
                        intervalSeconds = r.SampleIntervalSeconds,
                        complete = r.IsComplete,
                        saturated = r.HasSaturatedSamples,
                        jumpDetected = metrics?.JumpDetected,
                        estimatedCanopyTransitionSeconds = metrics?.DeploymentTimeSeconds,
                        estimatedCanopyAltitudeM = metrics?.DeploymentAltitudeM,
                        altitudeReference = source.Reference.Describe(),
                        openingWindowPeakSeconds = metrics?.OpeningPeakTimeSeconds,
                        openingWindowPeakG = metrics?.MaxOpeningG,
                        openingWindowSaturated = metrics?.OpeningGSaturated,
                        analysisNote = metrics?.Note ?? "Keine Schätzung: Datenintegrität nicht bestätigt."
                    };
                }),
                events = source.Data.Events.Count
            };
            Console.WriteLine(JsonSerializer.Serialize(result));
            return source.HasContent && !source.Data.HasErrors ? 0 : 1;
        }
        case ["export", string input, string index, string output]:
        {
            RecordingInput source = await RecordingInput.OpenAsync(input, token);
            Report(source);
            if (source.Data.HasErrors ||
                !int.TryParse(index, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ||
                number < 1 || number > source.Data.Recordings.Count)
            {
                throw new InvalidDataException("Keine gültige Aufnahme für diesen Export ausgewählt.");
            }

            string csv = CsvExporter.Build(source.Data.Recordings[number - 1], source.Device,
                source.Reference, UnitSystem.Metric, CsvFlavor.International, "2.0 Experiment");
            await WriteNewAsync(output, csv, token);
            return 0;
        }
        case ["ports"]:
            // Nur auflisten: Auf macOS/Linux gibt es noch keine automatische USB-Zuordnung.
            foreach (SerialPortCandidate port in LoggerPortScanner.ListPorts())
            {
                Console.WriteLine(port.PortName);
            }

            return 0;
        case ["read", string port, string output]:
        {
            if (!LoggerPortScanner.ListPorts().Any(p => string.Equals(p.PortName, port,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)))
            {
                throw new ArgumentException("Bitte einen vorhandenen Logger-Port aus der Liste „ports“ angeben.");
            }

            if (File.Exists(output))
            {
                throw new IOException("Die Zieldatei existiert bereits.");
            }

            using var connection = new LoggerConnection(port);
            connection.Open();
            ReadoutResult result = await connection.ReadMemoryAsync(LoggerProtocol.CommandReadAll,
                cancellationToken: token);
            await WriteNewAsync(output, result.RawResponse, token);
            Console.Error.WriteLine($"Rohdaten gespeichert: {output}");
            return 0;
        }
        default:
            Usage(Console.Error);
            return 2;
    }
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Abgebrochen.");
    return 130;
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
    LoggerProtocolException or InvalidOperationException or InvalidDataException or JsonException or System.Xml.XmlException)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

static void Report(RecordingInput input)
{
    if (input.IntegrityWarning is not null)
    {
        Console.Error.WriteLine(input.IntegrityWarning);
    }

    foreach (DecodeMessage message in input.Data.Messages)
    {
        Console.Error.WriteLine(message);
    }
}

// Erst vollständig in eine temporäre Datei schreiben. Ein vorhandenes Ziel bleibt unberührt.
static async Task WriteNewAsync(string path, string content, CancellationToken token)
{
    string target = Path.GetFullPath(path);
    string temp = Path.Combine(Path.GetDirectoryName(target)!, $".dataviewer-{Guid.NewGuid():N}.tmp");
    try
    {
        await File.WriteAllTextAsync(temp, content, new UTF8Encoding(false), token);
        token.ThrowIfCancellationRequested();
        File.Move(temp, target, overwrite: false);
    }
    finally
    {
        File.Delete(temp);
    }
}

static void Usage(TextWriter writer)
{
    writer.WriteLine("""
        DataViewer Experiment
          inspect DATEI                   Aufnahmeübersicht als JSON
          export DATEI NUMMER ZIEL.csv    Einzelaufnahme als CSV, Nummer beginnt bei 1
          ports                          Serielle Anschlüsse auflisten, ohne sie zu öffnen
          read LOGGER-PORT ZIEL.lgd      Daten vom ausdrücklich gewählten Logger sichern
        """);
}
