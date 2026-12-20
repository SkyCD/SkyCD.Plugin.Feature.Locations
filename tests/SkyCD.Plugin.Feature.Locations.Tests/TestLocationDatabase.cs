using SkyCD.SDK.Collections;
using SkyCD.SDK.Models;
using SkyCD.SDK.Services;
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

    public IPluginTemporaryCollection<TRecord, TId> CreateTemporaryCollection<TRecord, TId>(string name)
        where TRecord : class, IModel<TId> where TId : notnull =>
        storage.CreateTemporaryCollection<TRecord, TId>(name);
}
