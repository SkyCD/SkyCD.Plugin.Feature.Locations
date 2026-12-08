using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Catalog.Locations;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.SDK.Capabilities.Networking;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Services;
using SkyCD.Plugin.Feature.Locations.Configuration;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.Plugin.Feature.Locations.Views;
using SkyCD.Plugin.Feature.Locations.Sources;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.Locations;

/// <summary>
/// First-party feature plugin that owns the storage-location UI. Location documents stay in the catalog and
/// the host keeps storage and inheritance resolution internal behind <see cref="ILocationApi"/>. Management
/// lives in the host's Options dialog as a contributed page rather than a floating window.
/// </summary>
public sealed class LocationsPlugin(IHostDialogService dialogService, IHttpClient httpClient,
    INetworkAvailability? networkAvailability = null, ITranslationProvider? translations = null) :
    IPluginCapability, ILocationApiConsumer, ICatalogFeaturePluginCapability,
    IPluginConfigurationCapability, ILocalizationPluginCapability, ITranslationRegistryConsumer
{
    private readonly ITranslationProvider text = translations ?? new ScopedTranslationProvider(LocationsKeys.Text);

    private readonly IHostDialogService dialogs =
        dialogService ?? throw new ArgumentNullException(nameof(dialogService));

    private const string OptionsPageId = "locations";
    private const string ColumnKey = "location";

    private ILocationApi? locationApi;

    internal Task<LocationSearchResult[]> FindAddressAsync(string address, string city, string countryCode,
        CancellationToken cancellationToken) =>
        LocationMapSource.FindAsync(httpClient, address, city, countryCode, cancellationToken);

    /// <inheritdoc />
    public event EventHandler? DataChanged;

    /// <inheritdoc />
    public void InitializeLocationApi(ILocationApi api)
    {
        ArgumentNullException.ThrowIfNull(api);
        if (locationApi is not null)
        {
            locationApi.Changed -= OnLocationsChanged;
        }

        locationApi = api;
        api.Changed += OnLocationsChanged;
    }

    /// <inheritdoc />
    public IReadOnlyList<PluginConfigurationDescriptor> Configurations =>
        [new(OptionsPageId, text.Get(LocationsKeys.Locations), Order: -50)];

    /// <inheritdoc />
    public Task<PluginConfigurationPage> CreatePageAsync(PluginConfigurationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Offers(request.ConfigurationId))
        {
            return Task.FromResult(new PluginConfigurationPage(
                () => new TextBlock
                {
                    Text = $"Unsupported configuration '{request.ConfigurationId}'.",
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap
                },
                _ => Task.FromResult(new PluginConfigurationResult
                {
                    Success = false,
                    Error = $"Unsupported configuration '{request.ConfigurationId}'."
                })));
        }

        var api = locationApi
            ?? throw new InvalidOperationException("The locations page requires the host location API.");
        var draft = new LocationOptionsDraft(api);
        var viewModel = new LocationsManagerViewModel(draft, null, dialogs);
        var view = new LocationsView
        {
            DataContext = viewModel,
            ApplyLocationEdits = draft.Apply,
            FindAddress = FindAddressAsync,
            NetworkAvailability = networkAvailability,
            TileHttpClient = httpClient
        };
        return Task.FromResult(new PluginConfigurationPage(
            () => view,
            token =>
            {
                token.ThrowIfCancellationRequested();
                return Task.FromResult(new PluginConfigurationResult
                {
                    Success = true,
                    Settings = request.CurrentSettings
                });
            }));
    }

    private bool Offers(string configurationId) =>
        Configurations.Any(descriptor =>
            descriptor.ConfigurationId.Equals(configurationId, StringComparison.OrdinalIgnoreCase));

    /// <inheritdoc />
    public IReadOnlyList<EntryDecoration> GetEntryDecorations(IReadOnlyList<CatalogEntry> entries) => [];

    /// <inheritdoc />
    public IReadOnlyList<DetailsColumnContribution> GetDetailsColumns() =>
    [
        new(
            ColumnKey,
            text.Get(LocationsKeys.LocationColumn),
            56,
            entry => locationApi?.GetEffectiveLocationName(entry.Id))
    ];

    /// <inheritdoc />
    public IReadOnlyList<AdvancedSearchFieldContribution> GetAdvancedSearchFields()
    {
        string? Value(CatalogEntry entry) => locationApi?.GetEffectiveLocationName(entry.Id);
        return
        [
            new(
                ColumnKey,
                text.Get(LocationsKeys.LocationColumn),
                entry => Value(entry) is not null,
                entry => Value(entry))
        ];
    }

    /// <inheritdoc />
    public IReadOnlyList<EntryCommandContribution> GetEntryCommands() => [];

    /// <inheritdoc />
    public Task<bool> ExecuteEntryCommandAsync(string commandId, CatalogEntry entry,
        CancellationToken cancellationToken = default) => Task.FromResult(false);

    private static readonly EmbeddedTranslationCatalog Catalogs =
        new(typeof(LocationsPlugin).Assembly, "SkyCD.Plugin.Feature.Locations.Translations.");

    /// <inheritdoc />
    public void InitializeTranslationRegistry(ITranslationRegistry registry) =>
        registry.RegisterCatalog(Catalogs);

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> GetTranslations() => Catalogs.GetTranslations();

    private void OnLocationsChanged(object? sender, EventArgs args) => DataChanged?.Invoke(this, EventArgs.Empty);
}
