using CommunityToolkit.Mvvm.Input;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Application;

namespace ScanlineStudio.UI.ViewModels;

public sealed partial class GuidedQsoPaneViewModel
{
    private readonly IGuidedPictureOcr? _ocr;
    private GuidedPicture? _pendingPicture;
    private CancellationTokenSource? _scan;
    private GuidedPictureHint? _hint;
    private string? _ocrSender;
    private string? _ocrReport;
    private bool _suggesting;

    public bool ManualPicture => Reading && _loaded is { Fsk: null, Conflict: false };
    public bool ShowPictureGuidance => Reading;
    public string RecentLabel => T(SelectedPicture != null && _pendingPicture != null ? "NewPicture" : "Recent");
    private bool _correcting;
    public bool CanLoadPicture => Listening && !Reading && SelectedPicture != null;
    public bool NeedsCorrection => Reading && OtherContact && !_correcting;
    public bool CanCorrectPicture => NeedsCorrection && _scan == null && !ReleaseUnconfirmed;
    public bool ShowPictureFields => Reading && !NeedsCorrection;
    public bool CanAcceptPicture => ShowPictureFields && _scan == null && !ReleaseUnconfirmed;
    public string IgnoreLabel => T(NeedsCorrection ? "IgnoreWait" : "IgnorePicture");

    [RelayCommand]
    private void CorrectPicture()
    {
        if (_disposed || Busy || !CanCorrectPicture) return;
        Action(_log, "CorrectPicture");
        Disarm();
        _correcting = true;
        Refresh();
    }

    public string? ReportAdvice => ReadReport && _hint is { OtherContact: false, Rapid.Report: { } a, Tesseract.Report: { } b }
        && a != b && !GuidedQso.IsReport(TheirReport.Trim()) ? T("ReportSplit", a, b) : null;

    public string? EchoAdvice => ReadAck && _exchange?.Sent is { } sent && Echo.Trim() is { Length: > 0 } echo &&
        (echo.Length >= 3 || _problem == "CheckAck") && echo != sent ? T("EchoMismatch", sent, echo) : null;

    // Present entry errors by their fields. Do not duplicate them in the footer.
    public string? FooterProblem => Reading && _problem == "CheckAck" && EchoAdvice != null ? null : Problem;

    private bool OtherContact => _hint?.OtherContact == true ||
        _loaded?.Suggested is { } call && (call == _exchange?.Station || _exchange?.Peer is { } peer && call != peer) ||
        _loaded?.CwCard is { } cw && _exchange?.Accept(cw) == null;

    public string PicturePrompt
    {
        get
        {
            if (_scan != null) return T("Scanning");
            if (OtherContact) return T("OtherContact");
            if (_loaded?.Conflict == true) return T("Conflict");
            if (_loaded?.Suggested == null)
            {
                if (_hint?.Identified != true) return T("ManualPicture");
                if (_hint.Sender == null) return T("CheckSender");
            }
            if (ReadReport && !GuidedQso.IsReport(TheirReport.Trim())) return T("OcrReport");
            if (ReadAck) return T("CheckAck");
            if (_hint is { Rapid: { } reading } && reading == _hint.Tesseract &&
                (!ReadReport || reading.Report == TheirReport.Trim())) return T("OcrMatch");
            return T("CheckSender");
        }
    }

    public string? OcrComparison => _hint is { } hint && (hint.Rapid != hint.Tesseract || hint.OtherContact)
        ? $"RapidOCR · {Describe(hint.Rapid)}     Tesseract · {Describe(hint.Tesseract)}"
        : null;

    private static string Describe(GuidedReading? reading) => reading == null ? "—" : string.Join(" · ",
        new[] { reading.Sender, reading.Recipient == null ? null : "→ " + reading.Recipient,
            reading.Report == null ? null : "RSV " + reading.Report }.Where(v => v != null));

    // Inbox notifications and continuations run on the UI dispatcher. Keep at most
    // the latest arrival while a send is completing. Never replace a chosen picture.
    private void OnPictureAdded(GuidedPicture picture)
    {
        if (!Live || picture.Sequence != _session.CurrentReceptionSequence) return;
        _pendingPicture = picture;
        OnPropertyChanged(nameof(RecentLabel));
        OpenPendingPicture();
    }

