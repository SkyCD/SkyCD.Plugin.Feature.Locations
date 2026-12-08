using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.SDK.Capabilities.Catalog.Locations;
using SkyCD.UI.Configuration;

namespace SkyCD.Plugin.Feature.Locations.Configuration;

/// <summary>Keeps the Locations Options page's operations local until the host accepts them.</summary>
internal sealed class LocationOptionsDraft(ILocationApi api) : ILocationApi, ILocationGeographyApi
{
    private readonly Dictionary<string, CatalogLocationInfo> locations = api.GetLocations()
        .ToDictionary(static location => location.Id, StringComparer.Ordinal);
    private readonly Action<Action>? commitBatch = (api as ILocationEditBatch)?.CaptureLocationEditBatch();
    private readonly Dictionary<string, LocationGeography?> geography = SnapshotGeography(api);
    private readonly List<Action<Dictionary<string, string>>> edits = [];

    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public bool IsCatalogOpen { get; } = api.IsCatalogOpen;

    public IReadOnlyList<CatalogLocationInfo> GetLocations() =>
        locations.Values.OrderBy(static location => location.Name, StringComparer.OrdinalIgnoreCase).ToArray();

    public CatalogLocationInfo CreateLocation(string name)
    {
        name = ValidateName(name);
        var id = $"draft:{Guid.NewGuid():N}";
        var location = new CatalogLocationInfo(id, name, 0);
        locations.Add(id, location);
        edits.Add(ids => ids.Add(id, api.CreateLocation(name).Id));
        return location;
    }

    public void RenameLocation(string locationId, string newName)
    {
        var previous = GetLocation(locationId);
        newName = ValidateName(newName, locationId);
        locations[locationId] = new CatalogLocationInfo(locationId, newName, previous.UsageCount);
        edits.Add(ids => api.RenameLocation(ids.GetValueOrDefault(locationId, locationId), newName));
    }

    public void DeleteLocation(string locationId)
    {
        _ = GetLocation(locationId);
        locations.Remove(locationId);
        geography.Remove(locationId);
        edits.Add(ids => api.DeleteLocation(ids.GetValueOrDefault(locationId, locationId)));
    }

    public void MergeLocations(string sourceLocationId, string targetLocationId)
    {
        if (sourceLocationId == targetLocationId) return;
        var source = GetLocation(sourceLocationId);
        var target = GetLocation(targetLocationId);
        locations.Remove(sourceLocationId);
        geography.Remove(sourceLocationId);
        locations[targetLocationId] = new CatalogLocationInfo(target.Id, target.Name,
            source.UsageCount + target.UsageCount);
        edits.Add(ids => api.MergeLocations(ids.GetValueOrDefault(sourceLocationId, sourceLocationId),
            ids.GetValueOrDefault(targetLocationId, targetLocationId)));
    }

    public string? GetEffectiveLocationName(string entryId) => api.GetEffectiveLocationName(entryId);

    public void SetEntryLocation(string entryId, string? locationId) =>
        throw new NotSupportedException();

    public LocationGeography? GetGeography(string locationId) => geography.GetValueOrDefault(locationId);

    public void SetGeography(string locationId, LocationGeography? details)
    {
        _ = GetLocation(locationId);
        if (GetGeography(locationId) == details)
        {
            return;
        }

        if (api is not ILocationGeographyApi geographicApi)
        {
            throw new LocationApiCatalogUnavailableException();
        }

        geography[locationId] = details;
        edits.Add(ids => geographicApi.SetGeography(ids.GetValueOrDefault(locationId, locationId), details));
    }

    private static Dictionary<string, LocationGeography?> SnapshotGeography(ILocationApi api) =>
        api is ILocationGeographyApi geographicApi
            ? api.GetLocations().ToDictionary(location => location.Id,
                location => geographicApi.GetGeography(location.Id), StringComparer.Ordinal)
            : new(StringComparer.Ordinal);

    public void Apply()
    {
        if (edits.Count == 0) return;
        if (commitBatch is null) throw new LocationApiCatalogUnavailableException();

        commitBatch(() =>
        {
            var ids = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var edit in edits)
            {
                edit(ids);
            }
        });
        edits.Clear();
    }

    private CatalogLocationInfo GetLocation(string id) =>
        locations.TryGetValue(id, out var location) ? location : throw new LocationApiNotFoundException(id);

    private string ValidateName(string name, string? id = null)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0) throw new LocationApiNameRequiredException();
        if (locations.Values.Any(location => location.Id != id &&
            string.Equals(location.Name, trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            throw new LocationApiDuplicateNameException(trimmed);
        }

        return trimmed;
    }
}
