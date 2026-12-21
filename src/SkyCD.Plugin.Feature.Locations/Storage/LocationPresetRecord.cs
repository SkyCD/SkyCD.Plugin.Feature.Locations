using SkyCD.SDK.Database.Collections;

namespace SkyCD.Plugin.Feature.Locations.Storage;

internal sealed class LocationPresetRecord : IModel<string>
{
    public string Id { get; init; } = string.Empty;
    public string? Name { get; init; }
    public string? Address { get; init; }
    public double? Latitude { get; init; }
    public double? Longitude { get; init; }
    public string? CountryCode { get; init; }
    public string? City { get; init; }
    public string? Floor { get; init; }
    public string? Unit { get; init; }
}
