using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ScanlineStudio.Abstractions.Imaging;
using ScanlineStudio.UI.Imaging;

namespace ScanlineStudio.UI.ViewModels;

public sealed partial class TxImageEditorPaneViewModel
{
    // Canvas-only guide. Neither saved templates nor transmitted pixels include it.
    internal static readonly IImageSource EmptyReplySource = new BlankImageSource(5, 4, BlankImageSource.DefaultColor);
    internal IEnumerable<ITemplateElementViewModel> OutputElements =>
        OverlayElements.Where(e => e is not ImageElementViewModel { EmptyFrame: true });

    private ContactReception? _observedReception;
    private ReceiveHistoryEntry? _requestedPicture;
    private int _pictureGeneration;
    private IImageSource? _resolvedPicture;
    private int _naturalWidth;
    private int _naturalHeight;
    private bool _pictureFailed;
    private bool CanRenderPicture() => !LoadingReplyPicture;

    private void NotifyPictureAvailability()
    {
        NotifyTransmitAvailabilityChanged();
        ExportOutgoingCommand.NotifyCanExecuteChanged();
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private bool LoadingReplyPicture => _requestedPicture is not null && _resolvedPicture is null && !_pictureFailed;
    public bool HasReplyFrame { get; private set; }

    public string? ReplyPictureStatus
    {
        get
        {
            if (!HasReplyFrame) return null;
            if (CurrentReply is not { } contact) return _localization.GetString("Workflow.ChoosePicture");
            if (_pictureFailed) return _localization.GetString("Workflow.PictureFailure");
            if (_requestedPicture is not { } entry || LoadingReplyPicture)
                return _localization.GetString(!LoadingReplyPicture && contact.Reception.Abandoned
                    ? "Workflow.PictureAbandoned" : "Workflow.PicturePending");
            var mismatch = !string.IsNullOrWhiteSpace(entry.DecodedCallsign) && !contact.Matches(entry.DecodedCallsign);
            return _localization.GetString(mismatch ? "Workflow.PictureMismatch" : "Workflow.PictureChosen",
                entry.DecodedCallsign ?? entry.ModeId, entry.ReceivedAt.UtcDateTime);
        }
    }

    [RelayCommand]
    private void AddReplyFrame()
    {
        LogPictureAction(_logger, "Add");
        PushUndoSnapshot();
        AddFrameCore();
        RecomputePreview();
    }

    private void AddFrameCore()
    {
        var frame = CreateImageElement(NewImageElementDefaults(EmptyReplySource, new(ImageSourceKind.ReplyPicture, null)) with
        {
            X = CropRect.X + CropRect.Width * 0.5, Y = CropRect.Y + CropRect.Height * 0.5,
            Width = CropRect.Width * 0.35, Height = CropRect.Height * 0.35, Z = NextZ(),
        });
        OverlayElements.Add(frame);
        SelectedOverlayElement = frame;
    }

    private bool CanMakeReplyFrame() => SelectedImageElement is { Locked: false, IsBackground: false, IsReplyPicture: false };

    [RelayCommand(CanExecute = nameof(CanMakeReplyFrame))]
    private void MakeReplyFrame()
    {
        if (!CanMakeReplyFrame() || SelectedImageElement is not { } image) return;
        var index = OverlayElements.IndexOf(image);
        if (index < 0) return;
        LogPictureAction(_logger, "Convert");
        var raw = (RawImageElementSnapshot)image.ToSnapshot();
        var replacement = CreateImageElement(raw with { Source = EmptyReplySource, Origin = new(ImageSourceKind.ReplyPicture, null) });
        PushUndoSnapshot();
        image.PropertyChanged -= OnOverlayElementPropertyChanged;
        OverlayElements[index] = replacement;
        SelectedOverlayElement = replacement;
        image.Dispose();
        RecomputePreview();
    }

    internal void UseReplyPicture(ReceiveHistoryEntry entry)
    {
        if (CurrentReply is not { } contact || entry.DecodeState != ReceiveDecodeState.Completed) return;
        LogPictureAction(_logger, "Choose");
        var add = !HasReplyFrame;
        PushUndoSnapshot(layoutChanged: add);
        Reply = contact with { ChosenPicture = entry };
        if (add) AddFrameCore();
        if (_pictureFailed) _requestedPicture = null;
        RecomputePreview();
    }

    private void OnReplyPictureChanged()
    {
        if (!_disposed && HasReplyFrame) RecomputePreview();
    }

    // Runs on the UI dispatcher after template/field edits, recall and undo. A late save
    // can fill only this reception. Reports and TX-complete events reuse its loaded pixels.
    private void SyncReplyPicture()
    {
        var hasFrame = OverlayElements.OfType<ImageElementViewModel>().Any(i => i.IsReplyPicture);
        if (!hasFrame && !HasReplyFrame) return;
        if (hasFrame != HasReplyFrame)
        {
            HasReplyFrame = hasFrame;
            OnPropertyChanged(nameof(HasReplyFrame));
        }
        var contact = hasFrame ? CurrentReply : null;
        if (_observedReception != contact?.Reception)
        {
            if (_observedReception is not null) _observedReception.Changed -= OnReplyPictureChanged;
            _observedReception = contact?.Reception;
            if (_observedReception is not null) _observedReception.Changed += OnReplyPictureChanged;
        }

        var desired = contact?.ChosenPicture ?? contact?.Reception.Picture;
        if (_requestedPicture != desired)
        {
            _requestedPicture = desired;
            _resolvedPicture = null;
            _pictureFailed = false;
            _naturalWidth = _naturalHeight = 0;
            _pictureGeneration++;
            if (desired is not null) _ = LoadReplyPictureAsync(desired, _pictureGeneration);
            NotifyPictureAvailability();
        }

        var source = _resolvedPicture ?? EmptyReplySource;
        var suspended = _suspendPreview;
        _suspendPreview = true;
        try
        {
            foreach (var frame in OverlayElements.OfType<ImageElementViewModel>())
            {
                if (!frame.IsReplyPicture) continue;
                frame.Source = source;
                frame.NaturalPixelWidth = _naturalWidth;
                frame.NaturalPixelHeight = _naturalHeight;
            }
        }
        finally
        {
            _suspendPreview = suspended;
        }

        ResetImageElementToOriginalSizeCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(ReplyPictureStatus));
    }

    private async Task LoadReplyPictureAsync(ReceiveHistoryEntry entry, int generation)
    {
        LogPictureAction(_logger, "Load");
        try
        {
            var loaded = await _imageFileLoader.LoadOriginalAsync(entry.FilePath);
            if (_disposed || generation != _pictureGeneration) return;
            _resolvedPicture = DownsampleToBudget(loaded, (int)(WorkingCopyWidth * WorkingCopyScaleFactor),
                (int)(WorkingCopyHeight * WorkingCopyScaleFactor), _preparer);
            _naturalWidth = loaded.Width;
            _naturalHeight = loaded.Height;
        }
        catch (Exception ex)
        {
            if (_disposed || generation != _pictureGeneration) return;
            LogPictureFailed(_logger, ex);
            _pictureFailed = true;
        }
        NotifyPictureAvailability();
        RecomputePreview();
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Reply picture action {Action}")]
    private static partial void LogPictureAction(ILogger logger, string action);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Cannot load reply picture")]
    private static partial void LogPictureFailed(ILogger logger, Exception ex);
}
