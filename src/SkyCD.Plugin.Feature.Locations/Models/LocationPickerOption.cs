
namespace SkyCD.Plugin.Feature.Locations.Models;

/// <summary>A location choice offered by the assignment picker.</summary>
public sealed class LocationPickerOption
{
    internal LocationPickerOption(string id, string name, LocationDefinition? definition = null,
        StoredLocation? preset = null)
    {
        Id = id;
        Name = name;
        Definition = definition;
        Preset = preset;
    }

    /// <summary>The stable choice identifier.</summary>
    public string Id { get; }

    /// <summary>The display name.</summary>
    public string Name { get; }

    internal LocationDefinition? Definition { get; }

    internal StoredLocation? Preset { get; }
}
