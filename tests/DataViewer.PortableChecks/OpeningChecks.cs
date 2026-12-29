using Siemert.DataViewer.Core.Analysis;
using Siemert.DataViewer.Core.Io;
using Siemert.DataViewer.Core.Model;

internal static class OpeningChecks
{
    internal static void Run()
    {
        var complete = MakeRecording(canopy: true, complete: true);
        JumpMetrics detected = JumpAnalyzer.Analyze(complete, AltitudeReference.Standard);
        Check(detected.JumpDetected && detected.DeploymentTimeSeconds is > 19 and < 26,
            $"Synthetic transition should be estimated near the slow descent: {detected.DeploymentTimeSeconds}");
        Check(detected.OpeningPeakTimeSeconds is >= 20 and <= 24 && detected.MaxOpeningG == 6,
            "The measured acceleration maximum near the transition should be reported separately.");

        var truncated = MakeRecording(canopy: false, complete: false);
        var noTransition = JumpAnalyzer.Analyze(truncated, AltitudeReference.Standard);
        Check(noTransition.JumpDetected && noTransition.DeploymentTimeSeconds is null &&
            noTransition.MaxOpeningG is null && noTransition.FreefallSeconds is null,
            "A fast descent ending without canopy evidence must not be assigned a fictitious opening.");

        var completeWithoutCanopy = JumpAnalyzer.Analyze(
            MakeRecording(canopy: false, complete: true), AltitudeReference.Standard);
        Check(completeWithoutCanopy.DeploymentTimeSeconds is null,
            "A complete file is not proof of an opening if the descent never slows.");

        var incompleteWithCanopy = JumpAnalyzer.Analyze(
            MakeRecording(canopy: true, complete: false), AltitudeReference.Standard);
        Check(incompleteWithCanopy.DeploymentTimeSeconds is null,
            "An incomplete recording must not be presented as reliable opening evidence.");

        var ground = RecordingInput.DecodeRaw(File.ReadAllText(Path.Combine("tests", "DataViewer.Core.Tests",
            "Data", "readout_sn349_G.txt")));
        Check(ground.Data.Recordings.Count == 3, "The ground fixture should contain three recordings.");
        foreach (Recording recording in ground.Data.Recordings)
        {
            JumpMetrics metrics = JumpAnalyzer.Analyze(recording, AltitudeReference.Standard);
            Check(!metrics.JumpDetected && metrics.DeploymentTimeSeconds is null,
                "A recorded ground session must not yield an opening estimate.");
        }

        // Test the evidence gate independently of barometric smoothing.
        Sample[] samples = Enumerable.Range(0, 40).Select(i => new Sample { TimeSeconds = i * 0.25 }).ToArray();
        double[] rates = Enumerable.Repeat(-50.0, samples.Length).ToArray();
        for (int i = 8; i < 13; i++) rates[i] = -5;
        Check(OpeningTransition.FindSustainedDescent(rates, samples, 0, 11, 4) is null,
            "A transient slowdown shorter than two seconds is not sufficient.");
        for (int i = 16; i < 28; i++) rates[i] = -5;
        Check(OpeningTransition.FindSustainedDescent(rates, samples, 0, 11, 4) == 16,
            "The first subsequent sustained slow descent is used.");
        Array.Fill(rates, 0.0, 16, 12);
        Check(OpeningTransition.FindSustainedDescent(rates, samples, 0, 11, 4) is null,
            "A stationary segment is not canopy descent evidence.");
    }

    private static Recording MakeRecording(bool canopy, bool complete)
    {
        var samples = new List<Sample>();
        void Add(double h, double g)
        {
            double ratio = 1 - h * Atmosphere.LapseRateKPerM / Atmosphere.StandardTemperatureK;
            samples.Add(new Sample
            {
                TimeSeconds = samples.Count * 0.25,
                PressureHpa = Atmosphere.StandardPressureHpa * Math.Pow(ratio, 1 / Atmosphere.Exponent),
                TemperatureC = 10,
                AccZ = g
            });
        }

        double altitude = 3000;
        for (int i = 0; i < 80; i++)
        {
            Add(altitude, 1);
            altitude -= 50 * 0.25;
        }
        if (canopy)
        {
            for (int i = 0; i < 12; i++)
            {
                Add(altitude, 6);
                altitude -= 20 * 0.25;
            }
            for (int i = 0; i < 80; i++)
            {
                Add(altitude, 1);
                altitude -= 5 * 0.25;
            }
        }

        return new Recording { Samples = samples, IsComplete = complete };
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
