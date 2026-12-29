using Avalonia.Controls;
using ScottPlot.Avalonia;
using Siemert.DataViewer.Core.Io;
using Siemert.DataViewer.Core.Model;

namespace Siemert.DataViewer.Desktop;

/// <summary>Charts a selected recording without knowing how it was acquired.</summary>
internal sealed class RecordingPlot : UserControl
{
    private readonly AvaPlot _plot = new();

    public RecordingPlot() => Content = _plot;

    public void Show(RecordingInput? source, Recording? recording, int channel, double? estimatedOpeningSeconds, double? peakSeconds = null)
    {
        _plot.Plot.Clear();
        if (source is null || recording is null || recording.Samples.Count == 0)
        {
            _plot.Refresh();
            return;
        }

        var sample = recording.Samples;
        double[] x = sample.Select(s => s.TimeSeconds).ToArray();
        (string label, double[] y) = channel switch
        {
            1 => ("Höhe (m)", sample.Select(s => source.Reference.ToAltitudeMeters(s.PressureHpa, s.TemperatureC)).ToArray()),
            2 => ("Temperatur (°C)", sample.Select(s => s.TemperatureC).ToArray()),
            3 => ("Beschleunigung (g)", sample.Select(s => s.AccMagnitude).ToArray()),
            _ => ("Druck (hPa)", sample.Select(s => s.PressureHpa).ToArray())
        };

        _plot.Plot.Add.Scatter(x, y).MarkerSize = x.Length == 1 ? 5 : 0;
        if (estimatedOpeningSeconds is double seconds)
        {
            var marker = _plot.Plot.Add.VerticalLine(seconds);
            marker.LinePattern = ScottPlot.LinePattern.Dotted;
            marker.Text = "Schirmfahrt (geschätzt)";
        }
        if (channel == 3 && peakSeconds is double peak)
        {
            var marker = _plot.Plot.Add.VerticalLine(peak);
            marker.Color = ScottPlot.Colors.Orange;
            marker.LinePattern = ScottPlot.LinePattern.Dashed;
            marker.Text = "Beschleunigungsmaximum";
            marker.LabelOppositeAxis = true;
        }
        _plot.Plot.XLabel("Zeit seit Aufnahmebeginn (s)");
        _plot.Plot.YLabel(label);
        _plot.Plot.Axes.AutoScale();
        _plot.Refresh();
    }
}
