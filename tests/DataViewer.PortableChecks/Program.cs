using Siemert.DataViewer.Core.Io;
using Siemert.DataViewer.Core.Units;
using Siemert.DataViewer.Core.Device;

if (args is [string port, string archive])
{
    ArchivedReadout result = await UsbRecordingReader.ReadAsync(port, archive);
    Check(result.Input.Data.Recordings.Count == 3, "The serial capture should decode three recordings.");
    Console.WriteLine(result.ArchivePath);
    return;
}

using var cancellation = new CancellationTokenSource();
var draining = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var allowDrainToFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
int drains = 0;
Task<int> transfer = LoggerTransfer.ReceiveWithDrainAsync(
    async () =>
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellation.Token);
        return 0;
    },
    async () =>
    {
        drains++;
        draining.SetResult();
        await allowDrainToFinish.Task;
    },
    cancellation.Token);

cancellation.Cancel();
await draining.Task.WaitAsync(TimeSpan.FromSeconds(5));
Check(!transfer.IsCompleted, "Cancellation must wait for the remaining device response.");
allowDrainToFinish.SetResult();
await ExpectCancellation(transfer);
Check(drains == 1, "The remaining data must be drained once.");

int value = await LoggerTransfer.ReceiveWithDrainAsync(
    () => Task.FromResult(42), () => { drains++; return Task.CompletedTask; }, CancellationToken.None);
Check(value == 42 && drains == 1, "A successful read must not drain.");

await ExpectCancellation(LoggerTransfer.ReceiveWithDrainAsync(
    () => Task.FromCanceled<int>(cancellation.Token), () => throw new IOException("USB disconnected"),
    cancellation.Token));

string fixture = Path.Combine("tests", "DataViewer.Core.Tests", "Data", "readout_sn349_G.txt");
string deviceReply = await File.ReadAllTextAsync(fixture);
// The full protocol session can now run independently of USB or System.IO.Ports.
string framed = string.Join("\r\n", deviceReply.Replace("\r\n", "\n").Split('\n'));
var transport = new LoggerReplayTransport(framed);
using (var simulated = new LoggerConnection(transport))
{
    ReadoutResult received = await simulated.ReadMemoryAsync("G");
    Check(transport.Commands.SequenceEqual(new[] { "*", "G" }), "Expected a handshake before readout.");
    Check(received.RawResponse == framed, "The session must preserve the full serial response.");
    Check(received.StartAddress == 0 && received.EndAddress == 0x019C, "Address envelope was not parsed.");
    Check(received.DeviceInfo?.SerialNumber == 349, "Device metadata was not parsed.");
    Check(Siemert.DataViewer.Core.Protocol.PayloadDecoder.Decode(received.Payload).Recordings.Count == 3,
        "Framing must preserve the recorded payload.");
}
Check(!transport.IsOpen, "Disposing a session must close the transport.");

string archiveDirectory = Directory.CreateTempSubdirectory("dv-usb-check").FullName;
try
{
    var readout = new ReadoutResult { RawResponse = deviceReply, Payload = deviceReply };
    ArchivedReadout saved = await UsbRecordingReader.ArchiveAndDecodeAsync(readout, archiveDirectory);
    Check(saved.Input.Data.Recordings.Count == 3, "Fixture must yield three recordings.");
    Check(await File.ReadAllTextAsync(saved.ArchivePath) == deviceReply, "Archive must preserve every raw character.");

    ArchivedReadout invalid = await UsbRecordingReader.ArchiveAndDecodeAsync(
        new ReadoutResult { RawResponse = "damaged raw reply", Payload = "" }, archiveDirectory);
    Check(!invalid.Input.HasContent && invalid.Input.Data.HasErrors,
        "An invalid reply must not be presented as a valid recording.");
    Check(await File.ReadAllTextAsync(invalid.ArchivePath) == "damaged raw reply",
        "Invalid captures must still retain the original.");
    Check(saved.ArchivePath != invalid.ArchivePath && Directory.GetFiles(archiveDirectory).Length == 2,
        "Captures must not overwrite one another or leave temp files.");
}
finally
{
    Directory.Delete(archiveDirectory, recursive: true);
}

