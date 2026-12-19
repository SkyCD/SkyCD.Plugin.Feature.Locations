using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using SkyCD.Plugin.Feature.Locations.Configuration;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.Plugin.Feature.Locations.Sources;
using SkyCD.Plugin.Feature.Locations.Storage;
using SkyCD.Plugin.Feature.Locations.Views;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Networking;
using SkyCD.SDK.Collections;
using SkyCD.SDK.Services;
using SkyCD.SDK.Extensions;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Properties;
using SkyCD.UI.Dialogs;
using SkyCD.UI.Localization;
using SkyCD.SDK.Models;

namespace SkyCD.Plugin.Feature.Locations;

/// <summary>Manages reusable location presets, catalog location definitions and item references.</summary>
public sealed class LocationsPlugin :
    ICatalogFeaturePluginCapability,
    IPluginConfigurationCapability,
    ICatalogPropertyModelProvider
{
    private const string OptionsPageId = "locations";
    private const string ColumnKey = "location";
    private const string ProtectedPrefix = "skycd:protected:v1:";

    /// <summary>Command id that assigns a location to the selected catalog entries.</summary>
    public const string AssignLocationCommandId = "locations.assign";

    /// <summary>Command id that clears the direct location assignment from the selected catalog entries.</summary>
    public const string ClearLocationCommandId = "locations.clear";

    private static readonly TimeSpan ResolutionSnapshotLifetime = TimeSpan.FromMilliseconds(250);
    private static readonly EmbeddedTranslationCatalog Catalogs =
        new(typeof(LocationsPlugin).Assembly, "SkyCD.Plugin.Feature.Locations.Translations.");

    private readonly ITranslationService? text;
    private readonly IHttpClient httpClient;
    private readonly INetworkAvailability? networkAvailability;
    private readonly ICatalogCollection? catalogs;
    private readonly LocationStore presets;
    private readonly object snapshotGate = new();
    private ResolutionSnapshot? resolutionSnapshot;

    private string GetText(string key) => text?.Get(key) ?? LocationsKeys.Text.Get(key);

    internal Func<string, string, QuestionButtons, Task<QuestionResult>> AskDeleteAsync { get; init; } =
        (title, question, buttons) => Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime
            ? QuestionDialog.AskAsync(title, question, buttons, icon: QuestionIcon.Question)
            : Task.FromResult(QuestionResult.Cancel);

    internal Func<IReadOnlyList<LocationPickerOption>, string?, Task<LocationPickerOption?>> ChooseLocationAsync
    {
        get;
        init;
    } = ShowLocationPickerAsync;

    public LocationsPlugin(IHttpClient httpClient, IPluginDatabaseService database,
        INetworkAvailability? networkAvailability = null, ITranslationService? translations = null,
        ICatalogCollection? catalogs = null)
    {
        text = translations;
        this.httpClient = httpClient;
        this.networkAvailability = networkAvailability;
        this.catalogs = catalogs;
        presets = new LocationStore(database.OpenCollection("location-presets"));
        translations?.RegisterCatalog(Catalogs);
    }

    internal Task<LocationSearchResult[]> FindAddressAsync(string address, string city, string countryCode,
        CancellationToken cancellationToken) =>
        LocationMapSource.FindAsync(httpClient, address, city, countryCode, cancellationToken);

    /// <inheritdoc />
    public event EventHandler? DataChanged;

    /// <inheritdoc />
    public IDictionary<string, Type> ItemPropertyModels { get; } =
        new Dictionary<string, Type>(StringComparer.Ordinal)
        {
            [LocationReference.PropertyKey] = typeof(LocationReference),
            [ItemLocation.PropertyKey] = typeof(ItemLocation)
        };

    /// <inheritdoc />
    public IDictionary<string, Type> CatalogPropertyModels { get; } =
        new Dictionary<string, Type>(StringComparer.Ordinal)
        {
            [LocationDefinitions.PropertyKey] = typeof(LocationDefinitions)
        };

    /// <inheritdoc />
    public IReadOnlyList<PluginConfigurationDescriptor> Configurations =>
        [new(OptionsPageId, GetText(LocationsKeys.Locations), Order: -50)];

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
        var viewModel = new LocationsManagerViewModel(draft, AskDeleteAsync);
        var view = new LocationsView
        {
            DataContext = viewModel,
            ApplyLocationEdits = () =>
            {
                draft.Apply();
                NotifyDataChanged();
            },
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
    public IReadOnlyList<EntryDecoration> GetEntryDecorations(IReadOnlyList<CatalogItem> entries) => [];

    /// <inheritdoc />
    public IReadOnlyList<DetailsColumnContribution> GetDetailsColumns() =>
    [
        new(
            ColumnKey,
            GetText(LocationsKeys.LocationColumn),
            56,
            EffectiveLocationName)
    ];

    /// <inheritdoc />
    public IReadOnlyList<AdvancedSearchFieldContribution> GetAdvancedSearchFields() =>
    [
        new(
            ColumnKey,
            GetText(LocationsKeys.LocationColumn),
            entry => EffectiveLocationName(entry) is not null,
            EffectiveLocationName)
    ];

    /// <inheritdoc />
    public IReadOnlyList<EntryCommandContribution> GetEntryCommands() =>
    [
        new(AssignLocationCommandId, GetText(LocationsKeys.AssignLocation), 60),
        new(ClearLocationCommandId, GetText(LocationsKeys.ClearLocation), 61)
        {
            AppliesTo = HasDirectLocation
        }
    ];

    /// <inheritdoc />
    public Task<bool> ExecuteEntryCommandAsync(string commandId, CatalogItem entry,
        CancellationToken cancellationToken = default) =>
        ExecuteEntryCommandAsync(commandId, [entry], cancellationToken);

    /// <inheritdoc />
    public async Task<bool> ExecuteEntryCommandAsync(string commandId, IReadOnlyList<CatalogItem> entries,
        CancellationToken cancellationToken = default)
    {
        if (entries.Count == 0)
        {
            return false;
        }

        if (string.Equals(commandId, AssignLocationCommandId, StringComparison.OrdinalIgnoreCase))
        {
            return await AssignLocationAsync(entries, cancellationToken);
        }

        if (string.Equals(commandId, ClearLocationCommandId, StringComparison.OrdinalIgnoreCase))
        {
            return await ClearLocationAsync(entries, cancellationToken);
        }

        return false;
    }

    internal IReadOnlyList<LocationPickerOption> GetLocationChoices(string catalogId)
    {
        if (catalogs is null)
        {
            return GetLocationChoices([], new Dictionary<string, ItemLocation>(StringComparer.Ordinal));
        }

        try
        {
            using var repository = catalogs[catalogId];
            return GetLocationChoices(repository.Items.ToList(),
                LoadLocations(repository));
        }
        catch (Exception)
        {
            return GetLocationChoices([], new Dictionary<string, ItemLocation>(StringComparer.Ordinal));
        }
    }

    private IReadOnlyList<LocationPickerOption> GetLocationChoices(IReadOnlyList<CatalogItem> records,
        IReadOnlyDictionary<string, ItemLocation> catalogLocations)
    {
        var choices = new List<LocationPickerOption>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var takenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var location in catalogLocations.Values
                     .OrderBy(static location => location.Name, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static location => location.SourceId, StringComparer.Ordinal))
        {
            AddSnapshotChoice(choices, names, takenIds, location);
        }

        foreach (var location in records
                     .Select(record => ReadDirectLocation(record, catalogLocations))
                     .Where(static location => location is not null)
                     .Select(static location => location!)
                     .Where(location => string.IsNullOrWhiteSpace(location.SourceId) ||
                         !catalogLocations.ContainsKey(location.SourceId.Trim()))
                     .OrderBy(static location => location.Name, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(static location => location.SourceId, StringComparer.Ordinal))
        {
            AddSnapshotChoice(choices, names, takenIds, location);
        }

        foreach (var preset in presets.Read().Values
                     .OrderBy(static location => location.Name, StringComparer.OrdinalIgnoreCase))
        {
            var name = preset.Name.Trim();
            if (name.Length == 0 || names.Contains(name))
            {
                continue;
            }

            var sourceId = LocationSnapshotFactory.BuildLocationId(name, takenIds);
            var snapshot = LocationSnapshotFactory.FromPreset(preset, sourceId);
            choices.Add(new LocationPickerOption($"preset:{preset.Id}", name, snapshot));
            names.Add(name);
            takenIds.Add(sourceId);
        }

        return choices.OrderBy(static choice => choice.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private Dictionary<string, ItemLocation> LoadLocations(ICatalog repository)
    {
        var locations = new Dictionary<string, ItemLocation>(StringComparer.Ordinal);
        foreach (var definition in ReadCatalogDefinitions(repository.Properties))
        {
            if (LocationSnapshotFactory.IsValidId(definition.Id) && !string.IsNullOrWhiteSpace(definition.Name))
            {
                locations.TryAdd(definition.Id, definition.ToItemLocation());
            }
        }

        return locations;
    }

    private static LocationDefinitions ReadCatalogDefinitions(PropertiesCollection properties)
    {
        if (!properties.TryGetValue(LocationDefinitions.PropertyKey, out var stored) || stored is null)
        {
            return new LocationDefinitions();
        }

        if (stored is LocationDefinitions definitions)
        {
            return new LocationDefinitions(definitions);
        }

        return LocationDefinitions.TryParse(stored, out var parsed) ? parsed : new LocationDefinitions();
    }

    private static void AddSnapshotChoice(List<LocationPickerOption> choices, HashSet<string> names,
        HashSet<string> takenIds, ItemLocation location)
    {
        var name = location.Name?.Trim();
        if (string.IsNullOrEmpty(name) || !names.Add(name))
        {
            return;
        }

        var id = location.SourceId?.Trim();
        if (!LocationSnapshotFactory.IsValidId(id))
        {
            id = LocationSnapshotFactory.BuildLocationId(name, takenIds);
            location = LocationSnapshotFactory.WithSourceId(location, id);
        }

        choices.Add(new LocationPickerOption(id!, name, location));
        takenIds.Add(id!);
    }

    internal async Task<bool> AssignLocationAsync(IReadOnlyList<CatalogItem> entries,
        CancellationToken cancellationToken = default)
    {
        if (entries.Count == 0 || catalogs is null)
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var repository = catalogs.Active;
        var locations = LoadLocations(repository);
        var choices = GetLocationChoices(repository.Items.ToList(), locations);
        var selectedId = entries
            .Select(entry => ReadDirectLocation(entry, locations)?.SourceId)
            .FirstOrDefault(static id => !string.IsNullOrWhiteSpace(id));
        var choice = await ChooseLocationAsync(choices, selectedId);
        if (choice is null)
        {
            return false;
        }

        var name = choice.Name.Trim();
        var location = locations.Values.FirstOrDefault(existing =>
            string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase));
        if (location is null)
        {
            var sourceId = LocationSnapshotFactory.IsValidId(choice.Snapshot.SourceId)
                ? choice.Snapshot.SourceId!
                : LocationSnapshotFactory.BuildLocationId(name, locations.Keys);
            location = LocationSnapshotFactory.WithSourceId(choice.Snapshot, sourceId) with { Name = name };
            locations[sourceId] = location;
        }

        var catalogDefinitions = ReadCatalogDefinitions(repository.Properties);
        var catalogIds = catalogDefinitions.Select(static definition => definition.Id)
            .ToHashSet(StringComparer.Ordinal);
        var definitionsChanged = locations.Count != catalogDefinitions.Count ||
            locations.Keys.Any(id => !catalogIds.Contains(id));
        if (definitionsChanged)
        {
            var updatedDefinitions = new LocationDefinitions(locations.Values
                .OrderBy(static item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(static item => item.SourceId, StringComparer.Ordinal)
                .Select(LocationDefinition.FromItemLocation));
            repository.Properties[LocationDefinitions.PropertyKey] = updatedDefinitions;
            await repository.SaveAsync(cancellationToken);
        }

        var snapshot = location;
        var changed = definitionsChanged;
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await SetEntryLocationAsync(repository, entry.Id, snapshot.SourceId, cancellationToken) > 0)
            {
                changed = true;
            }
        }

        if (changed)
        {
            NotifyDataChanged();
        }

        return changed;
    }

    internal async Task<bool> ClearLocationAsync(IReadOnlyList<CatalogItem> entries,
        CancellationToken cancellationToken = default)
    {
        if (entries.Count == 0 || catalogs is null)
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var repository = catalogs.Active;
        var changed = false;
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!HasDirectLocation(entry))
            {
                continue;
            }

            if (await SetEntryLocationAsync(repository, entry.Id, null, cancellationToken) > 0)
            {
                changed = true;
            }
        }

        if (changed)
        {
            NotifyDataChanged();
        }

        return changed;
    }

    private static Task<int> SetEntryLocationAsync(ICatalog repository, string entryId,
        string? locationId, CancellationToken cancellationToken)
    {
        var targetId = entryId;
        var reference = locationId is null ? null : new LocationReference { Id = locationId };
        return repository.Items
            .Where(record => record.Id == targetId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(record => record.Properties[LocationReference.PropertyKey], reference)
                .SetProperty(record => record.Properties[ItemLocation.PropertyKey], null),
                cancellationToken);
    }

    private string? EffectiveLocationName(CatalogItem entry)
    {
        if (catalogs is not null)
        {
            try
            {
                using var repository = catalogs.Active;
                var snapshot = GetResolutionSnapshot(repository);
                return ResolveEffectiveName(entry, snapshot);
            }
            catch (Exception)
            {
                // Fall back to the entry snapshot when catalog storage is unavailable.
            }
        }

        return ResolveEffectiveName(entry, new ResolutionSnapshot(string.Empty, DateTime.MinValue,
            new Dictionary<string, CatalogItem>(StringComparer.Ordinal),
            new Dictionary<string, ItemLocation>(StringComparer.Ordinal)));
    }

    private ResolutionSnapshot GetResolutionSnapshot(ICatalog repository)
    {
        var catalogId = repository.Id;
        lock (snapshotGate)
        {
            if (resolutionSnapshot is { } cached &&
                string.Equals(cached.CatalogId, catalogId, StringComparison.Ordinal) &&
                DateTime.UtcNow - cached.CreatedAtUtc < ResolutionSnapshotLifetime)
            {
                return cached;
            }
        }

        var locations = LoadLocations(repository);
        var records = repository.Items.ToList()
            .GroupBy(static record => record.Id, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.First(), StringComparer.Ordinal);
        var snapshot = new ResolutionSnapshot(catalogId, DateTime.UtcNow, records, locations);
        lock (snapshotGate)
        {
            resolutionSnapshot = snapshot;
        }

        return snapshot;
    }

    private static string? ResolveEffectiveName(CatalogItem entry, ResolutionSnapshot snapshot)
    {
        var current = entry;
        var visited = new HashSet<string>(StringComparer.Ordinal);
        for (var depth = 0; current is not null && depth <= 10_000; depth++)
        {
            if (!visited.Add(current.Id))
            {
                break;
            }

            if (ReadDirectLocation(current, snapshot.Locations) is { } direct)
            {
                return ResolveItemName(direct, snapshot.Locations);
            }

            if (string.IsNullOrEmpty(current.ParentId) ||
                !snapshot.Records.TryGetValue(current.ParentId!, out var parent))
            {
                return null;
            }

            current = parent;
        }

        return null;
    }

    private static string? ResolveItemName(ItemLocation location,
        IReadOnlyDictionary<string, ItemLocation> definedLocations)
    {
        var sourceId = location.SourceId?.Trim();
        if (!string.IsNullOrEmpty(sourceId) &&
            definedLocations.TryGetValue(sourceId, out var definition) &&
            !string.IsNullOrWhiteSpace(definition.Name))
        {
            return definition.Name.Trim();
        }

        var name = location.Name?.Trim();
        return string.IsNullOrEmpty(name) ? null : name;
    }

    private static bool HasDirectLocation(CatalogItem entry) =>
        entry.Properties.ContainsKey(LocationReference.PropertyKey) ||
        entry.Properties.ContainsKey(ItemLocation.PropertyKey);

    private static ItemLocation? ReadDirectLocation(CatalogItem entry,
        IReadOnlyDictionary<string, ItemLocation>? definitions = null)
    {
        var snapshot = entry.Properties.TryGetValue(ItemLocation.PropertyKey, out var raw) && !IsProtected(raw)
            ? ItemLocation.Read(raw)
            : null;
        if (!entry.Properties.TryGetValue(LocationReference.PropertyKey, out var referenceValue) ||
            IsProtected(referenceValue) ||
            !LocationReference.TryParse(referenceValue, out var reference))
        {
            return snapshot;
        }

        if (definitions is not null && definitions.TryGetValue(reference.Id, out var definition))
        {
            return definition;
        }

        return snapshot is null ? new ItemLocation { SourceId = reference.Id } : snapshot with { SourceId = reference.Id };
    }

    private static bool IsProtected(object? value) =>
        value is string text && text.StartsWith(ProtectedPrefix, StringComparison.Ordinal);

    private void NotifyDataChanged()
    {
        lock (snapshotGate)
        {
            resolutionSnapshot = null;
        }

        DataChanged?.Invoke(this, EventArgs.Empty);
    }

    private static async Task<LocationPickerOption?> ShowLocationPickerAsync(
        IReadOnlyList<LocationPickerOption> options, string? selectedId)
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            return null;
        }

        var owner = desktop.Windows.OfType<Window>().FirstOrDefault(static window => window.IsActive)
                    ?? desktop.MainWindow;
        if (owner is null)
        {
            return null;
        }

        var dialog = new LocationPickerWindow(options, selectedId);
        return await dialog.ShowDialog<LocationPickerOption?>(owner);
    }

    private sealed record ResolutionSnapshot(
        string CatalogId,
        DateTime CreatedAtUtc,
        IReadOnlyDictionary<string, CatalogItem> Records,
        IReadOnlyDictionary<string, ItemLocation> Locations);
}
