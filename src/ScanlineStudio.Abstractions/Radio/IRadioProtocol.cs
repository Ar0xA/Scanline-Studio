namespace ScanlineStudio.Abstractions.Radio;

/// <summary>See spec/02-radio-layer.md, spec/03-cat-layer.md. One concrete external CAT backend client
/// (rigctld, linked Hamlib, flrig, OmniRig-as-client — never a hand-written per-rig protocol, see
/// spec/03-cat-layer.md's "Decision: no hand-written per-rig CAT protocols").
///
/// <b>Owns its own transport.</b> Deliberately does <em>not</em> take an <c>IRadioTransport</c>
/// parameter on any member (a deviation from an earlier spec/02-radio-layer.md draft, corrected after
/// an auditor design-review pass — see spec/14-roadmap.md's "rigctld client" entry): threading a
/// transport parameter through every call would force <see cref="IRadioController"/>/
/// <see cref="IRadioProtocolFactory"/> to know which concrete transport a given backend needs (e.g. "a
/// rigctld backend needs a TCP transport"), which is exactly the concrete-backend coupling the factory
/// pattern exists to remove — and call-based future backends (linked Hamlib via P/Invoke, OmniRig via
/// COM) have no byte-stream transport at all. Each implementation constructs and owns whatever
/// transport (or native/COM handle) it needs internally, typically via constructor injection from its
/// own <see cref="IRadioProtocolFactory"/>.
///
/// <see cref="IAsyncDisposable"/>: implementations backed by native/COM handles (future Hamlib/OmniRig
/// backends) must release them on dispose; TCP-based implementations close their transport.
/// <see cref="IRadioController"/> disposes the active protocol on disconnect/reconnect.</summary>
public interface IRadioProtocol : IAsyncDisposable
{
    /// <summary>e.g. "rigctld-client", "hamlib-native", "flrig-client" — identifies the backend, not a
    /// specific rig model (see spec/02-radio-layer.md's "Rig identification" section: there is no
    /// per-rig <c>RigId</c> registry).</summary>
    string RigId { get; }

    /// <summary>Opaque owner for reviewed key commands and their OFF acknowledgements.
    /// Rotate on transport reopen or detected transceiver replacement.</summary>
    object ConnectionIdentity => this;

    RadioCapabilities Capabilities { get; }

    Task<RadioState> PollAsync(CancellationToken ct);
    Task SetFrequencyAsync(long hz, CancellationToken ct);
    Task SetModeAsync(RadioMode mode, CancellationToken ct);
    /// <summary>Call authorize synchronously under the backend command lock immediately before ON,
    /// with the last completed poll. A throwing guard must not cause any wire command.
    /// Unsupported backends fail closed. The callback must never issue radio commands.</summary>
    Task KeyGuardedAsync(Action<RadioState> authorize, CancellationToken ct) =>
        throw new NotSupportedException("Guarded PTT is unavailable.");

    Task SetPttAsync(bool tx, CancellationToken ct);

    /// <summary>Sets the rig's filter passband/bandwidth. <paramref name="bandwidthHz"/>
    /// <see langword="null"/> requests the rig's default passband for its current mode (Hamlib's
    /// <c>RIG_PASSBAND_NORMAL</c> sentinel). When <see cref="RadioCapabilities.SetBandwidth"/> is
    /// absent from <see cref="Capabilities"/>, an implementation either throws
    /// <see cref="InvalidOperationException"/> up front (matching the "no radio"/"not supported by
    /// this backend" pattern <see cref="SetFrequencyAsync"/> and friends already use) or lets the
    /// underlying command fail on its own (surfacing as <see cref="RadioProtocolException"/>) -- never
    /// a silent no-op.</summary>
    Task SetBandwidthAsync(int? bandwidthHz, CancellationToken ct);
}
