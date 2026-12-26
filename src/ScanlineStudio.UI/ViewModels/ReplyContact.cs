using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Abstractions.Radio;

namespace ScanlineStudio.UI.ViewModels;

// Only the UI dispatcher accesses this object. A late save, ID or TX result belongs to
// this reception even when the operator has already moved on to another station.
internal sealed class ContactReception
{
    internal ReceiveHistoryEntry? Picture { get; private set; }
    internal bool Abandoned { get; private set; }
    internal string? ReceivedReport { get; private set; }
    internal SentReply? Sent { get; private set; }
    internal event Action? Changed;

    internal void Record(ReceiveHistoryEntry entry)
    {
        Abandoned = entry.DecodeState != ReceiveDecodeState.Completed;
        Picture = Abandoned ? null : entry;
        Changed?.Invoke();
    }

    internal void ReceiveReport(string value)
    {
        ReceivedReport = value;
        Changed?.Invoke();
    }

    internal void Complete(SentReply sent)
    {
        // A 73 card typically contains only a call. Keep the report actually sent
        // earlier in this exchange, without inferring one from hidden template values.
        if (string.IsNullOrWhiteSpace(sent.Report) && Sent is { } previous &&
            previous.Contact.Matches(sent.Contact.Callsign))
            sent = sent with { Report = previous.Report };
        Sent = sent;
        Changed?.Invoke();
    }
}

internal sealed record ReplyContact(
    ContactReception Reception, string? Callsign, string? Grid, string? Name, string? Qth,
    string? ModeId, DateTimeOffset Started, long? FrequencyHz, RadioMode? RigMode)
{
    internal ReceiveHistoryEntry? ChosenPicture { get; init; }

    internal bool Matches(string? call) => !string.IsNullOrWhiteSpace(Callsign)
        && string.Equals(Callsign, call?.Trim(), StringComparison.OrdinalIgnoreCase);
}

internal sealed record SentReply(ReplyContact Contact, string? Report, DateTimeOffset SentAt);
