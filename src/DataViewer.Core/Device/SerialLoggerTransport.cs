using System.IO.Ports;
using Siemert.DataViewer.Core.Protocol;

namespace Siemert.DataViewer.Core.Device;

/// <summary>Byte transport expected by the SI-TL1 command session; has no decoding rules.</summary>
internal interface ILoggerTransport : IDisposable
{
    string Name { get; }
    bool IsOpen { get; }
    event Action<string>? ErrorReceived;
    void Open();
    void Close();
    void DiscardBuffers();
    void Write(string command);
    string ReadExisting();
}

internal sealed class SerialLoggerTransport : ILoggerTransport
{
    private readonly SerialPort _serial;

    public SerialLoggerTransport(string name)
    {
        _serial = new SerialPort(name, LoggerProtocol.BaudRate, Parity.None, 8, StopBits.One)
        {
            ReadBufferSize = 1 << 20,
            WriteBufferSize = 4096,
            ReadTimeout = 1000,
            WriteTimeout = 1000
        };
        _serial.ErrorReceived += ForwardError;
    }

    public string Name => _serial.PortName;
    public bool IsOpen => _serial.IsOpen;
    public event Action<string>? ErrorReceived;

    public void Open() => _serial.Open();
    public void Close() => _serial.Close();
    public void Write(string command) => _serial.Write(command);
    public string ReadExisting() => _serial.ReadExisting();

    public void DiscardBuffers()
    {
        _serial.DiscardInBuffer();
        _serial.DiscardOutBuffer();
    }

    private void ForwardError(object sender, SerialErrorReceivedEventArgs e) =>
        ErrorReceived?.Invoke(e.EventType.ToString());

    public void Dispose()
    {
        _serial.ErrorReceived -= ForwardError;
        _serial.Dispose();
    }
}
