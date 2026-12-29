using System.Text.Json.Serialization;
using ScanlineStudio.Settings;

namespace ScanlineStudio.UI.Settings;

public sealed record TourSettings
{
    public const string SectionKey = "TabTours";
    public Dictionary<string, bool> NextVisit { get; init; } = [];

    public static TourSettings Load(AppSettings settings)
    {
        var saved = settings.GetSection(SectionKey, TourSettingsJsonContext.Default.TourSettings) ?? new();
        return saved.WithFirstVisitDefault(settings);
    }

    public TourSettings WithFirstVisitDefault(AppSettings settings)
    {
        // Earlier profiles can have other reminders but no Receive preference.
        var defaults = NextVisit?.ContainsKey("Receive") == true ? this : With("Receive", true);
        if (defaults.NextVisit.ContainsKey("GuidedQso")) return defaults;
        settings.TryReadSection("GuidedQsoTourSeen", GuidedQsoSettingsJsonContext.Default.Boolean, out var seen, out _);
        return defaults.With("GuidedQso", !settings.Sections.ContainsKey(GuidedQsoSettings.SectionKey)
            && !seen);
    }

    public TourSettings With(string tab, bool enabled) =>
        new() { NextVisit = new Dictionary<string, bool>(NextVisit ?? []) { [tab] = enabled } };
}

[JsonSerializable(typeof(TourSettings))]
public sealed partial class TourSettingsJsonContext : JsonSerializerContext;
