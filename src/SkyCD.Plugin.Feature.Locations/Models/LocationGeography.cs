namespace SkyCD.Plugin.Feature.Locations.Models;

/// <summary>Optional details for a real-world storage location.</summary>
public sealed record LocationGeography(string? Address, double? Latitude, double? Longitude)
{
    public string? CountryCode { get; init; }
    public string? City { get; init; }
    public string? Floor { get; init; }
    public string? Unit { get; init; }

    public static bool HasValidCoordinates(double? latitude, double? longitude) =>
        latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180;
}
