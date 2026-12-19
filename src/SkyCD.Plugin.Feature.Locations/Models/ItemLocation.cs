using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.Json;

namespace SkyCD.Plugin.Feature.Locations.Models;

/// <summary>A location assigned to an item, as described by its source catalog.</summary>
public sealed record ItemLocation
{
    /// <summary>The catalog property key that stores an item location.</summary>
    public const string PropertyKey = "skycd.item_location";

    /// <summary>The location identifier scoped to the source catalog.</summary>
    public string? SourceId { get; init; }

    /// <summary>The display name supplied by the source.</summary>
    public string? Name { get; init; }

    /// <summary>Whether the source describes a geographic location, if known.</summary>
    public bool? IsGeographic { get; init; }

    /// <summary>The street address.</summary>
    public string? Address { get; init; }

    /// <summary>The country code supplied by the source.</summary>
    public string? CountryCode { get; init; }

    /// <summary>The city or locality.</summary>
    public string? City { get; init; }

    /// <summary>The floor within the location.</summary>
    public string? Floor { get; init; }

    /// <summary>The unit within the location.</summary>
    public string? Unit { get; init; }

    /// <summary>The latitude in degrees, if known.</summary>
    public double? Latitude { get; init; }

    /// <summary>The longitude in degrees, if known.</summary>
    public double? Longitude { get; init; }

    /// <summary>Reads a stored property graph into an item location without throwing on malformed input.</summary>
    public static bool TryParse(object? stored, out ItemLocation model)
    {
        model = new ItemLocation();
        if (!TryGetFields(stored, out var fields))
        {
            return false;
        }

        if (!TryReadString(fields, "sourceId", out var sourceId) ||
            !TryReadString(fields, "name", out var name) ||
            !TryReadBoolean(fields, "isGeographic", out var isGeographic) ||
            !TryReadString(fields, "address", out var address) ||
            !TryReadString(fields, "countryCode", out var countryCode) ||
            !TryReadString(fields, "city", out var city) ||
            !TryReadString(fields, "floor", out var floor) ||
            !TryReadString(fields, "unit", out var unit) ||
            !TryReadDouble(fields, "latitude", out var latitude) ||
            !TryReadDouble(fields, "longitude", out var longitude))
        {
            return false;
        }

        model = new ItemLocation
        {
            SourceId = sourceId,
            Name = name,
            IsGeographic = isGeographic,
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

    /// <summary>Reads an item location from either a typed model or a stored property graph.</summary>
    internal static ItemLocation? Read(object? value)
    {
        if (value is ItemLocation location)
        {
            return location;
        }

        return TryParse(value, out var parsed) ? parsed : null;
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

    private static bool TryReadString(IReadOnlyDictionary<string, object?> fields, string key, out string? value)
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

    private static bool TryReadBoolean(IReadOnlyDictionary<string, object?> fields, string key, out bool? value)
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

    private static bool TryReadDouble(IReadOnlyDictionary<string, object?> fields, string key, out double? value)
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
                value = Convert.ToDouble(raw, System.Globalization.CultureInfo.InvariantCulture);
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
