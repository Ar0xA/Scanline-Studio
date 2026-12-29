using System.Text.Json.Serialization;

namespace ScanlineStudio.UI.Settings;

public enum ReplyIdentification { Fsk, Cw, Both }

public sealed record GuidedQsoSettings
{
    public const string SectionKey = "GuidedQso";
    public ReplyIdentification ReplyId { get; init; }
    public bool PrefillReport { get; init; }
    public string? Cq { get; init; }
    public string? Report { get; init; }
    public string? ConfirmAndReport { get; init; }
    public string? ConfirmAndClose { get; init; }
    public string? Final73 { get; init; }
    public Dictionary<string, string[]> Backgrounds { get; init; } = [];
}

[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(GuidedQsoSettings))]
public sealed partial class GuidedQsoSettingsJsonContext : JsonSerializerContext;
