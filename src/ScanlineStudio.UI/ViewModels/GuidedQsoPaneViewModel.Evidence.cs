using System.ComponentModel;
using ScanlineStudio.Application;

namespace ScanlineStudio.UI.ViewModels;

public sealed partial class GuidedQsoPaneViewModel
{
    // Decoder evidence may have advanced ahead of the RX pane's dispatcher post.
    // A changed identity needs a fresh look even when the fields were typed by hand.
    private bool RefreshIdentity(GuidedPicture picture)
    {
        if (_session.CurrentGuidedIdentity is not { } current || current.Sequence != picture.Sequence ||
            current.Epoch != picture.Epoch || current.Revision <= (picture.Evidence?.Revision ?? 0)) return false;
        var before = picture.Evidence;
        picture.Identify(current);
        return current.Fsk != before?.Fsk || current.Cw != before?.Cw ||
            current.CwCard != before?.CwCard || current.Conflict != (before?.Conflict ?? false);
    }

    private static bool Contradicts(QsoCard decoded, QsoCard accepted) =>
        decoded.Turn != accepted.Turn || decoded.From != accepted.From || decoded.To != accepted.To ||
        decoded.Report != accepted.Report || decoded.Acknowledges != accepted.Acknowledges ||
        decoded.Echo != null && decoded.Echo != accepted.Echo;

    private GuidedIdentity? _conflictingId;
    private bool ReplyConflict => _conflictingId != null;
    private string RecheckMessage => _pendingReply is { } reply && _conflictingId is { } id
        ? $"{reply.Accepted.From}  ·  {T("Fsk")} {id.Fsk ?? "—"}  ·  {T("Cw")} {id.Cw ?? "—"}  ·  {T("RecheckPicture")}"
        : T("RecheckPicture");

    private void SetPendingReply(PendingReply? reply)
    {
        if (_pendingReply != null) _pendingReply.Picture.PropertyChanged -= PendingIdChanged;
        _pendingReply = reply;
        _conflictingId = null;
        if (reply != null) reply.Picture.PropertyChanged += PendingIdChanged;
    }

    private void PendingIdChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_disposed || ReplyConflict || _pendingReply is not { } pending || sender != pending.Picture ||
            pending.Picture.Evidence is not { } id) return;
        // A manual correction of evidence already seen is allowed. Only a new
        // contradiction invalidates that decision. An unrelated frame has no effect.
        var seen = pending.Evidence;
        if (id.Conflict && seen?.Conflict != true ||
            id.Fsk is { Length: >= 3 } fsk && fsk != seen?.Fsk && fsk != pending.Accepted.From ||
            id.Cw is { Length: >= 3 } cw && cw != seen?.Cw && cw != pending.Accepted.From ||
            id.CwCard is { } card && card != seen?.CwCard && Contradicts(card, pending.Accepted))
        {
            _conflictingId = id;
            Disarm();
            Revoke();
            Refresh();
        }
    }

    private bool ReplyStillValid()
    {
        if (_pendingReply != null) RefreshIdentity(_pendingReply.Picture);
        return !ReplyConflict;
    }
}
