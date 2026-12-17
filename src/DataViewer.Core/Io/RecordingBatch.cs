using System.Text.Json;
using System.Xml;
using Siemert.DataViewer.Core.Protocol;

namespace Siemert.DataViewer.Core.Io;

public sealed record RecordingFile(string Name, string? LocalPath);
public sealed record OpenedRecording(string Path, RecordingInput Input);
public sealed record RecordingImportFailure(RecordingFile File, string Reason);

/// <summary>Opens selected files independently so one rejected file cannot stop the rest.</summary>
public sealed record RecordingBatch(IReadOnlyList<OpenedRecording> Opened,
    IReadOnlyList<RecordingImportFailure> Failures)
{
    public static async Task<RecordingBatch> OpenAsync(IEnumerable<RecordingFile> files)
    {
        var opened = new List<OpenedRecording>();
        var failures = new List<RecordingImportFailure>();
        foreach (RecordingFile file in files)
        {
            if (file.LocalPath is not { } path)
            {
                failures.Add(new(file, "Bitte zuerst eine lokale Kopie speichern."));
                continue;
            }

            try
            {
                RecordingInput input = await RecordingInput.OpenAsync(path).ConfigureAwait(false);
                if (input.HasContent)
                {
                    opened.Add(new(path, input));
                }
                else
                {
                    string? detail = input.Data.Messages.FirstOrDefault(m => m.Severity != DecodeSeverity.Info)?.Text;
                    failures.Add(new(file, detail is null ? "Keine auswertbaren Daten." :
                        "Keine auswertbaren Daten. " + detail));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or XmlException)
            {
                failures.Add(new(file, ex.Message));
            }
        }

        return new(opened, failures);
    }
}
