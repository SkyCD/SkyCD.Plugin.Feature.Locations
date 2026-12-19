namespace SkyCD.Plugin.Feature.Locations.Models;

internal sealed class LocationPickerOption
{
    internal LocationPickerOption(string id, string name, ItemLocation snapshot)
    {
        Id = id;
        Name = name;
        Snapshot = snapshot;
    }

    /// <summary>The stable choice identifier.</summary>
    public string Id { get; }

    /// <summary>The display name.</summary>
    public string Name { get; }

    internal ItemLocation Snapshot { get; }
}
