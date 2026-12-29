using Siemert.DataViewer.Core.Model;

namespace Siemert.DataViewer.Core.Analysis;

/// <summary>
/// Konservative, nachträgliche Erkennung eines Übergangs zu stabiler langsamer
/// Sinkbewegung. Liefert keine Information über einen mechanischen Auslösevorgang.
/// </summary>
internal static class OpeningTransition
{
    // Heuristik für die Auswertung, keine operationelle Grenz- oder Sicherheitsangabe.
    internal const double MinimumSustainedSeconds = 2.0;
    private const double MinimumDescentMs = 0.5;

    internal static int? FindSustainedDescent(
        IReadOnlyList<double> verticalSpeed, IReadOnlyList<Sample> samples,
        int fastestIndex, double canopyRate, int edgeSamples)
    {
        int start = -1;
        // An den Rändern hat die zentrierte Ableitung kein vollständiges Fenster.
        int limit = Math.Min(verticalSpeed.Count, samples.Count) - edgeSamples;
        for (int i = Math.Max(fastestIndex + 1, edgeSamples); i < limit; i++)
        {
            double rate = verticalSpeed[i];
            if (!double.IsFinite(rate) || rate < -canopyRate || rate > -MinimumDescentMs)
            {
                start = -1;
                continue;
            }

            if (start < 0)
            {
                start = i;
            }

            if (samples[i].TimeSeconds - samples[start].TimeSeconds >= MinimumSustainedSeconds)
            {
                return start;
            }
        }

        return null;
    }
}
