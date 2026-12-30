using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Abstractions.Localization;
using ScanlineStudio.Application;

namespace ScanlineStudio.UI.ViewModels;

public sealed class GuidedPicture : ObservableObject
{
    private readonly ILocalizationService _strings;
    internal GuidedPicture(long sequence, long epoch, string mode, ILocalizationService strings)
        => (Sequence, Epoch, Mode, _strings) = (sequence, epoch, mode, strings);

    public long Sequence { get; }
    internal long Epoch { get; }
    internal string Mode { get; }
    internal ReceiveHistoryEntry? Entry { get; set; }
    internal GuidedIdentity? Evidence { get; private set; }
    // Preserve the raw reading in the label. A fragment such as W2 is not
    // sufficient to prefill a sender or authorize automatic transmission.
    internal string? Fsk => Evidence?.Fsk is { Length: >= 3 } call ? call : null;
    internal string? Cw => Evidence?.Cw is { Length: >= 3 } call ? call : null;
    internal QsoCard? CwCard => Evidence?.CwCard;
    public bool Conflict => Evidence?.Conflict == true;
    public string? Suggested => Conflict ? null : Fsk ?? Cw;
    public string Label => _strings.GetString("GuidedQso.Picture", Entry?.ReceivedAt.UtcDateTime.ToString("HH:mm:ss",
        System.Globalization.CultureInfo.InvariantCulture) ?? "", Mode, Evidence?.Fsk ?? "—", Evidence?.Cw ?? "—");

    internal void Identify(GuidedIdentity evidence)
    {
        if (evidence.Epoch != Epoch || evidence.Revision <= (Evidence?.Revision ?? 0)) return;
        Evidence = evidence;
        OnPropertyChanged(nameof(Label));
    }
}

/// <summary>Dispatcher-owned. Receives only the RX pane's existing posts. Bound the join
/// between a live start, its delayed ID and its saved picture to the latest eight starts.</summary>
public sealed class GuidedInbox
{
    private readonly ISstvSessionService _session;
    private readonly ILocalizationService _strings;
    private readonly List<GuidedPicture> _starts = [];
    private readonly ObservableCollection<GuidedPicture> _completed = [];
    private long _after;

    internal GuidedInbox(ISstvSessionService session, ILocalizationService strings)
    {
        _session = session;
        _strings = strings;
        Pictures = new(_completed);
    }

    public ReadOnlyObservableCollection<GuidedPicture> Pictures { get; }

    internal void Start(long sequence, long epoch, string mode)
    {
        Prune();
        if (sequence <= _after || epoch != _session.ReceptionSourceEpoch || Find(sequence) != null) return;
        if (_starts.Count == 8) Drop(_starts[0]);
        _starts.Add(new(sequence, epoch, mode, _strings));
    }

    internal void Identify(GuidedIdentity evidence) => Find(evidence.Sequence)?.Identify(evidence);

    internal event Action<GuidedPicture>? PictureAdded;

    internal void Recorded(ReceiveHistoryEntry entry)
    {
        if (Find(entry.ReceptionId) is not { Entry: null } picture) return;
        if (entry.DecodeState != ReceiveDecodeState.Completed || entry.ModeId != picture.Mode)
        {
            Drop(picture);
            return;
        }
        picture.Entry = entry;
        var index = 0;
        while (index < _completed.Count && _completed[index].Sequence > picture.Sequence) index++;
        _completed.Insert(index, picture);
        PictureAdded?.Invoke(picture);
    }

    internal void AdvancePast(long sequence)
    {
        _after = Math.Max(_after, sequence);
        Prune();
    }

    public bool Eligible(GuidedPicture picture) => picture.Entry != null && Find(picture.Sequence) == picture;

    private GuidedPicture? Find(long sequence) => _starts.Find(p => p.Sequence == sequence
        && p.Epoch == _session.ReceptionSourceEpoch && p.Sequence > _after);

    internal void Prune()
    {
        for (var i = _starts.Count - 1; i >= 0; i--)
            if (_starts[i].Epoch != _session.ReceptionSourceEpoch || _starts[i].Sequence <= _after)
                Drop(_starts[i]);
    }

    private void Drop(GuidedPicture picture)
    {
        _starts.Remove(picture);
        _completed.Remove(picture);
    }
}
