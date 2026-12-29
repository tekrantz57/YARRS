using Yarrs.Core;
using Yarrs.Serial;

Console.WriteLine("YARRS — RFID reader proof of concept");
if (args is ["--simulate"])
{
    Display(ReaderProtocol.Parse("YARRS-RFID 1"));
    Console.WriteLine("Simulation: enter a UID or TAG line; quit to exit.");
    while (Console.ReadLine() is { } input && !input.Equals("quit", StringComparison.OrdinalIgnoreCase))
    {
        string line = input.Trim();
        Display(ReaderProtocol.Parse(line.StartsWith("TAG ", StringComparison.Ordinal) ? line : "TAG " + line));
    }
    return 0;
}
try
{
    if (args is ["--list-ports"])
    {
        var ports = SerialReader.Ports();
        Console.WriteLine(ports.Length == 0 ? "No serial ports detected." : string.Join(Environment.NewLine, ports));
        return 0;
    }
    if (args.Length is 2 or 3 && args[0] == "--port" &&
        (args.Length == 2 || args[2] == "--dtr"))
    {
        string name = args[1];
        bool enableDtr = args.Length == 3;
        using var stop = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, e) => { e.Cancel = true; stop.Cancel(); };
        Console.CancelKeyPress += cancel;
        try
        {
            SerialReader.Listen(name, enableDtr,
                () => Console.WriteLine($"Listening on {name}. Present a tag; Ctrl+C to stop."), Display, stop.Token);
            return 0;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { return 0; }
        finally { Console.CancelKeyPress -= cancel; }
    }
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or PlatformNotSupportedException)
{
    Console.Error.WriteLine($"Reader error: {ex.Message}");
    return 1;
}
Console.WriteLine("Usage: --simulate | --list-ports | --port COMx [--dtr]");
return 2;

static void Display(ReaderMessage message)
{
    var label = message.Kind switch
    {
        ReaderMessageKind.Tag => "RFID UID",
        ReaderMessageKind.Ready => "Reader ready",
        ReaderMessageKind.Error => "Reader error",
        ReaderMessageKind.Invalid => "Rejected",
        _ => "Diagnostic"
    };
    Console.WriteLine($"{label}: {message.Value}");
}
