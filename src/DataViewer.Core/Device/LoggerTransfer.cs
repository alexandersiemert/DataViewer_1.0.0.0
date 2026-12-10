using System.Diagnostics;
using System.Text;

namespace Siemert.DataViewer.Core.Device;

public sealed record ReadProgress(
    string Phase,
    long CharsReceived,
    long? EstimatedTotal,
    TimeSpan Elapsed,
    TimeSpan? EstimatedRemaining)
{
    /// <summary>
    /// Fortschritt 0..1, oder null solange keine Schaetzung moeglich ist. Der Wert wird bei 0,99
    /// gedeckelt, weil die vom Geraet angekuendigte Laenge nur eine Untergrenze ist.
    /// </summary>
    public double? Fraction => EstimatedTotal is > 0
        ? Math.Min(0.99, (double)CharsReceived / EstimatedTotal.Value)
        : null;
}

/// <summary>Receives one memory transfer and drains the connection on cancellation.</summary>
internal sealed class LoggerTransfer(ILoggerTransport port, Func<string[]> getErrors)
{
    internal static readonly TimeSpan QuietPeriod = TimeSpan.FromMilliseconds(2000);
    internal static readonly TimeSpan FirstByteTimeout = TimeSpan.FromSeconds(5);
    private const int PollIntervalMs = 20;

    internal async Task<string> ReadAsync(
        string command,
        IProgress<ReadProgress>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        port.DiscardBuffers();

        cancellationToken.ThrowIfCancellationRequested();
        port.Write(command);

        return await ReceiveWithDrainAsync(
            () => ReceivePayloadAsync(progress, cancellationToken),
            () => DrainAsync(progress), cancellationToken).ConfigureAwait(false);
    }

    // Der Logger sendet nach einem Abbruch weiter. Sowohl die Prüfung in der Schleife als auch
    // ein Abbruch des Wartens zwischen zwei Leseversuchen müssen denselben Aufräumpfad nehmen.
    internal static async Task<T> ReceiveWithDrainAsync<T>(
        Func<Task<T>> receive, Func<Task> drain, CancellationToken cancellationToken)
    {
        try
        {
            return await receive().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            try
            {
                await drain().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException)
            {
                // Ein inzwischen entfernter Anschluss kann nicht mehr geleert werden.
            }

            throw;
        }
    }

    private async Task<string> ReceivePayloadAsync(
        IProgress<ReadProgress>? progress, CancellationToken cancellationToken)
    {
        var buffer = new StringBuilder(1 << 16);
        var sw = Stopwatch.StartNew();

        TimeSpan lastData = sw.Elapsed;
        long? estimatedTotal = null;
        bool headerSeen = false;
        string phase = "Verbindung wird aufgebaut";

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string chunk;
            try
            {
                chunk = port.ReadExisting();
            }
            catch (InvalidOperationException ex)
            {
                throw new LoggerProtocolException(
                    $"Die Verbindung zu {port.Name} wurde während der Übertragung unterbrochen.", ex);
            }

            if (chunk.Length > 0)
            {
                buffer.Append(chunk);
                lastData = sw.Elapsed;
                phase = "Daten werden gelesen";

                if (!headerSeen && estimatedTotal is null)
                {
                    estimatedTotal = TryEstimateTotal(buffer, out headerSeen);
                }

                progress?.Report(BuildProgress(phase, buffer.Length, estimatedTotal, sw.Elapsed));
            }
            else
            {
                TimeSpan quiet = sw.Elapsed - lastData;

                if (buffer.Length == 0)
                {
                    if (sw.Elapsed > FirstByteTimeout)
                    {
                        throw new LoggerTimeoutException(
                            $"Das Gerät an {port.Name} antwortet nicht. Bitte Verbindung und Einschaltzustand prüfen.");
                    }
                }
                else if (quiet >= QuietPeriod)
                {
                    break;
                }
            }

            await Task.Delay(PollIntervalMs, cancellationToken).ConfigureAwait(false);
        }

