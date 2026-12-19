using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SkyCD.Plugin.Feature.Locations.Models;

/// <summary>A location definition stored in catalog-level properties.</summary>
public sealed class LocationDefinition
{
    /// <summary>The location identifier scoped to the catalog.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>The display name.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Whether the location is geographic.</summary>
    [JsonPropertyName("isGeographic")]
    public bool IsGeographic { get; set; }

    /// <summary>The street address.</summary>
    [JsonPropertyName("address")]
    public string? Address { get; set; }

    /// <summary>The country code.</summary>
    [JsonPropertyName("countryCode")]
    public string? CountryCode { get; set; }

    /// <summary>The city or locality.</summary>
    [JsonPropertyName("city")]
    public string? City { get; set; }

    /// <summary>The floor within the location.</summary>
    [JsonPropertyName("floor")]
    public string? Floor { get; set; }

    /// <summary>The unit within the location.</summary>
    [JsonPropertyName("unit")]
    public string? Unit { get; set; }

    /// <summary>The latitude in degrees, if known.</summary>
    [JsonPropertyName("latitude")]
    public double? Latitude { get; set; }

    /// <summary>The longitude in degrees, if known.</summary>
    [JsonPropertyName("longitude")]
    public double? Longitude { get; set; }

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

    internal static LocationDefinition FromItemLocation(ItemLocation location) => new()
    {
        Id = location.SourceId ?? string.Empty,
        Name = location.Name ?? string.Empty,
        IsGeographic = location.IsGeographic ?? false,
        Address = location.Address,
        CountryCode = location.CountryCode,
        City = location.City,
        Floor = location.Floor,
        Unit = location.Unit,
        Latitude = location.Latitude,
        Longitude = location.Longitude
    };

    internal static bool TryRead(object? stored, out LocationDefinition definition)
    {
        definition = new LocationDefinition();
        if (!TryGetFields(stored, out var fields) ||
            !TryReadRequiredString(fields, "id", out var id) ||
            !TryReadRequiredString(fields, "name", out var name) ||
            !TryReadOptionalBoolean(fields, "isGeographic", out var isGeographic) ||
            !TryReadOptionalString(fields, "address", out var address) ||
            !TryReadOptionalString(fields, "countryCode", out var countryCode) ||
            !TryReadOptionalString(fields, "city", out var city) ||
            !TryReadOptionalString(fields, "floor", out var floor) ||
            !TryReadOptionalString(fields, "unit", out var unit) ||
            !TryReadOptionalDouble(fields, "latitude", out var latitude) ||
            !TryReadOptionalDouble(fields, "longitude", out var longitude))
        {
            return false;
        }

        var trimmedName = name?.Trim() ?? string.Empty;
        if (!LocationSnapshotFactory.IsValidId(id) || trimmedName.Length == 0 ||
            (latitude.HasValue || longitude.HasValue) &&
            !LocationGeography.HasValidCoordinates(latitude, longitude))
        {
            return false;
        }

        definition = new LocationDefinition
        {
            Id = id!,
            Name = trimmedName,
            IsGeographic = isGeographic ?? false,
            Address = address,
            CountryCode = countryCode,
            City = city,
            Floor = floor,
            Unit = unit,
            Latitude = latitude,
            Longitude = longitude
        };
        return true;
    }

    private static bool TryGetFields(object? stored, out IReadOnlyDictionary<string, object?> fields)
    {
        switch (stored)
        {
            case IDictionary<string, object?> dictionary:
                fields = dictionary as IReadOnlyDictionary<string, object?> ??
                    new Dictionary<string, object?>(dictionary, StringComparer.Ordinal);
                return true;
            case IReadOnlyDictionary<string, object?> readOnly:
                fields = readOnly;
                return true;
            case IDictionary dictionary:
                {
                    var result = new Dictionary<string, object?>(StringComparer.Ordinal);
                    foreach (DictionaryEntry entry in dictionary)
                    {
                        if (entry.Key is not null)
                        {
                            result[entry.Key.ToString() ?? string.Empty] = entry.Value;
                        }
                    }

                    fields = result;
                    return true;
                }
            case JsonElement { ValueKind: JsonValueKind.Object } element:
                {
                    var result = new Dictionary<string, object?>(StringComparer.Ordinal);
                    foreach (var property in element.EnumerateObject())
                    {
                        result[property.Name] = property.Value;
                    }

                    fields = result;
                    return true;
                }
            default:
                fields = null!;
                return false;
        }
    }

    private static bool TryReadRequiredString(IReadOnlyDictionary<string, object?> fields, string key,
        out string? value)
    {
        value = null;
        if (!TryGetField(fields, key, out var raw) || raw is null)
        {
            return false;
        }

        switch (raw)
        {
            case string text:
                value = text;
                return true;
            case JsonElement { ValueKind: JsonValueKind.String } element:
                value = element.GetString();
                return true;
            default:
                return false;
        }
    }

    private static bool TryReadOptionalString(IReadOnlyDictionary<string, object?> fields, string key,
        out string? value)
    {
        value = null;
        if (!TryGetField(fields, key, out var raw) || raw is null)
        {
            return true;
        }

        switch (raw)
        {
            case string text:
                value = text;
                return true;
            case JsonElement { ValueKind: JsonValueKind.String } element:
                value = element.GetString();
                return true;
            default:
                return false;
        }
    }

    private static bool TryReadOptionalBoolean(IReadOnlyDictionary<string, object?> fields, string key,
        out bool? value)
    {
        value = null;
        if (!TryGetField(fields, key, out var raw) || raw is null)
        {
            return true;
        }

        switch (raw)
        {
            case bool boolean:
                value = boolean;
                return true;
            case JsonElement { ValueKind: JsonValueKind.True }:
                value = true;
                return true;
            case JsonElement { ValueKind: JsonValueKind.False }:
                value = false;
                return true;
            default:
                return false;
        }
    }

    private static bool TryReadOptionalDouble(IReadOnlyDictionary<string, object?> fields, string key,
        out double? value)
    {
        value = null;
        if (!TryGetField(fields, key, out var raw) || raw is null)
        {
            return true;
        }

        switch (raw)
        {
            case JsonElement { ValueKind: JsonValueKind.Number } element:
                if (element.TryGetDouble(out var number))
                {
                    value = number;
                    return true;
                }

                return false;
            case byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal:
                value = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
                return true;
            default:
                return false;
        }
    }

    private static bool TryGetField(IReadOnlyDictionary<string, object?> fields, string key, out object? value)
    {
        if (fields.TryGetValue(key, out value))
        {
            return true;
        }

        foreach (var pair in fields)
        {
            if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                value = pair.Value;
                return true;
            }
        }

        value = null;
        return false;
    }
}
