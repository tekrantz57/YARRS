using System.IO.Ports;
using Yarrs.Core;

namespace Yarrs.Serial;

public static class SerialReader
{
    public static string[] Ports() => SerialPort.GetPortNames().Order().ToArray();

    public static void Listen(string name, bool enableDtr, Action opened, Action<ReaderMessage> message, CancellationToken stop)
    {
        using var port = new SerialPort(name, ReaderProtocol.BaudRate, Parity.None, 8, StopBits.One)
        {
            Handshake = Handshake.None,
            // ESP32 USB-UART auto-reset circuitry must not see asserted DTR/RTS.
            DtrEnable = enableDtr,
            RtsEnable = false,
            ReadTimeout = 250
        };
        stop.ThrowIfCancellationRequested();
        port.Open();
        opened();
        var framer = new ReaderFramer();
        while (!stop.IsCancellationRequested)
        {
            try
            {
                int next = port.ReadByte();
                if (next < 0) throw new IOException("Reader disconnected.");
                if (framer.Push((char)next) is { } parsed) message(parsed);
            }
            catch (TimeoutException) { /* Allow cancellation without losing partial frames. */ }
        }
    }
}
