using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.Locations.Models;

/// <summary>One catalog location and the number of entries whose effective location it is.</summary>
public sealed class LocationRow(string id, string name, int usageCount)
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public int UsageCount { get; } = usageCount;
    public string UsageText => LocationsKeys.Text.Format(LocationsKeys.UsageCount, UsageCount);
}
