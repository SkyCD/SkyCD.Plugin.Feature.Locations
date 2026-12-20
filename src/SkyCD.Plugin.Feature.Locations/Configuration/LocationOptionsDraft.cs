using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Plugin.Feature.Locations.Exceptions;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.Plugin.Feature.Locations.Storage;

namespace SkyCD.Plugin.Feature.Locations.Configuration;

/// <summary>Keeps preset changes local until the host commits the Options page.</summary>
internal sealed class LocationOptionsDraft
{
    private readonly LocationStore store;
    private readonly Dictionary<string, StoredLocation> locations;
    private readonly HashSet<string> originalIds;
    private readonly Dictionary<string, StoredLocation?> edits = new(StringComparer.Ordinal);

    internal LocationOptionsDraft(LocationStore store)
    {
        this.store = store;
        locations = store.Read();
        originalIds = locations.Keys.ToHashSet(StringComparer.Ordinal);
    }

    internal IEnumerable<StoredLocation> GetLocations() =>
        locations.Values.OrderBy(static location => location.Name, StringComparer.OrdinalIgnoreCase);

    internal LocationGeography? GetGeography(string locationId) => locations.GetValueOrDefault(locationId)?.Geography;

    internal StoredLocation SaveLocation(string? locationId, string name, LocationGeography? geography)
    {
        name = name.Trim();
        if (name.Length == 0)
        {
            throw new LocationApiNameRequiredException();
        }

        if (locations.Values.Any(location => location.Id != locationId &&
            string.Equals(location.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new LocationApiDuplicateNameException(name);
        }

        if (locationId is not null && !locations.ContainsKey(locationId))
        {
            throw new LocationApiNotFoundException(locationId);
        }

        if (geography is not null && (geography.Latitude.HasValue || geography.Longitude.HasValue) &&
            !LocationGeography.HasValidCoordinates(geography.Latitude, geography.Longitude))
        {
            throw new LocationApiCoordinatesException();
        }

        var location = new StoredLocation(locationId ?? Guid.NewGuid().ToString("N"), name, geography);
        locations[location.Id] = location;
        edits[location.Id] = location;
        return location;
    }

    internal void DeleteLocation(string locationId)
    {
        if (!locations.Remove(locationId))
        {
            throw new LocationApiNotFoundException(locationId);
        }

        if (originalIds.Contains(locationId))
        {
            edits[locationId] = null;
        }
        else
        {
            edits.Remove(locationId);
        }
    }

    internal bool IsChanged => edits.Count > 0;

    internal void Validate() => store.Validate(edits, originalIds);

    internal void Apply()
    {
        if (edits.Count == 0)
        {
            return;
        }

        store.Apply(edits, originalIds);
        originalIds.Clear();
        originalIds.UnionWith(locations.Keys);
        edits.Clear();
    }
}