        sw.Stop();
        progress?.Report(new ReadProgress("Fertig", buffer.Length, buffer.Length, sw.Elapsed, TimeSpan.Zero));

        string[] errors = getErrors();
        if (errors.Length > 0)
        {
            throw new LoggerProtocolException(
                "Auf der seriellen Schnittstelle sind Übertragungsfehler aufgetreten (" +
                string.Join(", ", errors.Distinct()) +
                "). Die Daten sind möglicherweise unvollständig.");
        }

        return buffer.ToString();
    }

    /// <summary>
    /// Höchstdauer, die nach einem Abbruch auf das Leerlaufen der Leitung gewartet wird.
    /// </summary>
    /// <remarks>
    /// Großzügig bemessen, weil das Gerät einen einmal begonnenen Speicherauszug vollständig
    /// sendet. Ein vorzeitiges Schließen des Anschlusses würde den Logger für die nächsten
    /// Sekunden scheinbar tot wirken lassen: Er sendet dann noch Daten, während die Anwendung
    /// bereits auf eine Antwort wartet.
    /// </remarks>
    internal static readonly TimeSpan DrainLimit = TimeSpan.FromSeconds(90);

    /// <summary>Liest verbleibende Daten weg und verwirft sie, bis die Leitung ruhig ist.</summary>
    private async Task DrainAsync(IProgress<ReadProgress>? progress)
    {
        if (!port.IsOpen)
        {
            return;
        }

        var sw = Stopwatch.StartNew();
        TimeSpan lastData = sw.Elapsed;
        long discarded = 0;

        while (sw.Elapsed < DrainLimit)
        {
            string chunk;
            try
            {
                chunk = port.ReadExisting();
            }
            catch (InvalidOperationException)
            {
                return;
            }

            if (chunk.Length > 0)
            {
                discarded += chunk.Length;
                lastData = sw.Elapsed;
                progress?.Report(new ReadProgress(
                    "Abbruch, das Gerät sendet den Rest noch zu Ende",
                    discarded, null, sw.Elapsed, null));
            }
            else if (sw.Elapsed - lastData >= QuietPeriod)
            {
                return;
            }

            await Task.Delay(PollIntervalMs).ConfigureAwait(false);
        }
    }

    private static ReadProgress BuildProgress(string phase, long received, long? total, TimeSpan elapsed)
    {
        TimeSpan? remaining = null;
        if (total is > 0 && received > 0 && elapsed > TimeSpan.Zero)
        {
            double rate = received / elapsed.TotalSeconds;
            if (rate > 0)
            {
                double left = Math.Max(0, total.Value - received) / rate;
                remaining = TimeSpan.FromSeconds(left);
            }
        }

        return new ReadProgress(phase, received, total, elapsed, remaining);
    }

    /// <summary>
    /// Schaetzt die Gesamtmenge aus den ersten beiden Zeilen. Nur fuer die Anzeige - das Ende der
    /// Uebertragung wird daraus ausdruecklich nicht abgeleitet.
    /// </summary>
    private static long? TryEstimateTotal(StringBuilder buffer, out bool headerSeen)
    {
        headerSeen = false;
        string s = buffer.ToString();

        int first = s.IndexOf("\r\n", StringComparison.Ordinal);
        if (first < 0)
        {
            return null;
        }

        int second = s.IndexOf("\r\n", first + 2, StringComparison.Ordinal);
        if (second < 0)
        {
            return null;
        }

        headerSeen = true;

        if (!ReadoutEnvelope.TryParseAddress(s[..first], out int start) ||
            !ReadoutEnvelope.TryParseAddress(s[(first + 2)..second], out int end))
        {
            return null;
        }

        long blocks = start <= end ? end - start + 1L : end + 1L;
        return (blocks * 128L * 2L) + second + 2L;
    }

}
