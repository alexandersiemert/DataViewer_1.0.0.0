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
Task<int> transfer = LoggerConnection.ReceiveWithDrainAsync(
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

int value = await LoggerConnection.ReceiveWithDrainAsync(
    () => Task.FromResult(42), () => { drains++; return Task.CompletedTask; }, CancellationToken.None);
Check(value == 42 && drains == 1, "A successful read must not drain.");

await ExpectCancellation(LoggerConnection.ReceiveWithDrainAsync(
    () => Task.FromCanceled<int>(cancellation.Token), () => throw new IOException("USB disconnected"),
    cancellation.Token));

string fixture = Path.Combine("tests", "DataViewer.Core.Tests", "Data", "readout_sn349_G.txt");
string deviceReply = await File.ReadAllTextAsync(fixture);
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

Console.WriteLine("USB cancellation and archive checks passed.");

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
