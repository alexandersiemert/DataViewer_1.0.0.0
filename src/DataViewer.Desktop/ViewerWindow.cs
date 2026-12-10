using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using ScottPlot.Avalonia;
using Siemert.DataViewer.Core.Io;
using Siemert.DataViewer.Core.Model;
using Siemert.DataViewer.Core.Protocol;
using Siemert.DataViewer.Core.Units;

namespace Siemert.DataViewer.Desktop;

internal sealed class ViewerWindow : Window
{
    private readonly Button _open = new() { Content = "Datei öffnen" };
    private readonly Button _export = new() { Content = "CSV exportieren", IsEnabled = false };
    private readonly ComboBox _recordings = new() { MinWidth = 240 };
    private readonly ComboBox _channel = new() { ItemsSource = new[] { "Druck", "Höhe", "Temperatur", "Beschleunigung" }, SelectedIndex = 0 };
    private readonly TextBlock _status = new()
    {
        Text = "Eine Datei öffnen oder USB-Anschlüsse suchen.",
        TextWrapping = Avalonia.Media.TextWrapping.Wrap
    };
    private readonly UsbReadPanel _usb = new();
    private readonly AvaPlot _plot = new();
    private RecordingInput? _input;
    private bool _busy;

    public ViewerWindow()
    {
        Title = "SIEMERT DataViewer – Cross-Platform Experiment";
        Width = 1050;
        Height = 680;
        MinWidth = 640;
        MinHeight = 420;

        var bar = new WrapPanel { Children = { _open, _recordings, _channel, _export } };
        var grid = new Grid { Margin = new Thickness(12), RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto") };
        Grid.SetRow(_usb, 1);
        Grid.SetRow(_plot, 2);
        Grid.SetRow(_status, 3);
        grid.Children.Add(bar);
        grid.Children.Add(_usb);
        grid.Children.Add(_plot);
        grid.Children.Add(_status);
        Content = grid;

        _usb.StatusChanged += message => _status.Text = message;
        _usb.BusyChanged += SetBusy;
        _usb.ReadCompleted += readout => ApplyInput(readout.Input, "Logger", readout.ArchivePath);
        Closing += (_, args) =>
        {
            if (_busy)
            {
                args.Cancel = true;
                _usb.Cancel();
            }
        };

        _open.Click += async (_, _) => await LoadAsync();
        _export.Click += async (_, _) => await ExportAsync();
        _recordings.SelectionChanged += (_, _) => Render();
        _channel.SelectionChanged += (_, _) => Render();
    }

    private Recording? Selected => _input is { } source &&
        _recordings.SelectedIndex >= 0 && _recordings.SelectedIndex < source.Data.Recordings.Count
        ? source.Data.Recordings[_recordings.SelectedIndex]
        : null;

    private void SetBusy(bool value)
    {
        _busy = value;
        _open.IsEnabled = !value;
        _usb.SetBlocked(value);
        _export.IsEnabled = !value && Selected is not null;
    }

    private async Task LoadAsync()
    {
        if (_busy)
        {
            return;
        }

        SetBusy(true);
        try
        {
            IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Aufzeichnung öffnen",
                FileTypeFilter = [new FilePickerFileType("Loggerdateien") { Patterns = ["*.lgd", "*.txt", "*.sdvlog"] }]
            });

            if (files.Count == 0)
            {
                return;
            }

            string path = files[0].TryGetLocalPath()
                ?? throw new IOException("Bitte zuerst eine lokale Kopie der Datei speichern.");
            _status.Text = "Lade " + Path.GetFileName(path) + " …";
            RecordingInput loaded = await Task.Run(() => RecordingInput.OpenAsync(path));
            ApplyInput(loaded, Path.GetFileName(path));
        }
        catch (Exception ex)
        {
            _status.Text = "Datei konnte nicht geöffnet werden: " + ex.Message;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void ApplyInput(RecordingInput loaded, string label, string? archivePath = null)
    {
        string[] diagnostics = loaded.Data.Messages
            .Where(m => m.Severity != DecodeSeverity.Info).Select(m => m.Text).ToArray();

        string saved = archivePath is null ? "" : " Rohdaten: " + archivePath;
        if (!loaded.HasContent)
        {
            _status.Text = "Keine auswertbaren Daten. Die bisherige Ansicht bleibt erhalten. " +
                string.Join(" ", diagnostics) + saved;
            return;
        }

        _input = loaded;
        _recordings.ItemsSource = loaded.Data.Recordings
            .Select((r, i) => $"{i + 1}. {r.DisplayName} ({r.Samples.Count} Messpunkte)").ToArray();
        _recordings.SelectedIndex = loaded.Data.Recordings.Count == 0 ? -1 : 0;
        Render();

        _status.Text = $"{label}: {loaded.Data.Recordings.Count} Aufnahme(n), " +
            $"{loaded.Data.Events.Count} Ereignis(se)." +
            (loaded.IntegrityWarning is null ? "" : " " + loaded.IntegrityWarning) +
            (diagnostics.Length == 0 ? "" : " " + string.Join(" ", diagnostics)) + saved;
    }

    private void Render()
    {
        _plot.Plot.Clear();
        _export.IsEnabled = !_busy && Selected is not null;
        if (_input is not { } source || Selected is not { } recording || recording.Samples.Count == 0)
        {
            _plot.Refresh();
            return;
        }

        var sample = recording.Samples;
        double[] x = sample.Select(s => s.TimeSeconds).ToArray();
        (string label, double[] y) = _channel.SelectedIndex switch
        {
            1 => ("Höhe (m)", sample.Select(s => source.Reference.ToAltitudeMeters(s.PressureHpa, s.TemperatureC)).ToArray()),
            2 => ("Temperatur (°C)", sample.Select(s => s.TemperatureC).ToArray()),
            3 => ("Beschleunigung (g)", sample.Select(s => s.AccMagnitude).ToArray()),
            _ => ("Druck (hPa)", sample.Select(s => s.PressureHpa).ToArray())
        };

        _plot.Plot.Add.Scatter(x, y).MarkerSize = x.Length == 1 ? 5 : 0;
        _plot.Plot.XLabel("Zeit seit Aufnahmebeginn (s)");
        _plot.Plot.YLabel(label);
        _plot.Plot.Axes.AutoScale();
        _plot.Refresh();
    }

    private async Task ExportAsync()
    {
        if (_busy || _input is not { } source || Selected is not { } recording)
        {
            return;
        }

        SetBusy(true);
        try
        {
            IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Messwerte exportieren",
                SuggestedFileName = $"aufnahme-{_recordings.SelectedIndex + 1}.csv",
                DefaultExtension = "csv",
                FileTypeChoices = [new FilePickerFileType("CSV") { Patterns = ["*.csv"] }]
            });
            if (file is null)
            {
                return;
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
            _status.Text = "Exportiert: " + file.Name;
        }
        catch (Exception ex)
        {
            _status.Text = "Export fehlgeschlagen: " + ex.Message;
        }
        finally
        {
            SetBusy(false);
        }
    }
}
