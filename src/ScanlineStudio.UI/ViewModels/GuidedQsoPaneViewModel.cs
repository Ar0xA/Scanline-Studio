using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Abstractions.Localization;
using ScanlineStudio.Application;
using ScanlineStudio.Settings;
using ScanlineStudio.UI.Imaging;
using ScanlineStudio.UI.Settings;

namespace ScanlineStudio.UI.ViewModels;

public sealed record QsoLayoutChoice(string? Id, string Name);

/// <summary>One station, one exchange. Practice advances only on simulated turns.
/// Manual contacts review each send. Automatic TX is armed for a single contact.</summary>
public sealed partial class GuidedQsoPaneViewModel : ViewModelBase, IDisposable
{
    private readonly ISstvSessionService _session;
    public GuidedInbox Inbox { get; }
    private readonly ISettingsStore _settings;
    private readonly ITemplateStore _templates;
    private readonly ITransmitImagePreparer _preparer;
    private readonly IMacroTextResolver _macros;
    private readonly ILocalizationService _strings;
    private readonly ILogger _log;
    private readonly WriteableBitmapPool _rx = new();
    private WriteableBitmapPool _tx = new();
    private WriteableBitmapPool _sent = new();
    private OperatorSettings _station = new();
    private GuidedQsoSettings _profile = new();
    private TemplateDocument? _layout;
    private IImageSource? _inset;
    private GuidedQso? _exchange;
    private Bitmap? _lastSent;
    private string? _lastSentText;
    private string _other = "";
    private bool _disposed;
    private string? _problem;
    private QsoTurn? _invalidSlot;

    private readonly TimeProvider _clock;

