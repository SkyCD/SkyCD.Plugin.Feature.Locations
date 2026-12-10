using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.SDK.Capabilities.Networking;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Services;
using SkyCD.Plugin.Feature.Locations.Configuration;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.Plugin.Feature.Locations.Storage;
using SkyCD.Plugin.Feature.Locations.Views;
using SkyCD.Plugin.Feature.Locations.Sources;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.Locations;

/// <summary>Manages reusable location presets and displays locations projected by the active catalog.</summary>
public sealed class LocationsPlugin :
    ICatalogFeaturePluginCapability, IPluginConfigurationCapability
{
    private readonly ITranslationProvider text;
    private readonly IHostDialogService dialogs;
    private readonly IHttpClient httpClient;
    private readonly INetworkAvailability? networkAvailability;
    private readonly LocationStore presets;

    public LocationsPlugin(IHostDialogService dialogService, IHttpClient httpClient, IPluginDatabaseService database,
    INetworkAvailability? networkAvailability = null, ITranslationProvider? translations = null,
        ITranslationRegistry? registry = null)
    {
        text = translations ?? new ScopedTranslationProvider(LocationsKeys.Text);
        dialogs = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        this.httpClient = httpClient;
        this.networkAvailability = networkAvailability;
        presets = new LocationStore(database.OpenCollection("location-presets"));
        registry?.RegisterCatalog(Catalogs);
    }



    private const string OptionsPageId = "locations";
    private const string ColumnKey = "location";

    private const string LocationNameProperty = "skycd.location_name";

    internal Task<LocationSearchResult[]> FindAddressAsync(string address, string city, string countryCode,
        CancellationToken cancellationToken) =>
        LocationMapSource.FindAsync(httpClient, address, city, countryCode, cancellationToken);

    /// <inheritdoc />
    public event EventHandler? DataChanged
    {
        add { }
        remove { }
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

        var draft = new LocationOptionsDraft(presets);
        var viewModel = new LocationsManagerViewModel(draft, dialogs);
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
    public IReadOnlyList<EntryDecoration> GetEntryDecorations(IReadOnlyList<CatalogRecord> entries) => [];

    /// <inheritdoc />
    public IReadOnlyList<DetailsColumnContribution> GetDetailsColumns() =>
    [
        new(
            ColumnKey,
            text.Get(LocationsKeys.LocationColumn),
            56,
            EffectiveLocationName)
    ];

    /// <inheritdoc />
    public IReadOnlyList<AdvancedSearchFieldContribution> GetAdvancedSearchFields()
    {
        return
        [
            new(
                ColumnKey,
                text.Get(LocationsKeys.LocationColumn),
                entry => EffectiveLocationName(entry) is not null,
                EffectiveLocationName)
        ];
    }

    /// <inheritdoc />
    public IReadOnlyList<EntryCommandContribution> GetEntryCommands() => [];

    /// <inheritdoc />
    public Task<bool> ExecuteEntryCommandAsync(string commandId, CatalogRecord entry,
        CancellationToken cancellationToken = default) => Task.FromResult(false);

    private static readonly EmbeddedTranslationCatalog Catalogs =
        new(typeof(LocationsPlugin).Assembly, "SkyCD.Plugin.Feature.Locations.Translations.");

    private static string? EffectiveLocationName(CatalogRecord entry) =>
        entry.Properties.TryGetValue(LocationNameProperty, out var value) && value is string name &&
        !string.IsNullOrWhiteSpace(name) ? name : null;
}
