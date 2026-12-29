using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ScanlineStudio.Application;

namespace ScanlineStudio.UI.ViewModels;

public sealed partial class TxImageEditorPaneViewModel
{
    internal ReplyContact? Reply { get; private set; }
    public string? ReplyCall => _templateVariables.GetValueOrDefault("his_call")?.Trim();
    public bool HasReply => CurrentReply is not null;
    internal ReplyContact? CurrentReply => Reply is { } reply && reply.Matches(ReplyCall)
        ? reply with { Grid = _templateVariables.GetValueOrDefault("his_grid") }
        : null;

    public bool NeedsCallsign => string.IsNullOrWhiteSpace(_operatorSettings.Callsign) ||
        string.Equals(_operatorSettings.Callsign.Trim(), OperatorSettings.CallsignFallback, StringComparison.OrdinalIgnoreCase);

    public string SetCallLabel => _localization.GetString("Workflow.SetMyCall", OperatorSettings.CallsignFallback);
    public string SetCallHelp => _localization.GetString("Workflow.SetMyCallHelp", OperatorSettings.CallsignFallback);

    public string? MissingFieldNames => TemplateVariableRows.Any(row => row.IsMissing)
        ? string.Join(", ", TemplateVariableRows.Where(row => row.IsMissing).Select(row => row.Label))
        : null;

    public string? ReplyWarning
    {
        get
        {
            if (Reply is not null && !Reply.Matches(ReplyCall))
                return _localization.GetString("Workflow.CallChanged");
            if (Reply is not null && !UsesField("his_call"))
                return _localization.GetString("Workflow.NoCallField", Reply.Callsign!);
            return MissingFieldNames is { } names ? _localization.GetString("Workflow.MissingFields", names) : null;
        }
    }

    private bool UsesField(string key) => TemplateVariableRows.Any(row => row.Key == key);

    internal void PrepareReply(ReplyContact contact)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contact.Callsign);
        // The layout has not changed. Keep the rack's saved checkpoint while making
        // the contact change independently undoable, including a same-call new frame.
        PushUndoSnapshot(layoutChanged: false);
        if (!contact.Matches(ReplyCall) || (Reply is not null && !Reply.Matches(contact.Callsign)))
        {
            _templateVariables.Remove("his_grid");
            _templateVariables.Remove("rsv");
        }
        // Reopening the same reception should not discard a deliberate Gallery choice.
        if (Reply is { } previous && previous.Reception == contact.Reception && previous.Matches(contact.Callsign))
            contact = contact with { ChosenPicture = previous.ChosenPicture };
        Reply = contact;
        _templateVariables["his_call"] = contact.Callsign;
        if (!string.IsNullOrWhiteSpace(contact.Grid)) _templateVariables["his_grid"] = contact.Grid;
        TemplateVariableRows.Clear();
        ClearTemplateVariablesCommand.NotifyCanExecuteChanged();
        foreach (var text in OverlayElements.OfType<OverlayElementViewModel>()) text.NotifyResolvedTextChanged();
        RefreshOverlayElementCanvasStyles();
        RecomputePreview();
    }

    internal SentReply? CaptureReply(ReplyContact? live)
    {
        if (!UsesField("his_call")) return null;
        var contact = CurrentReply ?? (Reply is null && CurrentContactProvider is not null && live?.Matches(ReplyCall) == true ? live : null);
        return contact is null ? null : new SentReply(contact,
            UsesField("rsv") ? _templateVariables.GetValueOrDefault("rsv") : null, default);
    }

    // Reuse normal library loading, including its dirty-layout confirmation, undo and
    // generation guards. Renamed or deleted starters are never silently recreated.
    [RelayCommand]
    private async Task RecallStarterAsync(string family)
    {
        LogStarter(_logger, family);
        var names = family switch
        {
            "Picture" => new[] { "ReplyPicture" },
            "CQ" => new[] { "CqBanner", "CqClassic" },
            "73" => new[] { "SeventyThreeBanner", "SeventyThreeBig" },
            _ => new[] { "ReplyRstBanner", "ReplyBigCall" },
        };
        foreach (var name in names)
        {
            var key = "Templates.Default." + name;
            if (ReadyRack.Starters?.TryGetValue(key, out var starter) == true)
            {
                if (starter == null) continue;
                var seeded = ReadyRack.AllTemplates.FirstOrDefault(t => t.Id == starter.Id && t.Name == starter.OriginalTitle);
                if (seeded == null) continue;
                ReadyRack.LoadCommand.Execute(seeded);
                return;
            }
            var title = _localization.GetString(key);
            var alternate = _localization.GetString("Workflow.Alternate." + name);
            var row = ReadyRack.AllTemplates.FirstOrDefault(t => t.Name == title || t.Name == alternate);
            if (row is null)
            {
                // Older libraries persist the localized title. Resolve all titles for
                // this starter only on a miss, without changing or reseeding the rack.
                var titles = await _localization.GetTranslationsAsync(key);
                if (_disposed) return;
                row = ReadyRack.AllTemplates.FirstOrDefault(t => titles.Contains(t.Name));
            }
            if (row is null) continue;
            ReadyRack.LoadCommand.Execute(row);
            return;
        }
        StatusMessage = _localization.GetString("Workflow.NoStarter");
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Recall starter template family {Family}")]
    private static partial void LogStarter(ILogger logger, string family);
}
