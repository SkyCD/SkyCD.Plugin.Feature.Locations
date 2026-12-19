using System;
using System.Collections.Generic;

namespace SkyCD.Plugin.Feature.Locations.Models;

/// <summary>A catalog-scoped location definition used by item assignments and catalog metadata.</summary>
internal sealed record LocationDefinition
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public bool IsGeographic { get; init; }
    public string? Address { get; init; }
    public string? CountryCode { get; init; }
    public string? City { get; init; }
    public string? Floor { get; init; }
    public string? Unit { get; init; }
    public double? Latitude { get; init; }
    public double? Longitude { get; init; }

    internal ItemLocation ToItemLocation() => new()
    {
        SourceId = Id,
        Name = Name,
        IsGeographic = IsGeographic,
        Address = Address,
        CountryCode = CountryCode,
        City = City,
        Floor = Floor,
        Unit = Unit,
        Latitude = Latitude,
        Longitude = Longitude
    };

    internal object ToMetadata() => new
    {
        id = Id,
        name = Name,
        isGeographic = IsGeographic,
        address = Address,
        countryCode = CountryCode,
        city = City,
        floor = Floor,
        unit = Unit,
        latitude = Latitude,
        longitude = Longitude
    };
}
