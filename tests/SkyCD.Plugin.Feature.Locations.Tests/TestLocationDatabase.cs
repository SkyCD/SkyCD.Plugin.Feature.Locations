using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.SDK.Capabilities.Storage;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Feature.Locations;

internal sealed class TestLocationDatabase : IPluginDatabaseService
{
    internal const string CollectionName = "location-presets";
    private readonly Dictionary<string, IPluginCollection> tables = new(StringComparer.Ordinal);

    public IPluginCollection OpenCollection(string name)
    {
        if (!tables.TryGetValue(name, out var collection))
        {
            collection = new TestCollection(name);
            tables.Add(name, collection);
        }

        return collection;
    }

    public IPluginTemporaryCollection CreateTemporaryCollection(string name) =>
        throw new NotSupportedException();

    private sealed class TestCollection(string name) : IPluginCollection
    {
        private readonly Dictionary<string, PluginDocumentRecord> records = new(StringComparer.Ordinal);

        public string Name => name;

        public PluginDocumentRecord? Get(string id) => records.GetValueOrDefault(id);

        public IReadOnlyList<PluginDocumentRecord> GetAll() => records.Values.ToArray();

        public void Upsert(string id, IReadOnlyDictionary<string, object?> fields) =>
            records[id] = new PluginDocumentRecord(id, new Dictionary<string, object?>(fields, StringComparer.Ordinal));

        public void Delete(string id) => records.Remove(id);
    }
}
