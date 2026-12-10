using Siemert.DataViewer.Core.Analysis;
using Siemert.DataViewer.Core.Io;
using Siemert.DataViewer.Core.Protocol;

namespace Siemert.DataViewer.Core.Device;

public sealed record ArchivedReadout(RecordingInput Input, string ArchivePath);

/// <summary>Reads an explicitly selected logger and preserves the raw readout before decoding.</summary>
public static class UsbRecordingReader
{
    public static async Task<ArchivedReadout> ReadAsync(string portName, string archiveDirectory,
        IProgress<ReadProgress>? progress = null, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(archiveDirectory);
        using var connection = new LoggerConnection(portName);
        ReadoutResult result = await connection.ReadMemoryAsync(
            LoggerProtocol.CommandReadAll, progress, token).ConfigureAwait(false);
        // From here the transfer is complete. Cancellation must not discard the only copy.
        return await ArchiveAndDecodeAsync(result, archiveDirectory).ConfigureAwait(false);
    }

    internal static async Task<ArchivedReadout> ArchiveAndDecodeAsync(
        ReadoutResult result, string archiveDirectory)
    {
        string baseName = $"logger-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}";
        string path = Path.Combine(archiveDirectory, baseName + ".lgd");
        string temp = Path.Combine(archiveDirectory, baseName + ".tmp");
        try
        {
            await File.WriteAllTextAsync(temp, result.RawResponse).ConfigureAwait(false);
            File.Move(temp, path, overwrite: false);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }

        try
        {
            DecodeResult data = PayloadDecoder.Decode(result.Payload);
            return new(new(data, result.DeviceInfo ?? data.Device, AltitudeReference.Standard, null), path);
        }
        catch (Exception ex)
        {
            throw new InvalidDataException($"Auswertung fehlgeschlagen. Rohdaten gesichert: {path}", ex);
        }
    }
}
