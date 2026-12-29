namespace Yarrs.Core;

public enum ReaderMessageKind { Tag, Ready, Error, Invalid, Diagnostic }

public sealed record ReaderMessage(ReaderMessageKind Kind, string Value);

public static class ReaderProtocol
{
    public const int BaudRate = 115200;

    public static ReaderMessage Parse(string line)
    {
        line = line.TrimEnd('\r', '\n');
        if (line == "YARRS-RFID 1") return new(ReaderMessageKind.Ready, "Protocol 1");
        if (line.StartsWith("YARRS-RFID ", StringComparison.Ordinal))
            return new(ReaderMessageKind.Error, "Unsupported reader protocol: " + line);
        if (line.StartsWith("ERR ", StringComparison.Ordinal))
            return new(ReaderMessageKind.Error, line[4..]);
        if (line.StartsWith("TAG ", StringComparison.Ordinal))
        {
            string uid = line[4..];
            if (uid.Length is 8 or 14 or 20 && uid.All(Uri.IsHexDigit))
                return new(ReaderMessageKind.Tag, uid.ToUpperInvariant());
            return new(ReaderMessageKind.Invalid, "Invalid RFID UID");
        }
        return new(ReaderMessageKind.Diagnostic, line);
    }
}

// Keep framing independent of serial: a read timeout may split a message.
// Bound memory and discard oversized frames through their next newline.
public sealed class ReaderFramer
{
    private const int MaxLine = 128;
    private readonly System.Text.StringBuilder _line = new();
    private bool _discarding;

    public ReaderMessage? Push(char character)
    {
        if (character == '\n')
        {
            var message = _discarding
                ? new ReaderMessage(ReaderMessageKind.Invalid, "Oversized or non-ASCII frame")
                : ReaderProtocol.Parse(_line.ToString());
            _line.Clear();
            _discarding = false;
            return message;
        }
        if (!_discarding)
        {
            if (_line.Length >= MaxLine || (character != '\r' && (character < ' ' || character > '~')))
                _discarding = true;
            else _line.Append(character);
        }
        return null;
    }
}