    private void OpenPendingPicture()
    {
        if (Busy || _pendingPicture == null || SelectedPicture != null) return;
        var picture = _pendingPicture;
        _pendingPicture = null;
        if (_disposed || ReleaseUnconfirmed || !Listening || _problem != null ||
            picture.Sequence != _session.CurrentReceptionSequence || !Inbox.Eligible(picture) ||
            picture.Conflict || (picture.Suggested != null && _exchange?.Peer != null && picture.Suggested != _exchange.Peer)) return;
        SelectedPicture = picture;
        _ = LoadPictureAsync();
    }

    [RelayCommand]
    private void IgnorePicture()
    {
        if (_disposed || Busy || !Reading) return;
        Action(_log, "IgnorePicture");
        SelectedPicture = null;
        OpenPendingPicture();
    }

    private bool CanScan(GuidedPicture picture) =>
        !_disposed && Reading && _loaded == picture && Inbox.Eligible(picture) &&
        !picture.Conflict;

    private async Task ScanAsync(IGuidedPictureOcr ocr, GuidedPicture picture, IImageSource image, GuidedQso exchange)
    {
        using var scan = new CancellationTokenSource();
        _scan = scan;
        try
        {
            var hint = await ocr.ReadAsync(image, exchange, scan.Token);
            if (_scan == scan) RefreshIdentity(picture);
            if (_scan == scan && CanScan(picture))
            {
                if (picture.Suggested is { } call) hint = hint?.WithDecodedSender(call);
                _correcting = false;
                _hint = hint;
                // FSK identifies a sender, not the intended recipient. A conflicting
                // picture vetoes automatic TX. OCR never supplies data for it.
                if (Automatic && (OtherContact || hint != null && hint.Rapid != hint.Tesseract)) Disarm();
                if (picture.CwCard != null) return;
                if (Automatic && picture.Fsk != null || _senderEdited || TheirReport.Length != 0) return;
                // Fill only values independently read by both engines. Still require the
                // operator to confirm this step, any R and the outgoing transmission.
                _suggesting = true;
                try
                {
                    if (picture.Suggested == null && hint?.Sender != null) SenderCall = hint.Sender;
                    if (ReadReport && hint?.Report != null) TheirReport = hint.Report;
                    _ocrSender = picture.Suggested == null ? hint?.Sender : null;
                    _ocrReport = ReadReport ? hint?.Report : null;
                }
                finally { _suggesting = false; }
            }
        }
        catch (OperationCanceledException) when (scan.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Failure(_log, "PictureOcr", ex);
        }
        finally
        {
            if (_scan == scan)
            {
                _scan = null;
                Refresh();
            }
        }
    }

    private void StopOcr()
    {
        _hint = null;
        var scan = _scan;
        _scan = null;
        scan?.Cancel();
    }

    private void ClearOcrValues()
    {
        if (_ocrSender != null) SenderCall = "";
        if (_ocrReport != null) TheirReport = "";
    }

    private void SuggestSender(string sender)
    {
        _suggesting = true;
        try
        {
            SenderCall = sender;
            _senderEdited = false;
        }
        finally { _suggesting = false; }
    }

    partial void OnEchoChanged(string value) => PictureFieldEdited();
    partial void OnConfirmedRChanged(bool value) => PictureFieldEdited();

    private void PictureFieldEdited()
    {
        if (_suggesting || !Reading) return;
        // Typing before a late FSK arrives always keeps this reply manual.
        if (ManualPicture) Disarm();
        if (_scan != null && !Automatic) StopOcr();
        if (_problem is "InvalidReport" or "CheckSender" or "CheckAck") _problem = null;
        OnPropertyChanged(nameof(Problem));
        OnPropertyChanged(nameof(FooterProblem));
        OnPropertyChanged(nameof(ReportAdvice));
        OnPropertyChanged(nameof(EchoAdvice));
        OnPropertyChanged(nameof(AcceptLabel));
        OnPropertyChanged(nameof(CanAcceptPicture));
        OnPropertyChanged(nameof(PicturePrompt));
        OnPropertyChanged(nameof(OcrComparison));
    }
}
