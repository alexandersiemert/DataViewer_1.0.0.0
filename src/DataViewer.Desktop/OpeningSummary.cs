using Siemert.DataViewer.Core.Analysis;

namespace Siemert.DataViewer.Desktop;

/// <summary>Darstellung der nachträglichen Schätzung unabhängig vom Fensterzustand.</summary>
internal static class OpeningSummary
{
    public static string Describe(JumpMetrics? metrics, AltitudeReference reference)
    {
        if (metrics is null)
        {
            return "Keine Öffnungsschätzung: Datenintegrität nicht bestätigt.";
        }

        if (metrics.DeploymentTimeSeconds is not double seconds ||
            metrics.DeploymentAltitudeM is not double altitude)
        {
            return metrics.Note;
        }

        string peak = metrics.OpeningPeakTimeSeconds is double peakTime && metrics.MaxOpeningG is double peakG
            ? $" | Beschleunigungsmaximum im Fenster: {peakTime:F1} s, {peakG:F1} g" +
              (metrics.OpeningGSaturated ? " (Sensor am Anschlag)" : "")
            : "";
        return $"Schirmfahrt ab ca. {seconds:F1} s nach Aufnahmebeginn, {altitude:F0} m ({reference.ShortLabel})" +
               peak + " | Nachträgliche Schätzung, kein gemessener Auslösezeitpunkt.";
    }
}
