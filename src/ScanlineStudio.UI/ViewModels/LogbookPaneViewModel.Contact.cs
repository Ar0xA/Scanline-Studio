using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace ScanlineStudio.UI.ViewModels;

public sealed partial class LogbookPaneViewModel
{
    private ReplyContact? _draft;
    private bool _filling;
    private bool _startEdited;
    partial void OnFormStartUtcChanged(DateTimeOffset value) => _startEdited = true;
    private bool _sentEdited;
    private bool _receivedEdited;
    private bool _frequencyEdited;
    private bool _modeEdited;
    private string? _suggestedReport;

    public string? PictureStatus => _draft?.ModeId is null ? null : _localization.GetString(
        _editingReceivedImageId is not null ? "Workflow.PictureLinked"
        : _draft.Reception.Abandoned ? "Workflow.PictureAbandoned" : "Workflow.PicturePending");

    public string? FrequencySource => _draft is null || _frequencyEdited || FormFrequencyHz is null ? null
        : _localization.GetString(_draft.Reception.Picture?.FrequencyHz is null ? "Workflow.LiveFrequency" : "Workflow.FrameFrequency");

    public bool SentSuggested => _draft is not null && !_sentEdited && !string.IsNullOrWhiteSpace(FormRstSent)
        && SentReport is null;
    public bool ReceivedSuggested => _draft is not null && !_receivedEdited && !string.IsNullOrWhiteSpace(FormRstReceived)
        && _draft.Reception.ReceivedReport is null;
    private string? SentReport => _draft?.Reception.Sent is { } sent && sent.Contact.Matches(FormCallsign)
        ? sent.Report : null;

    internal async Task<bool> OpenDraftAsync(ReplyContact contact, string? defaultReport)
    {
        LogOpenDraft(_logger);
        if (_draft?.Reception == contact.Reception && string.Equals(_draft.Callsign, contact.Callsign, StringComparison.OrdinalIgnoreCase))
            return true;

        var generation = _formGeneration;
        if ((IsEditing || _startEdited || _draft is not null || !string.IsNullOrWhiteSpace(FormCallsign) ||
            FormEndUtc is not null || FormFrequencyMhzText.Length > 0 || FormMode is not null || FormSstvModeId is not null ||
            FormRstSent is not null || FormRstReceived is not null || FormName is not null || FormQth is not null ||
            FormGridSquare is not null || FormCountry is not null || FormNotes is not null || FormQslSent || FormQslReceived)
            && !await ConfirmDraftAsync("Workflow.ReplaceDraft", "Workflow.Replace")) return false;
        if (generation != _formGeneration) return false;

        var frame = contact.Reception.Picture;
        PrefillForNewEntry(contact.Callsign, contact.ModeId, contact.Started, contact.Name,
            contact.Qth, contact.Grid, frame?.FrequencyHz ?? contact.FrequencyHz, frame?.RigMode ?? contact.RigMode,
            frame?.Id, defaultReport, contact.Reception.ReceivedReport);
        _suggestedReport = defaultReport;
        _draft = contact;
        contact.Reception.Changed += RefreshDraft;
        RefreshDraft();
        return true;
    }

    private async Task<bool> ConfirmDraftAsync(string message, string action) =>
        ConfirmRequested is { } confirm && await confirm(new ConfirmActionDialogViewModel(
            _localization.GetString("Panes.RxImage.LogQso"), _localization.GetString(message),
            _localization.GetString(action), _localization.GetString("Panes.TxImageEditor.DialogCancel")));

    private void EndDraft()
    {
        if (_draft is null) return;
        _draft.Reception.Changed -= RefreshDraft;
        _draft = null;
        _sentEdited = _receivedEdited = _frequencyEdited = _modeEdited = false;
        NotifyDraft();
    }

    private void RefreshDraft()
    {
        if (_draft is null) return;
        _filling = true;
        try
        {
            var reception = _draft.Reception;
            _editingReceivedImageId = reception.Picture?.Id;
            if (!_sentEdited) FormRstSent = SentReport ?? _suggestedReport;
            if (!_receivedEdited) FormRstReceived = reception.ReceivedReport ?? _suggestedReport;
            if (!_frequencyEdited && reception.Picture?.FrequencyHz is { } frequency) FormFrequencyHz = frequency;
            if (!_modeEdited && reception.Picture?.RigMode is { } mode) FormMode = mode;
        }
        finally
        {
            _filling = false;
        }
        NotifyDraft();
    }

    private void NotifyDraft()
    {
        OnPropertyChanged(nameof(PictureStatus));
        OnPropertyChanged(nameof(SentSuggested));
        OnPropertyChanged(nameof(ReceivedSuggested));
        OnPropertyChanged(nameof(FrequencySource));
    }

    partial void OnFormRstSentChanged(string? value)
    {
        if (_draft is not null && !_filling) _sentEdited = true;
        OnPropertyChanged(nameof(SentSuggested));
    }

    partial void OnFormRstReceivedChanged(string? value)
    {
        if (_draft is not null && !_filling) _receivedEdited = true;
        OnPropertyChanged(nameof(ReceivedSuggested));
    }

    partial void OnFormCallsignChanged(string? value) => RefreshDraft();
    partial void OnFormModeChanged(ScanlineStudio.Abstractions.Radio.RadioMode? value)
    {
        if (_draft is not null && !_filling) _modeEdited = true;
    }

    [RelayCommand]
    private void EndNow()
    {
        LogEndNow(_logger);
        FormEndUtc = DateTimeOffset.UtcNow;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Open contact log draft")]
    private static partial void LogOpenDraft(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Set QSO end time to current UTC")]
    private static partial void LogEndNow(ILogger logger);
}
