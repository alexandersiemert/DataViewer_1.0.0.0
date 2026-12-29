using Avalonia;
using Avalonia.Controls;
using Siemert.DataViewer.Core.Analysis;
using Siemert.DataViewer.Core.Io;
using Siemert.DataViewer.Core.Model;
using Siemert.DataViewer.Core.Protocol;

namespace Siemert.DataViewer.Desktop;

internal sealed class ViewerWindow : Window
{
    private readonly Button _open = new() { Content = "Dateien öffnen" };
    private readonly Button _gps = new() { Content = "GPS-Track / 3D" };
    private readonly Button _export = new() { Content = "CSV exportieren", IsEnabled = false };
    private readonly ComboBox _sources = new() { MinWidth = 210, MaxWidth = 330, PlaceholderText = "Datei auswählen" };
    private readonly TextBlock _openingSummary = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly TextBlock _importSummary = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly ComboBox _recordings = new() { MinWidth = 240 };
    private readonly ComboBox _channel = new() { ItemsSource = new[] { "Druck", "Höhe", "Temperatur", "Beschleunigung" }, SelectedIndex = 0 };
    private readonly TextBlock _status = new()
    {
        Text = "Dateien öffnen oder USB-Anschlüsse suchen.",
        TextWrapping = Avalonia.Media.TextWrapping.Wrap
    };
    private readonly UsbReadPanel _usb = new();
    private readonly RecordingPlot _plot = new();
    private readonly List<ViewerSource> _loadedSources = new();
    private readonly System.Collections.ObjectModel.ObservableCollection<string> _sourceLabels = new();
    private ViewerSource? ActiveSource => _sources.SelectedIndex >= 0 &&
        _sources.SelectedIndex < _loadedSources.Count ? _loadedSources[_sources.SelectedIndex] : null;
    private RecordingInput? Input => ActiveSource?.Input;
    private bool _busy;

    public ViewerWindow()
    {
        Title = "SIEMERT DataViewer – Cross-Platform Experiment";
        Width = 1050;
        Height = 680;
        MinWidth = 640;
        MinHeight = 420;

        _sources.ItemsSource = _sourceLabels;
        var bar = new WrapPanel { Children = { _open, _sources, _recordings, _channel, _export, _gps } };
        var grid = new Grid { Margin = new Thickness(12), RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto") };
        Grid.SetRow(_usb, 1);
        Grid.SetRow(_plot, 2);
        var footer = new StackPanel { Children = { _openingSummary, _importSummary, _status } };
        Grid.SetRow(footer, 3);
        grid.Children.Add(bar);
        grid.Children.Add(_usb);
        grid.Children.Add(_plot);
        grid.Children.Add(footer);
        Content = grid;

        _usb.StatusChanged += message => _status.Text = message;
        _usb.BusyChanged += SetBusy;
        _usb.ReadCompleted += readout => AddUsbSource(readout.Input, readout.ArchivePath);
        Closing += (_, args) =>
        {
            if (_busy)
            {
                args.Cancel = true;
                _usb.Cancel();
            }
        };

        _open.Click += async (_, _) => await LoadAsync();
        _gps.Click += (_, _) => new GpsTrackWindow().Show(this);
        _export.Click += async (_, _) => await ExportAsync();
        _sources.SelectionChanged += (_, _) => SelectSource();
        _recordings.SelectionChanged += (_, _) => Render();
        _channel.SelectionChanged += (_, _) => Render();
    }

    private Recording? Selected => Input is { } source &&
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
            if (await ViewerFiles.OpenAsync(StorageProvider) is not { } batch)
            {
                return;
            }

            ApplyBatch(batch);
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

    private void ApplyBatch(RecordingBatch batch)
    {
        int firstNew = _loadedSources.Count;
        foreach (OpenedRecording file in batch.Opened)
        {
            AppendSource(new(file.Input, file.Path, IsUsb: false));
        }

        if (batch.Opened.Count > 0)
        {
            _sources.SelectedIndex = firstNew;
        }

        _importSummary.Text = batch.Failures.Count == 0 ? "" :
            $"{batch.Opened.Count} geöffnet, {batch.Failures.Count} nicht geöffnet: " +
            string.Join(" | ", batch.Failures.Take(3).Select(f =>
                $"{f.File.LocalPath ?? f.File.Name}: {f.Reason}")) +
            (batch.Failures.Count > 3 ? $" (+{batch.Failures.Count - 3} weitere)" : "");
    }

    private void AddUsbSource(RecordingInput input, string archivePath)
    {
        if (!input.HasContent)
        {
            _status.Text = "Keine auswertbaren Loggerdaten. Die bisherige Ansicht bleibt erhalten. " +
                Diagnostics(input) + " Rohdaten: " + archivePath;
            return;
        }

        AppendSource(new(input, archivePath, IsUsb: true));
        _sources.SelectedIndex = _loadedSources.Count - 1;
    }

    private void AppendSource(ViewerSource source)
    {
        _loadedSources.Add(source);
        string name = System.IO.Path.GetFileName(source.Path);
        _sourceLabels.Add($"{_loadedSources.Count}. {(source.IsUsb ? "USB: " : "")}{name}  ({System.IO.Path.GetDirectoryName(source.Path)})");
    }

    private void SelectSource()
    {
        if (ActiveSource is not { } source)
        {
            _recordings.ItemsSource = null;
            Render();
            return;
        }

        _recordings.ItemsSource = source.Input.Data.Recordings
            .Select((r, i) => $"{i + 1}. {r.DisplayName} ({r.Samples.Count} Messpunkte)").ToArray();
        _recordings.SelectedIndex = source.Input.Data.Recordings.Count == 0 ? -1 : 0;
        Render();

        var data = source.Input.Data;
        _status.Text = (source.IsUsb ? "USB-Rohdaten: " : "") + source.Path +
            $": {data.Recordings.Count} Aufnahme(n), {data.Events.Count} Ereignis(se)." +
            (source.Input.IntegrityWarning is null ? "" : " " + source.Input.IntegrityWarning) +
            " " + Diagnostics(source.Input);
    }

    private static string Diagnostics(RecordingInput input) => string.Join(" ", input.Data.Messages
        .Where(m => m.Severity != DecodeSeverity.Info).Select(m => m.Text));

    private sealed record ViewerSource(RecordingInput Input, string Path, bool IsUsb);

    private void Render()
    {
        _export.IsEnabled = !_busy && Selected is not null;
        RecordingInput? source = Input;
        Recording? recording = Selected;
        if (source is null || recording is null)
        {
            _openingSummary.Text = "";
            _plot.Show(source, recording, _channel.SelectedIndex, null);
            return;
        }

        JumpMetrics? metrics = source.Data.HasErrors || source.IntegrityWarning is not null
            ? null : JumpAnalyzer.Analyze(recording, source.Reference);
        _openingSummary.Text = OpeningSummary.Describe(metrics, source.Reference);
        _plot.Show(source, recording, _channel.SelectedIndex, metrics?.DeploymentTimeSeconds, metrics?.OpeningPeakTimeSeconds);
    }

    private async Task ExportAsync()
    {
        if (_busy || Input is not { } source || Selected is not { } recording)
        {
            return;
        }

        SetBusy(true);
        try
        {
            if (await ViewerFiles.ExportAsync(StorageProvider, source, recording,
                    _recordings.SelectedIndex + 1) is { } fileName)
            {
                _status.Text = "Exportiert: " + fileName;
            }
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
