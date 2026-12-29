namespace ScanlineStudio.Application;

/// <summary>One lease for a complete key cycle, shared with the independent
/// Options PTT test. Emergency OFF never needs this lease. Only explicit
/// recovery on the original connection may clear a failed Guided release.</summary>
internal sealed class PttInterlock
{
    private int _busy;
    private object? _unconfirmed;

    internal object? UnconfirmedOwner => Volatile.Read(ref _unconfirmed);

    internal IDisposable? TryEnter()
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return null;
        return new Lease(this);
    }

    internal void Hold(object owner) => Interlocked.CompareExchange(ref _unconfirmed, owner, null);

    internal bool Confirm(object owner) =>
        ReferenceEquals(Interlocked.CompareExchange(ref _unconfirmed, null, owner), owner);

    private sealed class Lease(PttInterlock interlock) : IDisposable
    {
        public void Dispose() => Volatile.Write(ref interlock._busy, 0);
    }
}
