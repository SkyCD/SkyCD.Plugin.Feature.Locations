using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.SDK.Capabilities.Storage;

namespace SkyCD.Plugin.Feature.Locations.Storage;

/// <summary>Stores catalog-scoped location definitions in a plugin-owned collection.</summary>
internal sealed class LocationDefinitionStore(
    IPluginCollection collection,
    Func<string, IReadOnlyList<LocationDefinition>>? loadLegacy = null)
{
    private const string CatalogIdField = "catalogId";
    private readonly object gate = new();

    internal Dictionary<string, LocationDefinition> Read(string catalogId)
    {
        lock (gate)
        {
            return ReadCore(catalogId);
        }
    }

    internal LocationDefinition GetOrCreate(string catalogId, LocationDefinition source)
    {
        lock (gate)
        {
            var locations = ReadCore(catalogId);
            if (locations.Values.FirstOrDefault(location =>
                    string.Equals(location.Name, source.Name.Trim(), StringComparison.OrdinalIgnoreCase)) is { } existing)
            {
                return existing;
            }

            var created = LocationDefinitionFactory.FromStored(source,
                LocationDefinitionFactory.BuildLocationId(source.Name, locations.Values));
            SaveCore(catalogId, created);
            return created;
        }
    }

    internal void Replace(string catalogId, IEnumerable<LocationDefinition> locations)
    {
        lock (gate)
        {
            foreach (var record in collection.GetAll())
            {
                if (string.Equals(LocationDefinitionFactory.ReadString(record.Fields, CatalogIdField), catalogId,
                        StringComparison.Ordinal))
                {
                    collection.Delete(record.Id);
                }
            }

            foreach (var location in locations)
            {
                SaveCore(catalogId, location);
            }
        }
    }

    internal void Save(string catalogId, LocationDefinition location)
    {
        lock (gate)
        {
            SaveCore(catalogId, location);
        }
    }

    private Dictionary<string, LocationDefinition> ReadCore(string catalogId)
    {
        var locations = ReadOwn(catalogId);
        if (locations.Count == 0 && loadLegacy is not null)
        {
            foreach (var location in loadLegacy(catalogId))
            {
                if (string.IsNullOrWhiteSpace(location.Id) || locations.ContainsKey(location.Id))
                {
                    continue;
                }

                SaveCore(catalogId, location);
                locations[location.Id] = location;
            }
        }

        return locations;
    }

    private Dictionary<string, LocationDefinition> ReadOwn(string catalogId)
    {
        var locations = new Dictionary<string, LocationDefinition>(StringComparer.Ordinal);
        foreach (var record in collection.GetAll())
        {
            if (!string.Equals(LocationDefinitionFactory.ReadString(record.Fields, CatalogIdField), catalogId,
                    StringComparison.Ordinal))
            {
                continue;
            }

            if (LocationDefinitionFactory.DecodeDefinitionFields(record.Fields) is { } location)
            {
                locations[location.Id] = location;
            }
        }

        return locations;
    }

    private void SaveCore(string catalogId, LocationDefinition location)
    {
        var fields = LocationDefinitionFactory.EncodeDefinitionFields(location);
        fields[CatalogIdField] = catalogId;
        collection.Upsert(RecordId(catalogId, location.Id), fields);
    }

    private static string RecordId(string catalogId, string locationId) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(catalogId + "\n" + locationId)));
}
