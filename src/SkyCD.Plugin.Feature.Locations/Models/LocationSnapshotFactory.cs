using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace SkyCD.Plugin.Feature.Locations.Models;

internal static class LocationSnapshotFactory
{
    // LiteCore limits IDs to 240 UTF-8 bytes. Leave room for a hyphen and an Int32 suffix.
    private const int MaxLocationIdBaseBytes = 240 - 11;

    internal static ItemLocation FromPreset(StoredLocation preset, string sourceId)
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
        return new ItemLocation
        {
            SourceId = sourceId,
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

    internal static ItemLocation WithSourceId(ItemLocation location, string sourceId) => new()
    {
        SourceId = sourceId,
        Name = location.Name,
        IsGeographic = location.IsGeographic,
        Address = location.Address,
        CountryCode = location.CountryCode,
        City = location.City,
        Floor = location.Floor,
        Unit = location.Unit,
        Latitude = location.Latitude,
        Longitude = location.Longitude
    };

    internal static string BuildLocationId(string name, IEnumerable<string> existingIds)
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

        var taken = new HashSet<string>(existingIds, StringComparer.Ordinal);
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

    private static string? NormalizeText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
