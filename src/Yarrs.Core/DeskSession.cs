namespace Yarrs.Core;

public sealed class DeskSession
{
    public Guid? RacerId { get; private set; }
    public CredentialKey? ScannedCredential { get; private set; }
    private CredentialKey? _pending;
    private long _expires;

    public CredentialKey? Pending(long now) => now < _expires ? _pending : null;
    public void Invalidate() { _pending = null; ScannedCredential = null; }
    public void Finish() { Invalidate(); RacerId = null; }
    public void Select(Guid? racer)
    {
        if (RacerId != racer) Invalidate();
        RacerId = racer;
    }
    public bool Scan(CredentialKey key, Guid? owner, long now)
    {
        Invalidate();
        if (RacerId.HasValue && owner != RacerId) return false;
        RacerId = owner;
        if (owner.HasValue) ScannedCredential = key;
        else { _pending = key; _expires = now + 30000; }
        return true;
    }
}
