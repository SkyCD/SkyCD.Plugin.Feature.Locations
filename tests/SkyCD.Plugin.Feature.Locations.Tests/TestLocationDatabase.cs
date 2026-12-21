using SkyCD.SDK.Database.PluginData;
using SkyCD.SDK.Database.Collections;
using SkyCD.TestSupport;

namespace SkyCD.Plugin.Feature.Locations;

internal sealed class TestLocationDatabase : IPluginDatabaseService
{
    internal const string CollectionName = "location-presets";
    private readonly InMemoryPluginSettingsStorage storage = new();

    public IPluginSettingsCollection<TSettings, TId> GetSettingsCollection<TSettings, TId>()
        where TSettings : class, IModel<TId>, new() where TId : notnull =>
        storage.GetSettingsCollection<TSettings, TId>();

    public IPluginCollection<TRecord, TId> GetCollection<TRecord, TId>(string name)
        where TRecord : class, IModel<TId> where TId : notnull =>
        storage.GetCollection<TRecord, TId>(name);

    public ITemporaryCollection<TRecord, TId> CreateTemporaryCollection<TRecord, TId>(string name)
        where TRecord : class, IModel<TId> where TId : notnull =>
        storage.CreateTemporaryCollection<TRecord, TId>(name);
}
