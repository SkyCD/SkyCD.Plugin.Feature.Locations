namespace SkyCD.Plugin.Feature.Locations.Models;

/// <summary>A reusable location preset listed in Options.</summary>
public sealed class LocationRow(string id, string name)
{
    public string Id { get; } = id;
    public string Name { get; } = name;
}
