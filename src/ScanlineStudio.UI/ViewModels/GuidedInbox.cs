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
    internal string? Fsk { get; private set; }
    internal string? Cw { get; private set; }
    internal QsoCard? CwCard { get; private set; }
    private bool _inconsistent;
    public bool Conflict => _inconsistent || (Fsk != null && Cw != null && Fsk != Cw);
    public string? Suggested => Conflict ? null : Fsk ?? Cw;
    public string Label => _strings.GetString("GuidedQso.Picture", Entry?.ReceivedAt.UtcDateTime.ToString("HH:mm:ss",
        System.Globalization.CultureInfo.InvariantCulture) ?? "", Mode, Fsk ?? "—", Cw ?? "—");

    internal void Identify(string? call, string? cwText)
    {
        var normalized = call?.ToUpperInvariant();
        if (cwText != null)
        {
            var parsed = GuidedCw.Parse(cwText);
            if (parsed != null && normalized != null && parsed.From != normalized) _inconsistent = true;
            if (CwCard != null && parsed != null && CwCard != parsed) _inconsistent = true;
            CwCard = parsed;
            normalized ??= parsed?.From;
            if (Cw != null && normalized != null && Cw != normalized) _inconsistent = true;
            if (GuidedQso.IsCall(normalized)) Cw = normalized;
        }
        else if (GuidedQso.IsCall(normalized))
        {
            if (Fsk != null && Fsk != normalized) _inconsistent = true;
            Fsk = normalized;
        }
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

    internal void Identify(long sequence, string? call, string? cwText = null)
    {
        if (call != null || cwText != null) Find(sequence)?.Identify(call, cwText);
    }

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
