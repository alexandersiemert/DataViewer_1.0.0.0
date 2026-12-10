using System.IO;
using Microsoft.Win32;
using Siemert.DataViewer.Core.Analysis;
using Siemert.DataViewer.Core.Io;
using Siemert.DataViewer.Core.Model;
using Siemert.DataViewer.Core.Protocol;
using Siemert.DataViewer.Core.Units;

namespace Siemert.DataViewer.App.Services;

internal sealed record SavedRecordingData(
    DeviceInfo? Device, DecodeResult Data, AltitudeReference Reference, string? SourcePath);

/// <summary>WPF file dialogs and I/O; no viewer state or notifications are owned here.</summary>
internal static class WpfRecordingFiles
{
    private const string SavedFilter = "SIEMERT-Aufzeichnung (*.sdvlog)|*.sdvlog";

    public static (SdvDocument Document, string Path)? Open()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Aufzeichnung öffnen",
            Filter = SavedFilter + "|Alle Dateien (*.*)|*.*"
        };
        return dialog.ShowDialog() == true ? (SdvLogFile.Load(dialog.FileName), dialog.FileName) : null;
    }

    public static (RecordingInput Input, string Path)? ImportRaw()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Rohdaten einlesen",
            Filter = "Rohdaten (*.lgd;*.txt)|*.lgd;*.txt|Alle Dateien (*.*)|*.*"
        };
        return dialog.ShowDialog() == true
            ? (RecordingInput.DecodeRaw(File.ReadAllText(dialog.FileName)), dialog.FileName)
            : null;
    }

    public static string? Save(SavedRecordingData source, Recording? selected, string? folder)
    {
        string? path = ChooseSavePath("Aufzeichnung speichern", source.Device, selected, folder);
        if (path is not null)
        {
            SdvLogFile.Save(path, source.Device, source.Data, source.Reference, AppInfo.Version);
        }

        return path;
    }

    public static string? SaveSelected(SavedRecordingData source, Recording recording, string? folder)
    {
        string? path = ChooseSavePath("Nur diese Aufnahme speichern", source.Device, recording, folder);
        if (path is null)
        {
            return null;
        }

        string origin = source.SourcePath is not null
            ? Path.GetFileName(source.SourcePath)
            : source.Device?.Source ?? "Auslesevorgang";
        SdvLogFile.SaveRecording(path, source.Device, recording, source.Data, source.Reference, AppInfo.Version,
            origin, "Einzelne Aufnahme " + recording.DisplayName + " aus " + origin + ". " +
            "Enthalten ist der unveränderte Rohausschnitt dieser Aufnahme sowie Gerätekopf " +
            "und Betriebsereignisse des Auszugs.");
        return path;
    }

    public static (string Path, CsvFlavor Flavor)? ExportCsv(SavedRecordingData source,
        Recording recording, UnitSystem units, CsvFlavor preferred, string? folder)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Als CSV exportieren",
            Filter = "CSV, international (*.csv)|*.csv|CSV für deutsches Excel (*.csv)|*.csv",
            FilterIndex = preferred == CsvFlavor.International ? 1 : 2,
            FileName = BuildFileName(".csv", source.Device, recording),
            InitialDirectory = folder ?? string.Empty
        };
        if (dialog.ShowDialog() != true)
        {
            return null;
        }

        CsvFlavor flavor = dialog.FilterIndex == 2 ? CsvFlavor.GermanExcel : CsvFlavor.International;
        CsvExporter.Save(dialog.FileName, recording, source.Device, source.Reference, units, flavor, AppInfo.Version);
        return (dialog.FileName, flavor);
    }

    private static string? ChooseSavePath(string title, DeviceInfo? device, Recording? recording, string? folder)
    {
        var dialog = new SaveFileDialog
        {
            Title = title,
            Filter = SavedFilter,
            FileName = BuildFileName(SdvLogFile.Extension, device, recording),
            InitialDirectory = folder ?? string.Empty
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    private static string BuildFileName(string extension, DeviceInfo? info, Recording? recording)
    {
        string device = info is not null ? $"{info.Model}_{info.SerialNumber}" : "Aufzeichnung";
        string when = recording?.StartTime?.ToString("yyyyMMdd_HHmmss")
                      ?? DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string name = $"{device}_{when}{extension}";
        foreach (char c in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(c, '_');
        }

        return name;
    }
}