    public GuidedQsoPaneViewModel(ISstvSessionService session, IRadioSessionService radio, ISettingsStore settings, ITemplateStore templates, ITransmitImagePreparer preparer,
        IMacroTextResolver macros, ILocalizationService strings, ILogger logger,
        IImageFileLoader loader, Services.IFilePickerService picker, Func<IGuidedTransmission, Task<bool>> send,
        TimeProvider? clock = null, IGuidedPictureOcr? guidedOcr = null)
    {
        _clock = clock ?? TimeProvider.System;
        _radio = radio;
        _loader = loader;
        _picker = picker;
        _send = send;
        _session = session;
        _session.PttReleaseChanged += OnPttReleaseChanged;
        _releaseUnconfirmed = _session.PttReleaseUnconfirmed;
        _callingMode = session.AvailableModes.Count > 0 ? session.AvailableModes[0] : null;
        Inbox = new(session, strings);
        Inbox.PictureAdded += OnPictureAdded;
        _ocr = guidedOcr;
        _settings = settings;
        _templates = templates;
        _preparer = preparer;
        _macros = macros;
        _strings = strings;
        _log = logger;
        _strings.CultureChanged += Refresh;
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RetryPttReleaseCommand))]
    [NotifyPropertyChangedFor(nameof(EditorEnabled))]
    private bool _busy;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RetryPttReleaseCommand))]
    [NotifyPropertyChangedFor(nameof(EditorEnabled))]
    private bool _releaseUnconfirmed;

    [ObservableProperty] private bool _recoveryFailed;

    private void OnPttReleaseChanged() => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        if (!_disposed && _session.PttReleaseUnconfirmed)
        {
            ReleaseUnconfirmed = true;
            Disarm();
            Revoke();
            Refresh();
        }
    });

    private bool CanRetryPttRelease() => ReleaseUnconfirmed && !Busy && !_disposed;

    [RelayCommand(CanExecute = nameof(CanRetryPttRelease))]
    private async Task RetryPttReleaseAsync()
    {
        if (!CanRetryPttRelease()) return;
        Action(_log, "RetryPttRelease");
        try
        {
            if (await _session.RetryPttReleaseAsync() && !_session.PttReleaseUnconfirmed)
            {
                if (_disposed) return;
                RecoveryFailed = false;
                ReleaseUnconfirmed = false;
                Reset(); // Never resume an exchange whose last send is uncertain.
                return;
            }
        }
        catch (Exception ex) { Failure(_log, "RetryPttRelease", ex); }
        if (!_disposed) RecoveryFailed = true;
    }
    [ObservableProperty] private bool _inSetup;
    [ObservableProperty] private Bitmap? _incoming;
    [ObservableProperty] private Bitmap? _outgoing;
    [NotifyPropertyChangedFor(nameof(MatchesDefault), nameof(DefaultLabel))]
    [ObservableProperty] private string _report = "";
    [ObservableProperty] private int _replyIdIndex;
    [ObservableProperty] private bool _prefillReport;
    [ObservableProperty] private IReadOnlyList<QsoLayoutChoice> _layouts = [];
    [ObservableProperty] private QsoLayoutChoice? _cqLayout;
    [ObservableProperty] private QsoLayoutChoice? _reportLayout;
    [ObservableProperty] private QsoLayoutChoice? _confirmLayout;
    [ObservableProperty] private QsoLayoutChoice? _closeLayout;
    [ObservableProperty] private QsoLayoutChoice? _finalLayout;
    [ObservableProperty] private Bitmap? _sample;
    private QsoTurn? _sampleTurn;

    public QsoTurn? Turn => _exchange?.Turn;
    public bool Active => _exchange != null;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanShowTour))]
    private bool _touring;
    public bool CanShowTour => Idle && !ShowAutoNotice && !Touring;
    public bool Idle => !Active && !InSetup;
    public bool ShowReplyId => InSetup || !Automatic && _exchange is { IsCaller: false, OurTurn: true };
    public bool NeedsReport => _exchange is { OurTurn: true, Turn: QsoTurn.Report or QsoTurn.ConfirmAndReport };
    public bool EditorEnabled => !Busy && !ReleaseUnconfirmed;
    public string? LogHint => CanLog ? T("Unsaved") : Live && CanFinish ? T("NextLog") : null;
    public string BackLabel => Live && !Completed ? T("EndQso") : T("Back");
    public bool CanFinish => !ReplyConflict && !ReleaseUnconfirmed && Turn == QsoTurn.Final73;
    public bool Completed => Turn == QsoTurn.Complete;
    public bool CanAdvance => PracticeStep && _problem == null && (_exchange?.OurTurn == false || Outgoing != null);
    public string? Problem => ReleaseUnconfirmed ? null : ReplyConflict ? RecheckMessage : InSetup && _invalidSlot is { } turn && _problem != null
        ? $"{T(turn.ToString())} · {T(_problem)}" + (_problem == "IncompleteLayout" ? $" {RequiredFields(turn)}" : "")
        : _problem != null ? T(_problem) : InSetup && HasMissingSlot ? T("Missing") : null;
    public string? Contact => _exchange is { } q
        ? T(q.IsCaller ? "Caller" : "Responder", q.Station, q.Peer ?? "—") : null;
    public string Title => _exchange is not { } q ? T(InSetup ? "Setup" : "Start") :
        Completed ? T(Live ? "ContactComplete" : "Complete") :
        PracticeStep && !q.OurTurn ? $"{(int)q.Turn + 1} / 5 · {ActionLabel} · {T(q.Turn.ToString())}" :
        T(q.OurTurn ? "MyTurn" : Reading ? "ReadTurn" : "TheirTurn", (int)q.Turn + 1, T(q.Turn.ToString()));
    public string Reports => T("Reports", _exchange?.Sent ?? "—", _exchange?.Received ?? "—");
    public string ActionLabel => T(_exchange?.OurTurn == true ? "SimulateSend" : "SimulateReceive");
    public string? OutgoingText { get; private set; }
    public bool NoIncoming => Incoming == null;
    public string EmptyCaption => T(Listening ? "NoPictures" : "NoIncoming");
    public string PreviewTitle => T(_exchange?.OurTurn == false ? "LastSent" : "Outgoing");
    public Bitmap? Preview => _exchange?.OurTurn == false ? _lastSent : Outgoing;
    public string? PreviewText => _exchange?.OurTurn == false ? _lastSentText : OutgoingText;
    public string? SampleTitle => _sampleTurn is { } turn ? T("SampleTitle", (int)turn + 1, T(turn.ToString())) : null;

    private string T(string key, params object[] args) => _strings.GetString("GuidedQso." + key, args);
    private void Refresh() => OnPropertyChanged(string.Empty);

    [RelayCommand]
    private Task SetupAsync() => RunAsync("Setup", async () =>
    {
        if (Active || Touring || PreviewAutomatic) return;
        await LoadSettingsAsync();
        var library = await _templates.ListAsync();
        if (_disposed) return;
        Layouts = [new(null, T("BuiltIn")), .. library.Select(t => new QsoLayoutChoice(t.Id, t.Name))];
        QsoLayoutChoice? Find(string? id) => Layouts.FirstOrDefault(t => t.Id == id);
        CqLayout = Find(_profile.Cq);
        ReportLayout = Find(_profile.Report);
        ConfirmLayout = Find(_profile.ConfirmAndReport);
        CloseLayout = Find(_profile.ConfirmAndClose);
        FinalLayout = Find(_profile.Final73);
        _backgrounds = new(_profile.Backgrounds ?? []);
        InSetup = true;
    });

    public string CqSlot => Slot(QsoTurn.Cq);
    public string ReportSlot => Slot(QsoTurn.Report);
    public string ConfirmSlot => Slot(QsoTurn.ConfirmAndReport);
    public string CloseSlot => Slot(QsoTurn.ConfirmAndClose);
    public string FinalSlot => Slot(QsoTurn.Final73);

    private string Slot(QsoTurn turn)
    {
        var role = turn is QsoTurn.Report or QsoTurn.ConfirmAndClose ? "Answer" : "Call";
        return $"{(int)turn + 1} · {T(role)}  /  {T(turn.ToString())}";
    }

    [RelayCommand]
    private void CancelSetup()
    {
        if (InSetup) Reset();
    }

    private bool HasMissingSlot => CqLayout == null || ReportLayout == null || ConfirmLayout == null ||
        CloseLayout == null || FinalLayout == null;

    partial void OnCqLayoutChanged(QsoLayoutChoice? value) => ClearSample();
    partial void OnReportLayoutChanged(QsoLayoutChoice? value) => ClearSample();
    partial void OnConfirmLayoutChanged(QsoLayoutChoice? value) => ClearSample();
    partial void OnCloseLayoutChanged(QsoLayoutChoice? value) => ClearSample();
    partial void OnFinalLayoutChanged(QsoLayoutChoice? value) => ClearSample();

    private void ClearSample()
    {
        _sampleTurn = _invalidSlot = null;
        Sample = null;
        OnPropertyChanged(nameof(SampleTitle));
        if (InSetup)
        {
            _problem = null;
            OnPropertyChanged(nameof(Problem));
            OnPropertyChanged(nameof(FooterProblem));
        }
    }

    private QsoLayoutChoice? Choice(QsoTurn turn) => turn switch
    {
        QsoTurn.Cq => CqLayout,
        QsoTurn.Report => ReportLayout,
        QsoTurn.ConfirmAndReport => ConfirmLayout,
        QsoTurn.ConfirmAndClose => CloseLayout,
        QsoTurn.Final73 => FinalLayout,
        _ => null,
    };

    [RelayCommand]
    private Task PreviewLayoutAsync(string slot) => RunAsync("PreviewLayout", async () =>
    {
        if (!InSetup || !Enum.TryParse<QsoTurn>(slot, out var turn)) return;
        ClearSample();
        if (Choice(turn) is not { } choice)
        {
            _problem = "Missing";
            return;
        }

        var image = await CheckLayoutAsync(turn, choice);
        if (image == null || _disposed || choice != Choice(turn)) return;
        _sampleTurn = turn;
        Sample = _tx.Blit(image);
    });

    // Show a valid on-air example for the failing slot, using the same fields as the stock card.
    private static string RequiredFields(QsoTurn turn) => string.Join(" · ",
        QsoCardLayout.BuiltIn(turn).Elements.OfType<TemplateTextElement>().Select(t => t.Content));

    private async Task<IImageSource?> CheckLayoutAsync(QsoTurn turn, QsoLayoutChoice choice, bool saving = false)
    {
        _invalidSlot = turn;
        var caller = turn is QsoTurn.Cq or QsoTurn.ConfirmAndReport or QsoTurn.Final73;
        var outgoing = ExampleCard(turn, PracticeCall, _other, caller ? "574" : "585");
        var inset = turn == QsoTurn.Cq ? null : Compose(QsoCardLayout.BuiltIn(turn - 1),
            ExampleCard(turn - 1, _other, PracticeCall, caller ? "585" : "574"));
        var layout = choice.Id == null ? QsoCardLayout.BuiltIn(turn)
            : await _templates.LoadLayoutAsync(choice.Id, 320, 256, inset);
        if (_disposed || choice != Choice(turn)) return null;
        layout = await WithBackgroundAsync(layout, turn, _backgrounds, saving);
        if (_disposed || choice != Choice(turn)) return null;
        // Only accept fields available during a real contact. Practice supplies a fictional grid.
        var image = Compose(layout, outgoing);
        if (image == null) _problem = QsoCardLayout.NeedsLiveData(layout) ? "UnavailableFields" : "IncompleteLayout";
        else _invalidSlot = null;
        return image;
    }

    [RelayCommand]
    private Task SaveSetupAsync() => RunAsync("SaveSetup", async () =>
    {
        if (!InSetup) return;
        if (HasMissingSlot || ReplyIdIndex is < 0 or > 2)
        {
            _problem = "Missing";
            return;
        }

        ClearSample();
        foreach (var turn in Enum.GetValues<QsoTurn>())
        {
            if (turn == QsoTurn.Complete) continue;
            if (Choice(turn) is not { } choice || await CheckLayoutAsync(turn, choice, saving: true) == null) return;
        }

        var profile = new GuidedQsoSettings
        {
            Cq = CqLayout?.Id, Report = ReportLayout?.Id, ConfirmAndReport = ConfirmLayout?.Id,
            ConfirmAndClose = CloseLayout?.Id, Final73 = FinalLayout?.Id,
            ReplyId = (ReplyIdentification)ReplyIdIndex,
            PrefillReport = PrefillReport,
            Backgrounds = new(_backgrounds),
        };
        await _settings.UpdateAsync(s => s.WithSection(GuidedQsoSettings.SectionKey, profile,
            GuidedQsoSettingsJsonContext.Default.GuidedQsoSettings));
        ClearSample();
        InSetup = false;
    });

    private async Task LoadSettingsAsync()
    {
        var settings = await _settings.LoadAsync();
        _station = settings.GetSection(OperatorSettings.SectionKey, OperatorSettingsJsonContext.Default.OperatorSettings) ?? new();
        _profile = settings.GetSection(GuidedQsoSettings.SectionKey, GuidedQsoSettingsJsonContext.Default.GuidedQsoSettings) ?? new();
        ReplyIdIndex = Enum.IsDefined(_profile.ReplyId) ? (int)_profile.ReplyId : 0;
        PrefillReport = _profile.PrefillReport;
        _other = PracticeCall == "DL2XYZ" ? "PA1ABC" : "DL2XYZ";
    }

    private string PracticeCall => _station.Callsign?.Trim().ToUpperInvariant() is { } call && GuidedQso.IsCall(call)
        ? call : "PA1ABC";

    [RelayCommand]
    private Task RehearseAsync(string role) => RunAsync("Rehearse", async () =>
    {
        if (Touring || PreviewAutomatic || !Idle || role is not ("Caller" or "Responder")) return;
        await LoadSettingsAsync();
        if (_disposed) return;
        _exchange = GuidedQso.Start(PracticeCall, role == "Caller");
        Report = _station.DefaultRst ?? OperatorSettings.DefaultRstFallback;
        if (!_exchange.IsCaller) ReceiveExample();
        await PrepareAsync();
    });

    private static QsoCard ExampleCard(QsoTurn turn, string from, string to, string? acknowledged) => turn switch
    {
        QsoTurn.Cq => new(turn, from, null),
        QsoTurn.Report => new(turn, from, to, "574"),
        QsoTurn.ConfirmAndReport => new(turn, from, to, "585", true, acknowledged),
        QsoTurn.ConfirmAndClose => new(turn, from, to, null, true, acknowledged),
        QsoTurn.Final73 => new(turn, from, to),
        _ => throw new ArgumentOutOfRangeException(nameof(turn)),
    };

    private void ReceiveExample()
    {
        var q = _exchange!;
        var card = ExampleCard(q.Turn, _other, q.Station, q.Sent);
        var picture = Compose(QsoCardLayout.BuiltIn(card.Turn), card) ?? throw new InvalidOperationException();
        Incoming = _rx.Blit(picture);
        _inset = picture;
        _exchange = q.Accept(card) ?? throw new InvalidOperationException();
    }

    [RelayCommand]
    private Task AdvanceAsync() => !CanAdvance ? Task.CompletedTask : RunAsync("PracticeTurn", async () =>
    {
        if (_exchange is not { } q) return;
        if (q.OurTurn)
            Sent(q, q.Prepare(Report) ?? throw new InvalidOperationException());
        else
            ReceiveExample();
        await PrepareAsync();
    });

    private void Sent(GuidedQso q, QsoCard card)
    {
        _lastSent = Outgoing;
        _lastSentText = OutgoingText;
        (_sent, _tx) = (_tx, _sent);
        _exchange = q.AfterSuccessfulSend(card);
    }

    private async Task PrepareAsync()
    {
        Revoke();
        _rendered = null;
        _layout = null;
        Outgoing = null;
        OutgoingText = null;
        if (_exchange is not { OurTurn: true } q) return;
        var id = q.Turn switch
        {
            QsoTurn.Cq => _profile.Cq,
            QsoTurn.Report => _profile.Report,
            QsoTurn.ConfirmAndReport => _profile.ConfirmAndReport,
            QsoTurn.ConfirmAndClose => _profile.ConfirmAndClose,
            QsoTurn.Final73 => _profile.Final73,
            _ => throw new InvalidOperationException(),
        };
        var layout = id == null ? QsoCardLayout.BuiltIn(q.Turn)
            : await _templates.LoadLayoutAsync(id, Width, Height, _inset);
        if (_disposed || _exchange != q) return;
        _layout = await WithBackgroundAsync(layout, q.Turn, _profile.Backgrounds, saving: false);
        if (_disposed || _exchange != q) return;
        Render();
    }

    private IImageSource? Compose(TemplateDocument layout, QsoCard card)
    {
        var filled = QsoCardLayout.Fill(layout, card, _macros, _station, peerGrid: Live || InSetup ? null : "JO62");
        if (filled == null) return null;
        if (card.From == _exchange?.Station)
            OutgoingText = string.Join(" · ", filled.Elements.OfType<TemplateTextElement>().Select(t => t.Content));
        return _preparer.ApplyTemplate(new BlankImageSource(Width, Height, new(0, 0, 0)), filled);
    }

    partial void OnReportChanged(string value)
    {
        if (NeedsReport && !_sending) Render();
    }

    private void Render()
    {
        if (_disposed || _layout == null) return;
        Revoke();
        _rendered = null;
        Outgoing = null;
        OutgoingText = null;
        _problem = null;
        try
        {
            if (_exchange?.Prepare(Report) is not { } card) _problem = Live && Report.Length == 0 ? "NoReport" : "InvalidReport";
            else if (Compose(_layout, card) is { } output)
            {
                Outgoing = _tx.Blit(output);
                _rendered = output;
            }
            else _problem = "IncompleteLayout";
        }
        catch (Exception ex)
        {
            Failure(_log, "Render", ex);
            _problem = "Error";
        }
        Refresh();
    }

    [RelayCommand]
    private void Finish()
    {
        if (_disposed || Busy || !ReplyStillValid() || !CanFinish || _exchange is not { Turn: QsoTurn.Final73 } q) return;
        Action(_log, "Finish");
        Disarm();
        ConsumePicture();
        _exchange = q.Finish();
        ClearReading();
        SelectedPicture = null;
        Revoke();
        _rendered = null;
        Outgoing = null;
        OutgoingText = null;
        _layout = null;
        _problem = null;
        Refresh();
    }

    [RelayCommand]
    private void Reset()
    {
        if (Busy || _disposed) return;
        Action(_log, "Reset");
        _exchange = null;
        ResetLive();
        _layout = null;
        _inset = null;
        Incoming = Outgoing = _lastSent = null;
        _lastSentText = null;
        ClearSample();
        OutgoingText = null;
        InSetup = false;
        _problem = null;
        Refresh();
    }

    private async Task RunAsync(string command, Func<Task> work)
    {
        if (_disposed || Busy || ReleaseUnconfirmed) return;
        Action(_log, command);
        Busy = true;
        try
        {
            _problem = null;
            await work();
        }
        catch (PttReleaseUnconfirmedException ex)
        {
            ReleaseUnconfirmed = true;
            Disarm();
            Revoke();
            Failure(_log, command, ex);
        }
        catch (Exception ex)
        {
            Disarm();
            Failure(_log, command, ex);
            _problem = ex is BackgroundLoadException ? "BackgroundError" : "Error";
        }
        finally
        {
            Busy = false;
            if (!_disposed)
            {
                Refresh();
                OpenPendingPicture();
            }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        Inbox.PictureAdded -= OnPictureAdded;
        SetPendingReply(null);
        _pendingPicture = null;
        Disarm();
        ClearReading();
        _session.PttReleaseChanged -= OnPttReleaseChanged;
        _strings.CultureChanged -= Refresh;
        _rx.Dispose();
        _tx.Dispose();
        _sent.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Guided QSO action {Command}")]
    private static partial void Action(ILogger logger, string command);

    [LoggerMessage(Level = LogLevel.Error, Message = "Guided QSO action {Command} failed")]
    private static partial void Failure(ILogger logger, string command, Exception ex);
}
