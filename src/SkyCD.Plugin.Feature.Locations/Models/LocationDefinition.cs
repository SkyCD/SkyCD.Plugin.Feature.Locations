using System;
using System.Collections.Generic;
using System.Text.Json;
using SkyCD.Plugin.Feature.Locations.Exceptions;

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

    internal static IReadOnlyList<LocationDefinition>? ParseMetadata(JsonElement section)
    {
        if (section.ValueKind == JsonValueKind.Null || section.ValueKind != JsonValueKind.Array)
        {
            throw new LocationImportException();
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<LocationDefinition>();
        foreach (var item in section.EnumerateArray())
        {
            var location = ParseMetadataItem(item);
            if (location is null || !ids.Add(location.Id) || !names.Add(location.Name))
            {
                throw new LocationImportException();
            }

            result.Add(location);
        }

        return result;
    }

    private static LocationDefinition? ParseMetadataItem(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object ||
            !TryReadString(item, "id", required: true, out var id) ||
            !TryReadString(item, "name", required: true, out var name) ||
            !TryReadBoolean(item, "isGeographic", out var isGeographic) ||
            !TryReadString(item, "address", required: false, out var address) ||
            !TryReadString(item, "countryCode", required: false, out var countryCode) ||
            !TryReadString(item, "city", required: false, out var city) ||
            !TryReadString(item, "floor", required: false, out var floor) ||
            !TryReadString(item, "unit", required: false, out var unit) ||
            !TryReadDouble(item, "latitude", out var latitude) ||
            !TryReadDouble(item, "longitude", out var longitude))
        {
            return null;
        }

        if (!LocationDefinitionFactory.IsValidId(id) || string.IsNullOrWhiteSpace(name) ||
            ((latitude.HasValue || longitude.HasValue) &&
             !LocationGeography.HasValidCoordinates(latitude, longitude)))
        {
            return null;
        }

        return new LocationDefinition
        {
            Id = id!,
            Name = name!.Trim(),
            IsGeographic = isGeographic ?? false,
            Address = address,
            CountryCode = countryCode,
            City = city,
            Floor = floor,
            Unit = unit,
            Latitude = latitude,
            Longitude = longitude
        };
    }

    private static bool TryReadString(JsonElement item, string key, bool required, out string? value)
    {
        value = null;
        if (!TryGetProperty(item, key, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return !required;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = element.GetString();
        return !required || !string.IsNullOrWhiteSpace(value);
    }

    private static bool TryReadBoolean(JsonElement item, string key, out bool? value)
    {
        value = null;
        if (!TryGetProperty(item, key, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        switch (element.ValueKind)
        {
            case JsonValueKind.True:
                value = true;
                return true;
            case JsonValueKind.False:
                value = false;
                return true;
            default:
                return false;
        }
    }

    private static bool TryReadDouble(JsonElement item, string key, out double? value)
    {
        value = null;
        if (!TryGetProperty(item, key, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (element.ValueKind != JsonValueKind.Number || !element.TryGetDouble(out var number))
        {
            return false;
        }

        value = number;
        return true;
    }

    private static bool TryGetProperty(JsonElement item, string key, out JsonElement value)
    {
        if (item.TryGetProperty(key, out value))
        {
            return true;
        }

        foreach (var property in item.EnumerateObject())
        {
            if (string.Equals(property.Name, key, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }
}
