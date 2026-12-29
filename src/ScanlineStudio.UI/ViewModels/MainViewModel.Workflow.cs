using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.Application;
using ScanlineStudio.UI.Settings;

namespace ScanlineStudio.UI.ViewModels;

public partial class MainViewModel
{
    private (string? Backend, string? Method) _keying;

    internal string StopLabel => _localization.GetString("RadioStatus.StopTx");

    public bool NeedsCallsign => ActiveEditor is null && string.IsNullOrWhiteSpace(Callsign);
    public string KeyingDisplay => _keying switch
    {
        ("none", _) => _localization.GetString("Workflow.NoKeying"),
        ("hamlib", "None") => _localization.GetString("Workflow.Vox"),
        ("hamlib", "RTS" or "DTR") => _localization.GetString("Workflow.Keying", _keying.Method),
        ("hamlib", "RIG") => _localization.GetString("Workflow.Keying", _localization.GetString("Options.Radio.Hamlib.PttMethod.Cat")),
        ("flrig" or "rigctld" or "omnirig", _) => _localization.GetString("Workflow.Keying", _keying.Backend),
        _ => _localization.GetString("Workflow.CheckKeying"),
    };

    private void ConnectWorkflow()
    {
        RxImage.GuidedInbox = TxControls.GuidedQso.Inbox;
        TxControls.GuidedQso.Keying = () => KeyingDisplay;
        TxControls.GuidedQso.OpenLog = async contact =>
        {
            if (!await Logbook.OpenDraftAsync(contact, null)) return false;
            SelectedTabIndex = LogbookTabIndex;
            return true;
        };
        RxImage.PropertyChanged += OnReceptionChanged;
        RxHistory.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RxHistory.SelectedEntry)) NotifyPictureActions();
        };
        SyncReceiverStatus();
        RxImage.LogQsoRequested += () => OpenRxLogCommand.Execute(null);
        TxControls.LiveContact = CaptureContact;
        TxControls.CurrentContactRequested = () =>
            (RxImage.OverrideCallsign, RxImage.LookupMatchesCall ? RxImage.LookupGrid : null);
        TxControls.ReplySent += _ => OnPropertyChanged(nameof(ReplyStatus));
    }

    private void OnReceptionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RxImage.IsAutoDetectPaused) or nameof(RxImage.HeldMode))
            SyncReceiverStatus();
        if (e.PropertyName is nameof(RxImage.Progress) or nameof(RxImage.DetectedMode))
            UpdateCountdown();
        if (e.PropertyName == nameof(RxImage.Reception)) NotifyPictureActions();
        if (e.PropertyName == nameof(RxImage.OverrideCallsign))
            PrepareReplyCommand.NotifyCanExecuteChanged();
    }

    private void SyncReceiverStatus()
    {
        RadioStatus.SearchPaused = RxImage.IsAutoDetectPaused;
        RadioStatus.HeldModeName = RxImage.HeldMode is { } held ? QuickModeShortNames.GetShortName(held) : null;
        UpdateCountdown();
    }

    private void UpdateCountdown()
    {
        if (RxImage.IsAutoDetectPaused || RxImage.Progress is not { } progress || progress is < 0 or >= 1
            || RxImage.DetectedMode is not { } mode)
        {
            RadioStatus.RxCountdown = null;
            return;
        }

        var seconds = (int)Math.Ceiling((1 - progress) * TxControlsPaneViewModel.GetFrameSeconds(mode));
        RadioStatus.RxCountdown = _localization.GetString("Workflow.RxCountdown",
            QuickModeShortNames.GetShortName(mode), seconds / 60, seconds % 60);
    }

    partial void OnActiveEditorChanged(TxImageEditorPaneViewModel? oldValue, TxImageEditorPaneViewModel? newValue)
    {
        OnPropertyChanged(nameof(NeedsCallsign));
        if (oldValue is not null) oldValue.PropertyChanged -= OnReplyChanged;
        if (newValue is not null) newValue.PropertyChanged += OnReplyChanged;
        NotifyReplyChanged();
    }

    private void OnReplyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TxImageEditorPaneViewModel.ReplyCall)) NotifyReplyChanged();
    }

    private void NotifyReplyChanged()
    {
        OnPropertyChanged(nameof(ReplyStatus));
        PrepareReplyCommand.NotifyCanExecuteChanged();
        OpenReplyLogCommand.NotifyCanExecuteChanged();
        NotifyPictureActions();
    }

    public string? ReplyStatus
    {
        get
        {
            if (ActiveEditor?.CurrentReply is not { } contact) return null;
            return contact.Reception.Sent is { } sent && sent.Contact.Matches(contact.Callsign)
                ? _localization.GetString("Workflow.Sent", contact.Callsign!, sent.SentAt.UtcDateTime)
                : _localization.GetString("Workflow.ReplyTo", contact.Callsign!);
        }
    }

    private ReplyContact CaptureContact() => new(RxImage.Reception, RxImage.OverrideCallsign?.Trim(),
        RxImage.LookupMatchesCall ? RxImage.LookupGrid : null,
        RxImage.LookupMatchesCall ? RxImage.LookupName : null,
        RxImage.LookupMatchesCall ? RxImage.LookupQth : null, RxImage.DetectedMode?.Id,
        RxImage.StartedAt ?? DateTimeOffset.UtcNow, RadioStatus.CurrentFrequencyHz, RadioStatus.CurrentRadioModeOrNull);

    private bool CanPrepareReply() => ActiveEditor is not null && !string.IsNullOrWhiteSpace(RxImage.OverrideCallsign);

    [RelayCommand(CanExecute = nameof(CanPrepareReply))]
    private async Task PrepareReplyAsync()
    {
        LogWorkflow(_logger, "PrepareReply");
        if (ActiveEditor is not { } editor || !CanPrepareReply()) return;
        var contact = CaptureContact();
        try
        {
            if (editor.ReplyCall is { Length: > 0 } previous && !contact.Matches(previous))
            {
                if (Logbook.ConfirmRequested is not { } confirm || !await confirm(new ConfirmActionDialogViewModel(
                    _localization.GetString("Workflow.PrepareReply"),
                    _localization.GetString("Workflow.ReplaceStation", previous, contact.Callsign!),
                    _localization.GetString("Workflow.Replace"),
                    _localization.GetString("Panes.TxImageEditor.DialogCancel")))) return;
                if (ActiveEditor != editor || editor.ReplyCall != previous) return;
            }

            editor.PrepareReply(contact);
            SelectedTabIndex = TransmitTabIndex;
        }
        catch (Exception ex)
        {
            LogWorkflowFailure(_logger, ex);
        }
    }

    [RelayCommand]
    private Task OpenRxLogAsync() => OpenContactLogAsync(CaptureContact());

    private bool CanOpenReplyLog() => ActiveEditor?.HasReply == true;

    [RelayCommand(CanExecute = nameof(CanOpenReplyLog))]
    private Task OpenReplyLogAsync() => ActiveEditor?.CurrentReply is { } contact
        ? OpenContactLogAsync(contact) : Task.CompletedTask;

    private async Task OpenContactLogAsync(ReplyContact contact)
    {
        try
        {
            if (await Logbook.OpenDraftAsync(contact, DefaultRst ?? OperatorSettings.DefaultRstFallback))
                SelectedTabIndex = LogbookTabIndex;
        }
        catch (Exception ex)
        {
            LogWorkflowFailure(_logger, ex);
        }
    }

    [RelayCommand]
    private void ResumeSearch()
    {
        LogWorkflow(_logger, "ResumeSearch");
        RxImage.IsAutoDetectPaused = false;
    }

    [RelayCommand]
    private void ViewReceive()
    {
        LogWorkflow(_logger, "ViewReceive");
        SelectedTabIndex = 0;
    }

    private void NotifyPictureActions()
    {
        InsertReceptionCommand.NotifyCanExecuteChanged();
        InsertGalleryImageCommand.NotifyCanExecuteChanged();
        UseGalleryPictureCommand.NotifyCanExecuteChanged();
    }

    private bool CanInsertReception() => ActiveEditor is not null && RxImage.Reception.Picture is not null;
    private bool CanInsertGallery() => ActiveEditor is not null && RxHistory.SelectedEntry is not null;
    private bool CanUseGalleryPicture() => ActiveEditor?.HasReply == true &&
        RxHistory.SelectedEntry?.Entry.DecodeState == ReceiveDecodeState.Completed;

    [RelayCommand(CanExecute = nameof(CanInsertReception))]
    private Task InsertReceptionAsync() => InsertPictureAsync(RxImage.Reception.Picture);

    [RelayCommand(CanExecute = nameof(CanInsertGallery))]
    private Task InsertGalleryImageAsync() => InsertPictureAsync(RxHistory.SelectedEntry?.Entry);

    private async Task InsertPictureAsync(ReceiveHistoryEntry? entry)
    {
        LogWorkflow(_logger, "InsertPicture");
        if (ActiveEditor is not { } editor || entry is null) return;
        await editor.AddImageFromRxHistoryCommand.ExecuteAsync(new TxImageEditorPaneViewModel.RxHistoryPickerEntry(
            entry.Id, entry.ReceivedAt, entry.FilePath, null, null));
        if (ActiveEditor == editor) SelectedTabIndex = TransmitTabIndex;
    }

    [RelayCommand(CanExecute = nameof(CanUseGalleryPicture))]
    private void UseGalleryPicture()
    {
        LogWorkflow(_logger, "UseGalleryPicture");
        if (!CanUseGalleryPicture()) return;
        ActiveEditor!.UseReplyPicture(RxHistory.SelectedEntry!.Entry);
        SelectedTabIndex = TransmitTabIndex;
    }

    [RelayCommand]
    private void ChooseReplyPicture()
    {
        LogWorkflow(_logger, "ChooseReplyPicture");
        SelectedTabIndex = GalleryTabIndex;
    }

    [RelayCommand]
    private void OpenAudioSettings()
    {
        Log.OpenOptionsInvoked(_logger);
        if (OptionsRequested is not { } handler) return;
        var options = CreateOptionsViewModel();
        options.SelectedTabIndex = OptionsWindowViewModel.AudioTabIndex;
        handler(options);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Operator action {Action}")]
    private static partial void LogWorkflow(ILogger logger, string action);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not open reply or log draft")]
    private static partial void LogWorkflowFailure(ILogger logger, Exception ex);
}
