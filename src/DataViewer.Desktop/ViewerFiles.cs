using Avalonia.Platform.Storage;
using Siemert.DataViewer.Core.Io;
using Siemert.DataViewer.Core.Model;
using Siemert.DataViewer.Core.Units;

namespace Siemert.DataViewer.Desktop;

/// <summary>Native file pickers and file I/O for the portable viewer.</summary>
internal static class ViewerFiles
{
    public static async Task<(RecordingInput Input, string Label)?> OpenAsync(IStorageProvider provider)
    {
        IReadOnlyList<IStorageFile> files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Aufzeichnung öffnen",
            FileTypeFilter = [new FilePickerFileType("Loggerdateien") { Patterns = ["*.lgd", "*.txt", "*.sdvlog"] }]
        });
        if (files.Count == 0)
        {
            return null;
        }

        string path = files[0].TryGetLocalPath()
            ?? throw new IOException("Bitte zuerst eine lokale Kopie der Datei speichern.");
        RecordingInput input = await Task.Run(() => RecordingInput.OpenAsync(path));
        return (input, Path.GetFileName(path));
    }

    public static async Task<string?> ExportAsync(IStorageProvider provider, RecordingInput source,
        Recording recording, int number)
    {
        IStorageFile? file = await provider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Messwerte exportieren",
            SuggestedFileName = $"aufnahme-{number}.csv",
            DefaultExtension = "csv",
            FileTypeChoices = [new FilePickerFileType("CSV") { Patterns = ["*.csv"] }]
        });
        if (file is null)
        {
            return null;
        }

        string csv = await Task.Run(() => CsvExporter.Build(recording, source.Device,
            source.Reference, UnitSystem.Metric, CsvFlavor.International, "2.0 Experiment"));
        await using Stream output = await file.OpenWriteAsync();
        if (output.CanSeek)
        {
            output.SetLength(0);
        }

        await using var writer = new StreamWriter(output);
        await writer.WriteAsync(csv);
        return file.Name;
    }
}
