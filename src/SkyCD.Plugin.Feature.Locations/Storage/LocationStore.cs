using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using SkyCD.Plugin.Feature.Locations.Exceptions;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.SDK.Capabilities.Storage;

namespace SkyCD.Plugin.Feature.Locations.Storage;

internal sealed class LocationStore(IPluginCollection collection)
{
    private readonly object gate = new();

    internal Dictionary<string, StoredLocation> Read()
    {
        lock (gate)
        {
            return collection.GetAll().Select(Decode).ToDictionary(static location => location.Id,
                StringComparer.Ordinal);
        }
    }

    internal void Apply(IReadOnlyDictionary<string, StoredLocation?> edits, IReadOnlySet<string> originalIds)
    {
        lock (gate)
        {
            var updated = Read();
            foreach (var (id, location) in edits)
            {
                if (location is null)
                {
                    updated.Remove(id);
                }
                else
                {
                    if (originalIds.Contains(id) && !updated.ContainsKey(id))
                    {
                        throw new LocationApiNotFoundException(id);
                    }

                    updated[id] = location;
                }
            }

            // Reject invalid combinations before writing any pending preset.
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var location in updated.Values)
            {
                if (!names.Add(location.Name))
                {
                    throw new LocationApiDuplicateNameException(location.Name);
                }
            }

            foreach (var (id, location) in edits)
            {
                if (location is null)
                {
                    collection.Delete(id);
                }
                else
                {
                    collection.Upsert(id, Encode(location));
                }
            }
        }
    }

    private static StoredLocation Decode(PluginDocumentRecord document)
    {
        var address = ReadString(document, "address");
        var latitude = ReadDouble(document, "latitude");
        var longitude = ReadDouble(document, "longitude");
        var country = ReadString(document, "countryCode");
        var city = ReadString(document, "city");
        var floor = ReadString(document, "floor");
        var unit = ReadString(document, "unit");
        var geography = address is null && latitude is null && longitude is null &&
                        country is null && city is null && floor is null && unit is null
            ? null
            : new LocationGeography(address, latitude, longitude)
            {
                CountryCode = country,
                City = city,
                Floor = floor,
                Unit = unit
            };
        return new StoredLocation(document.Id, ReadString(document, "name") ?? document.Id, geography);
    }

    private static Dictionary<string, object?> Encode(StoredLocation location) => new(StringComparer.Ordinal)
    {
        ["name"] = location.Name,
        ["address"] = location.Geography?.Address,
        ["latitude"] = location.Geography?.Latitude,
        ["longitude"] = location.Geography?.Longitude,
        ["countryCode"] = location.Geography?.CountryCode,
        ["city"] = location.Geography?.City,
        ["floor"] = location.Geography?.Floor,
        ["unit"] = location.Geography?.Unit
    };

    private static string? ReadString(PluginDocumentRecord record, string key) =>
        record.Fields.GetValueOrDefault(key) switch
        {
            string value => value,
            JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
            _ => null
        };

    private static double? ReadDouble(PluginDocumentRecord record, string key)
    {
        var value = record.Fields.GetValueOrDefault(key);
        if (value is JsonElement { ValueKind: JsonValueKind.Number } element && element.TryGetDouble(out var number))
        {
            return number;
        }

        return value is IConvertible && double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture),
            NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
    }
}
