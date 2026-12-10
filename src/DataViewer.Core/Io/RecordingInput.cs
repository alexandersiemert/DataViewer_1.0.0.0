using Siemert.DataViewer.Core.Analysis;
using Siemert.DataViewer.Core.Device;
using Siemert.DataViewer.Core.Model;
using Siemert.DataViewer.Core.Protocol;

namespace Siemert.DataViewer.Core.Io;

/// <summary>Gemeinsamer Datei-Einstieg für Desktop und Kommandozeile.</summary>
public sealed record RecordingInput(DecodeResult Data, DeviceInfo? Device,
    AltitudeReference Reference, string? IntegrityWarning)
{
    public bool HasContent => Data.Recordings.Count > 0 || Data.Events.Count > 0;

    public static RecordingInput OpenSaved(string path)
    {
        SdvDocument saved = SdvLogFile.Load(path);
        return new(saved.Data, saved.Device, saved.Reference, saved.IntegrityMessage);
    }

    public static RecordingInput DecodeRaw(string text)
    {
        DecodeResult data = LiveLog.IsLiveLog(text) ? LiveLog.Parse(text) : PayloadDecoder.Decode(text);
        return new(data, data.Device, AltitudeReference.Standard, null);
    }

    public static async Task<RecordingInput> OpenAsync(string path, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (string.Equals(Path.GetExtension(path), SdvLogFile.Extension, StringComparison.OrdinalIgnoreCase))
        {
            return OpenSaved(path);
        }

        string content = await File.ReadAllTextAsync(path, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return DecodeRaw(content);
    }
}
