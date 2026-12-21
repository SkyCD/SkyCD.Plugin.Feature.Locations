using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Plugin.Feature.Locations.Exceptions;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.SDK.Database.PluginData;

namespace SkyCD.Plugin.Feature.Locations.Storage;

internal sealed class LocationStore(IPluginCollection<LocationPresetRecord, string> collection)
{
    private readonly object gate = new();

    internal Dictionary<string, StoredLocation> Read()
    {
        lock (gate)
        {
            return collection.AsEnumerable().Select(Decode).ToDictionary(static location => location.Id,
                StringComparer.Ordinal);
        }
    }

    internal void Validate(IReadOnlyDictionary<string, StoredLocation?> edits, IReadOnlySet<string> originalIds)
    {
        lock (gate) ValidateEdits(edits, originalIds);
    }

    internal void Apply(IReadOnlyDictionary<string, StoredLocation?> edits, IReadOnlySet<string> originalIds)
    {
        lock (gate)
        {
            ValidateEdits(edits, originalIds);
            foreach (var (id, location) in edits)
            {
                if (location is null)
                {
                    if (collection.FindById(id) is { } record) collection.Remove(record);
                }
                else
                {
                    collection[id] = Encode(location);
                }
            }
        }
    }

    private void ValidateEdits(IReadOnlyDictionary<string, StoredLocation?> edits, IReadOnlySet<string> originalIds)
    {
        var updated = Read();
        foreach (var (id, location) in edits)
        {
            if (location is null) updated.Remove(id);
            else
            {
                if (originalIds.Contains(id) && !updated.ContainsKey(id)) throw new LocationApiNotFoundException(id);
                updated[id] = location;
            }
        }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var location in updated.Values)
        {
            if (!names.Add(location.Name)) throw new LocationApiDuplicateNameException(location.Name);
        }
    }

    private static StoredLocation Decode(LocationPresetRecord record)
    {
        var geography = record.Address is null && record.Latitude is null && record.Longitude is null &&
                        record.CountryCode is null && record.City is null && record.Floor is null && record.Unit is null
            ? null
            : new LocationGeography(record.Address, record.Latitude, record.Longitude)
            {
                CountryCode = record.CountryCode,
                City = record.City,
                Floor = record.Floor,
                Unit = record.Unit
            };
        return new StoredLocation(record.Id, record.Name ?? record.Id, geography);
    }

    private static LocationPresetRecord Encode(StoredLocation location) => new()
    {
        Id = location.Id,
        Name = location.Name,
        Address = location.Geography?.Address,
        Latitude = location.Geography?.Latitude,
        Longitude = location.Geography?.Longitude,
        CountryCode = location.Geography?.CountryCode,
        City = location.Geography?.City,
        Floor = location.Geography?.Floor,
        Unit = location.Geography?.Unit
    };
}
