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

/// <summary>One station, one exchange. Rehearsals operate only on local images. No radio,
/// session or logbook commands are available to the simulator.</summary>
public sealed partial class GuidedQsoPaneViewModel : ViewModelBase, IDisposable
{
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

    public GuidedQsoPaneViewModel(ISettingsStore settings, ITemplateStore templates, ITransmitImagePreparer preparer,
        IMacroTextResolver macros, ILocalizationService strings, ILogger logger)
    {
        _settings = settings;
        _templates = templates;
        _preparer = preparer;
        _macros = macros;
        _strings = strings;
        _log = logger;
        _strings.CultureChanged += Refresh;
    }

    [ObservableProperty] private bool _busy;
    [ObservableProperty] private bool _inSetup;
    [ObservableProperty] private Bitmap? _incoming;
    [ObservableProperty] private Bitmap? _outgoing;
    [ObservableProperty] private string _report = "";
    [ObservableProperty] private int _replyIdIndex;
    [ObservableProperty] private IReadOnlyList<QsoLayoutChoice> _layouts = [];
    [ObservableProperty] private QsoLayoutChoice? _cqLayout;
    [ObservableProperty] private QsoLayoutChoice? _reportLayout;
    [ObservableProperty] private QsoLayoutChoice? _confirmLayout;
    [ObservableProperty] private QsoLayoutChoice? _closeLayout;
    [ObservableProperty] private QsoLayoutChoice? _finalLayout;

    public QsoTurn? Turn => _exchange?.Turn;
    public bool Active => _exchange != null;
    public bool Idle => !Active && !InSetup;
    public bool ShowReplyId => InSetup || _exchange is { IsCaller: false, OurTurn: true };
    public bool NeedsReport => _exchange is { OurTurn: true, Turn: QsoTurn.Report or QsoTurn.ConfirmAndReport };
    public bool CanFinish => Turn == QsoTurn.Final73;
    public bool Completed => Turn == QsoTurn.Complete;
    public bool CanAdvance => Active && !Completed && _problem == null && (_exchange?.OurTurn == false || Outgoing != null);
    public string? Problem => _problem == null ? null : T(_problem);
    public string? Contact => _exchange is { } q
        ? T(q.IsCaller ? "Caller" : "Responder", q.Station, q.Peer ?? "—") : null;
    public string Title => _exchange is not { } q ? T(InSetup ? "Setup" : "Start") :
        Completed ? T("Complete") : T(q.OurTurn ? "MyTurn" : "TheirTurn", (int)q.Turn + 1, T(q.Turn.ToString()));
    public string Reports => T("Reports", _exchange?.Sent ?? "—", _exchange?.Received ?? "—");
    public string ActionLabel => T(_exchange?.OurTurn == true ? "SimulateSend" : "SimulateReceive");
    public string? OutgoingText { get; private set; }
    public bool NoIncoming => Incoming == null;
    public string PreviewTitle => T(_exchange?.OurTurn == false ? "LastSent" : "Outgoing");
    public Bitmap? Preview => _exchange?.OurTurn == false ? _lastSent : Outgoing;
    public string? PreviewText => _exchange?.OurTurn == false ? _lastSentText : OutgoingText;

    private string T(string key, params object[] args) => _strings.GetString("GuidedQso." + key, args);
    private void Refresh() => OnPropertyChanged(string.Empty);

    [RelayCommand]
    private Task SetupAsync() => RunAsync("Setup", async () =>
    {
        if (Active) return;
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
        InSetup = true;
        if (HasMissingSlot) _problem = "Missing";
    });

    private bool HasMissingSlot => CqLayout == null || ReportLayout == null || ConfirmLayout == null ||
        CloseLayout == null || FinalLayout == null;

    [RelayCommand]
    private Task SaveSetupAsync() => RunAsync("SaveSetup", async () =>
    {
        if (!InSetup) return;
        if (HasMissingSlot || ReplyIdIndex is < 0 or > 2)
        {
            _problem = "Missing";
            return;
        }

        var profile = new GuidedQsoSettings
        {
            Cq = CqLayout?.Id, Report = ReportLayout?.Id, ConfirmAndReport = ConfirmLayout?.Id,
            ConfirmAndClose = CloseLayout?.Id, Final73 = FinalLayout?.Id,
            ReplyId = (ReplyIdentification)ReplyIdIndex,
        };
        await _settings.UpdateAsync(s => s.WithSection(GuidedQsoSettings.SectionKey, profile,
            GuidedQsoSettingsJsonContext.Default.GuidedQsoSettings));
        InSetup = false;
    });

