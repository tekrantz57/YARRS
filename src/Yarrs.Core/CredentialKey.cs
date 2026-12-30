namespace Yarrs.Core;

/// <summary>A provider-issued reference. Scope identifies the enrollment database, never a COM port.</summary>
public sealed record CredentialKey
{
    public string Kind { get; }
    public string Scope { get; }
    public string Identifier { get; }
    public bool IsRfid => Kind == "rfid";

    internal static bool IsValidUid(string uid) => uid.Length is 8 or 14 or 20 && uid.All(Uri.IsHexDigit);

    public static CredentialKey Rfid(string uid) => new("rfid", "global", uid);

    public CredentialKey(string kind, string scope, string identifier)
    {
        if (string.IsNullOrEmpty(kind) || kind.Length > 32 || !kind.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-'))
            throw new ArgumentException("Use a short lowercase credential type.");
        ArgumentNullException.ThrowIfNull(identifier);
        ValidateToken(scope, nameof(scope));
        if (kind == "rfid")
        {
            if (scope != "global") throw new ArgumentException("RFID uses global scope.");
            identifier = identifier.Trim();
            if (!IsValidUid(identifier))
                throw new ArgumentException("Enter a valid 4, 7 or 10 byte hexadecimal UID.");
            identifier = identifier.ToUpperInvariant();
        }
        ValidateToken(identifier, nameof(identifier));
        Kind = kind;
        Scope = scope;
        Identifier = identifier;
    }

    private static void ValidateToken(string value, string name)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 128 || value.Any(c => c < '!' || c > '~'))
            throw new ArgumentException("Expected a compact printable ASCII reference.", name);
    }

    public override string ToString() => IsRfid ? $"RFID {Identifier}" : Kind;
}