string importDirectory = Directory.CreateTempSubdirectory("dv-batch-check").FullName;
try
{
    string first = Path.Combine(Directory.CreateDirectory(Path.Combine(importDirectory, "first")).FullName, "session.lgd");
    string second = Path.Combine(Directory.CreateDirectory(Path.Combine(importDirectory, "second")).FullName, "session.lgd");
    string bad = Path.Combine(importDirectory, "broken.lgd");
    string brokenArchive = Path.Combine(importDirectory, "broken.sdvlog");
    await File.WriteAllTextAsync(first, deviceReply);
    File.Copy(Path.Combine(Path.GetDirectoryName(fixture)!, "readout_sn349_mit_rastersprung.txt"), second);
    await File.WriteAllTextAsync(bad, "not a logger recording");
    await File.WriteAllTextAsync(brokenArchive, "not a zip archive");

    RecordingBatch batch = await RecordingBatch.OpenAsync([
        new("session.lgd", first), new("broken.lgd", bad), new("broken.sdvlog", brokenArchive),
        new("Unavailable.lgd", null), new("session.lgd", second)]);
    Check(batch.Opened.Select(file => file.Path).SequenceEqual([first, second]),
        "Keep both valid inputs, even with identical names and invalid files in between.");
    Check(batch.Failures.Select(failure => failure.File.Name)
        .SequenceEqual(["broken.lgd", "broken.sdvlog", "Unavailable.lgd"]), "Identify each rejected file.");
    Check(batch.Opened[0].Input.Data.Recordings.Count == 3 &&
        batch.Opened[1].Input.Data.Recordings.Count == 4, "Both files must keep their own decoded recordings.");
    string Export(OpenedRecording file, int index) => CsvExporter.Build(file.Input.Data.Recordings[index],
        file.Input.Device, file.Input.Reference, UnitSystem.Metric, CsvFlavor.International, "test");
    Check(Export(batch.Opened[0], 0) != Export(batch.Opened[1], 3), "Exports must retain their own source data.");
    RecordingBatch rejected = await RecordingBatch.OpenAsync([new("broken.lgd", bad)]);
    Check(rejected.Opened.Count == 0 && rejected.Failures.Count == 1, "An entirely invalid batch must produce no sources.");
}
finally
{
    Directory.Delete(importDirectory, recursive: true);
}

OpeningChecks.Run();
Console.WriteLine("Device session, framing, cancellation, archive, multi-file import and opening analysis checks passed.");

static void Check(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}

static async Task ExpectCancellation(Task task)
{
    try
    {
        await task.WaitAsync(TimeSpan.FromSeconds(5));
        throw new InvalidOperationException("Expected cancellation.");
    }
    catch (OperationCanceledException)
    {
    }
}


sealed class LoggerReplayTransport(string readout) : ILoggerTransport
{
    private readonly Queue<string> _incoming = new();
    public string Name => "replay";
    public bool IsOpen { get; private set; }
    public List<string> Commands { get; } = new();
    public event Action<string>? ErrorReceived;
    public void Open() => IsOpen = true;
    public void Close() => IsOpen = false;
    public void DiscardBuffers() => _incoming.Clear();
    public string ReadExisting() => _incoming.TryDequeue(out string? chunk) ? chunk : string.Empty;
    public void Dispose() => Close();

    public void Write(string command)
    {
        Commands.Add(command);
        if (command == "*")
        {
            _incoming.Enqueue("?");
        }
        else if (command == "G")
        {
            foreach (string chunk in readout.Chunk(193).Select(chars => new string(chars)))
            {
                _incoming.Enqueue(chunk);
            }
        }
        else
        {
            ErrorReceived?.Invoke("unexpected command");
        }
    }
}