    private async Task LoadSettingsAsync()
    {
        var settings = await _settings.LoadAsync();
        _station = settings.GetSection(OperatorSettings.SectionKey, OperatorSettingsJsonContext.Default.OperatorSettings) ?? new();
        _profile = settings.GetSection(GuidedQsoSettings.SectionKey, GuidedQsoSettingsJsonContext.Default.GuidedQsoSettings) ?? new();
        ReplyIdIndex = Enum.IsDefined(_profile.ReplyId) ? (int)_profile.ReplyId : 0;
    }

    [RelayCommand]
    private Task RehearseAsync(string role) => RunAsync("Rehearse", async () =>
    {
        if (!Idle || role is not ("Caller" or "Responder")) return;
        await LoadSettingsAsync();
        if (_disposed) return;
        var own = _station.Callsign?.Trim().ToUpperInvariant();
        if (own == null || !GuidedQso.IsCall(own)) own = "PA1ABC";
        _other = own == "DL2XYZ" ? "PA1ABC" : "DL2XYZ";
        _exchange = GuidedQso.Start(own, role == "Caller");
        Report = _station.DefaultRst ?? OperatorSettings.DefaultRstFallback;
        if (!_exchange.IsCaller) ReceiveExample();
        await PrepareAsync();
    });

    private void ReceiveExample()
    {
        var q = _exchange!;
        var card = q.Turn switch
        {
            QsoTurn.Cq => new QsoCard(q.Turn, _other, null),
            QsoTurn.Report => new QsoCard(q.Turn, _other, q.Station, "574"),
            QsoTurn.ConfirmAndReport => new QsoCard(q.Turn, _other, q.Station, "585", true, q.Sent),
            QsoTurn.ConfirmAndClose => new QsoCard(q.Turn, _other, q.Station, null, true, q.Sent),
            QsoTurn.Final73 => new QsoCard(q.Turn, _other, q.Station),
            _ => throw new InvalidOperationException(),
        };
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
        {
            _lastSent = Outgoing;
            _lastSentText = OutgoingText;
            (_sent, _tx) = (_tx, _sent);
            _exchange = q.AfterSuccessfulSend(q.Prepare(Report) ?? throw new InvalidOperationException());
        }
        else
            ReceiveExample();
        await PrepareAsync();
    });

    private async Task PrepareAsync()
    {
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
            : await _templates.LoadLayoutAsync(id, 320, 256, _inset);
        if (_disposed || _exchange != q) return;
        _layout = layout;
        Render();
    }

    private IImageSource? Compose(TemplateDocument layout, QsoCard card)
    {
        var filled = QsoCardLayout.Fill(layout, card, _macros, _station, peerGrid: "JO62");
        if (filled == null) return null;
        if (card.From == _exchange?.Station)
            OutgoingText = string.Join(" · ", filled.Elements.OfType<TemplateTextElement>().Select(t => t.Content));
        return _preparer.ApplyTemplate(new BlankImageSource(320, 256, new(0, 0, 0)), filled);
    }

    partial void OnReportChanged(string value)
    {
        if (!Busy && NeedsReport) Render();
    }

    private void Render()
    {
        if (_disposed || _layout == null) return;
        Outgoing = null;
        OutgoingText = null;
        _problem = null;
        try
        {
            if (_exchange?.Prepare(Report) is not { } card) _problem = "InvalidReport";
            else if (Compose(_layout, card) is { } output) Outgoing = _tx.Blit(output);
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
        if (Busy || _exchange is not { CanFinish: true } q) return;
        Action(_log, "Finish");
        _exchange = q.Finish();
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
        _layout = null;
        _inset = null;
        Incoming = Outgoing = _lastSent = null;
        _lastSentText = null;
        OutgoingText = null;
        InSetup = false;
        _problem = null;
        Refresh();
    }

    private async Task RunAsync(string command, Func<Task> work)
    {
        if (_disposed || Busy) return;
        Action(_log, command);
        Busy = true;
        try
        {
            _problem = null;
            await work();
        }
        catch (Exception ex)
        {
            Failure(_log, command, ex);
            _problem = "Error";
        }
        finally
        {
            Busy = false;
            if (!_disposed) Refresh();
        }
    }

    public void Dispose()
    {
        _disposed = true;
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
