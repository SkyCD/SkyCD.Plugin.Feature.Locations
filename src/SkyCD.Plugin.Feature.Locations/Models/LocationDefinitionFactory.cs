using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SkyCD.Plugin.Feature.Locations.Models;

internal static class LocationDefinitionFactory
{
    // LiteCore limits IDs to 240 UTF-8 bytes. Leave room for a hyphen and an Int32 suffix.
    private const int MaxLocationIdBaseBytes = 240 - 11;

    internal static LocationDefinition FromPreset(StoredLocation preset)
    {
        var geography = preset.Geography;
        var latitude = geography?.Latitude;
        var longitude = geography?.Longitude;
        if (!LocationGeography.HasValidCoordinates(latitude, longitude))
        {
            latitude = null;
            longitude = null;
        }

        var address = NormalizeText(geography?.Address);
        var country = NormalizeText(geography?.CountryCode);
        var city = NormalizeText(geography?.City);
        var floor = NormalizeText(geography?.Floor);
        var unit = NormalizeText(geography?.Unit);
        return new LocationDefinition
        {
            Name = preset.Name.Trim(),
            IsGeographic = latitude.HasValue || address is not null || country is not null ||
                city is not null || floor is not null || unit is not null,
            Address = address,
            CountryCode = country,
            City = city,
            Floor = floor,
            Unit = unit,
            Latitude = latitude,
            Longitude = longitude
        };
    }

    internal static LocationDefinition FromItem(ItemLocation location, string? id = null)
    {
        var name = location.Name?.Trim() ?? string.Empty;
        var hasCoordinates = LocationGeography.HasValidCoordinates(location.Latitude, location.Longitude);
        return new LocationDefinition
        {
            Id = id ?? string.Empty,
            Name = name,
            IsGeographic = location.IsGeographic ?? hasCoordinates,
            Address = location.Address,
            CountryCode = location.CountryCode,
            City = location.City,
            Floor = location.Floor,
            Unit = location.Unit,
            Latitude = hasCoordinates ? location.Latitude : null,
            Longitude = hasCoordinates ? location.Longitude : null
        };
    }

    internal static LocationDefinition FromStored(LocationDefinition source, string id) => new()
    {
        Id = id,
        Name = source.Name.Trim(),
        IsGeographic = source.IsGeographic,
        Address = source.Address,
        CountryCode = source.CountryCode,
        City = source.City,
        Floor = source.Floor,
        Unit = source.Unit,
        Latitude = source.Latitude,
        Longitude = source.Longitude
    };

    internal static string BuildLocationId(string name, IEnumerable<LocationDefinition> existing)
    {
        var normalizedName = name.Trim().ToLowerInvariant();
        var slug = new StringBuilder("loc-");
        foreach (var character in normalizedName)
        {
            if (char.IsLetterOrDigit(character))
            {
                slug.Append(character);
            }
            else if (slug.Length > 4 && slug[^1] != '-')
            {
                slug.Append('-');
            }
        }

        var candidate = slug.ToString().TrimEnd('-');
        if (candidate.Length <= 4)
        {
            candidate = "loc-unassigned";
        }

        if (Encoding.UTF8.GetByteCount(candidate) > MaxLocationIdBaseBytes)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalizedName));
            candidate = "loc-" + Convert.ToHexStringLower(hash);
        }

        var taken = new HashSet<string>(
            existing.Select(static location => location.Id),
            StringComparer.Ordinal);
        if (!taken.Contains(candidate))
        {
            return candidate;
        }

        var suffix = 2;
        while (taken.Contains($"{candidate}-{suffix}"))
        {
            suffix++;
        }

        return $"{candidate}-{suffix}";
    }

    internal static bool IsValidId(string? id) =>
        !string.IsNullOrWhiteSpace(id) && Encoding.UTF8.GetByteCount(id) <= 240;

    internal static Dictionary<string, object?> EncodeDefinitionFields(LocationDefinition location) =>
        new(StringComparer.Ordinal)
        {
            ["id"] = location.Id,
            ["name"] = location.Name,
            ["isGeographic"] = location.IsGeographic,
            ["address"] = location.Address,
            ["countryCode"] = location.CountryCode,
            ["city"] = location.City,
            ["floor"] = location.Floor,
            ["unit"] = location.Unit,
            ["latitude"] = location.Latitude,
            ["longitude"] = location.Longitude
        };

    internal static LocationDefinition? DecodeDefinitionFields(IReadOnlyDictionary<string, object?> fields)
    {
        if (ReadString(fields, "id") is not { } id ||
            ReadString(fields, "name") is not { } name ||
            !IsValidId(id) || string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        return new LocationDefinition
        {
            Id = id,
            Name = name.Trim(),
            IsGeographic = ReadBoolean(fields, "isGeographic") ?? false,
            Address = ReadString(fields, "address"),
            CountryCode = ReadString(fields, "countryCode"),
            City = ReadString(fields, "city"),
            Floor = ReadString(fields, "floor"),
            Unit = ReadString(fields, "unit"),
            Latitude = ReadDouble(fields, "latitude"),
            Longitude = ReadDouble(fields, "longitude")
        };
    }

    internal static string? ReadString(IReadOnlyDictionary<string, object?> fields, string key) =>
        ReadField(fields, key) switch
        {
            string value => value,
            JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
            _ => null
        };

    internal static bool? ReadBoolean(IReadOnlyDictionary<string, object?> fields, string key) =>
        ReadField(fields, key) switch
        {
            bool value => value,
            JsonElement { ValueKind: JsonValueKind.True } => true,
            JsonElement { ValueKind: JsonValueKind.False } => false,
            _ => null
        };

    internal static double? ReadDouble(IReadOnlyDictionary<string, object?> fields, string key)
    {
        var value = ReadField(fields, key);
        if (value is JsonElement { ValueKind: JsonValueKind.Number } element && element.TryGetDouble(out var number))
        {
            return number;
        }

        return value is IConvertible && double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture),
            NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
    }

    private static object? ReadField(IReadOnlyDictionary<string, object?> fields, string key)
    {
        if (fields.TryGetValue(key, out var value))
        {
            return value;
        }

        foreach (var pair in fields)
        {
            if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Value;
            }
        }

        return null;
    }

    private static string? NormalizeText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
