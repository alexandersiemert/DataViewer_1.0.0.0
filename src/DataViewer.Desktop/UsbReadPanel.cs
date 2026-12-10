using Avalonia.Controls;
using Siemert.DataViewer.Core.Device;

namespace Siemert.DataViewer.Desktop;

internal sealed class UsbReadPanel : WrapPanel
{
    private readonly Button _refresh = new() { Content = "USB-Anschlüsse suchen" };
    private readonly ComboBox _ports = new() { MinWidth = 210, PlaceholderText = "Logger-Anschluss wählen" };
    private readonly Button _read = new() { Content = "Logger auslesen", IsEnabled = false };
    private readonly Button _cancel = new() { Content = "Abbrechen", IsEnabled = false };
    private readonly ProgressBar _progress = new() { Width = 100, IsVisible = false, Maximum = 1 };
    private bool _busy;
    private bool _blocked;
    private CancellationTokenSource? _transfer;

    public event Action<string>? StatusChanged;
    public event Action<bool>? BusyChanged;
    public event Action<ArchivedReadout>? ReadCompleted;

    public UsbReadPanel()
    {
        Children.Add(_refresh);
        Children.Add(_ports);
        Children.Add(_read);
        Children.Add(_cancel);
        Children.Add(_progress);
        _refresh.Click += async (_, _) => await RefreshAsync();
        _ports.SelectionChanged += (_, _) => UpdateControls();
        _read.Click += async (_, _) => await ReadAsync();
        _cancel.Click += (_, _) => Cancel();
    }

    public void SetBlocked(bool value)
    {
        _blocked = value;
        UpdateControls();
    }

    public void Cancel()
    {
        if (_transfer is not { IsCancellationRequested: false } transfer)
        {
            return;
        }

        StatusChanged?.Invoke("Abbruch angefordert. Der Anschluss bleibt bis zum Ende des Restempfangs gesperrt.");
        transfer.Cancel();
        UpdateControls();
    }

    private void SetBusy(bool value)
    {
        _busy = value;
        UpdateControls();
        BusyChanged?.Invoke(value);
    }

    private void UpdateControls()
    {
        bool ready = !_busy && !_blocked;
        _refresh.IsEnabled = ready;
        _ports.IsEnabled = ready;
        _read.IsEnabled = ready && _ports.SelectedItem is SerialPortCandidate;
        _cancel.IsEnabled = _transfer is { IsCancellationRequested: false };
        _progress.IsVisible = _transfer is not null;
    }

    private async Task RefreshAsync()
    {
        if (_blocked || _busy)
        {
            return;
        }

        SetBusy(true);
        try
        {
            IReadOnlyList<SerialPortCandidate> available = await Task.Run(LoggerPortScanner.ListPorts);
            _ports.ItemsSource = available;
            _ports.SelectedIndex = -1;
            StatusChanged?.Invoke(available.Count > 0
                ? "Bitte den Anschluss des Loggers auswählen. Bei Unsicherheit abziehen, erneut suchen und vergleichen."
                : "Kein serieller Anschluss gefunden. USB-Verbindung und Treiber prüfen.");
        }
        catch (Exception ex)
        {
            _ports.ItemsSource = null;
            StatusChanged?.Invoke("USB-Anschlüsse konnten nicht ermittelt werden: " + ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task ReadAsync()
    {
        if (_blocked || _busy || _ports.SelectedItem is not SerialPortCandidate port)
        {
            return;
        }

        using var transfer = new CancellationTokenSource();
        _transfer = transfer;
        _progress.IsIndeterminate = true;
        SetBusy(true);
        StatusChanged?.Invoke($"Verbinde mit {port.PortName} …");
        var progress = new Progress<ReadProgress>(p =>
        {
            if (!ReferenceEquals(_transfer, transfer) ||
                (transfer.IsCancellationRequested && !p.Phase.StartsWith("Abbruch", StringComparison.Ordinal)))
            {
                return;
            }

            _progress.IsIndeterminate = !p.Fraction.HasValue;
            _progress.Value = p.Fraction ?? 0;
            StatusChanged?.Invoke($"{p.Phase} ({p.CharsReceived:N0} Zeichen)");
        });

        try
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolderOption.DoNotVerify);
            if (string.IsNullOrEmpty(appData))
            {
                throw new IOException("Der lokale Anwendungsdatenordner konnte nicht ermittelt werden.");
            }

            string archive = Path.Combine(appData, "SIEMERT", "DataViewer", "Rohdaten");
            ArchivedReadout readout = await Task.Run(
                () => UsbRecordingReader.ReadAsync(port.PortName, archive, progress, transfer.Token));
            ReadCompleted?.Invoke(readout);
        }
        catch (OperationCanceledException) when (transfer.IsCancellationRequested)
        {
            StatusChanged?.Invoke("Auslesen abgebrochen. Die bisherige Ansicht bleibt erhalten.");
        }
        catch (Exception ex)
        {
            StatusChanged?.Invoke("Auslesen fehlgeschlagen: " + ex.Message);
        }
        finally
        {
            _transfer = null;
            SetBusy(false);
        }
    }
}
