using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using SkyCD.Plugin.Feature.Locations.Configuration;
using SkyCD.Plugin.Feature.Locations.Exceptions;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.Plugin.Feature.Locations.Sources;
using SkyCD.Plugin.Feature.Locations.Storage;
using SkyCD.Plugin.Feature.Locations.Views;
using SkyCD.SDK.Capabilities;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Networking;
using SkyCD.SDK.Extensions;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.Services;
using SkyCD.UI.Dialogs;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.Locations;

/// <summary>Manages reusable location presets, catalog location definitions and item location assignments.</summary>
public sealed class LocationsPlugin :
    ICatalogFeaturePluginCapability,
    IPluginConfigurationCapability,
    ICatalogPropertyModelProvider,
    ICatalogMetadataProvider,
    ICatalogImportPluginCapability
{
    private const string OptionsPageId = "locations";
    private const string ColumnKey = "location";
    private const string DefinitionsCollectionName = "location-definitions";
    private const string MetadataSectionName = "locationDefinitions";
    private const string ProtectedPrefix = "skycd:protected:v1:";

    /// <summary>Command id that assigns a location to the selected catalog entries.</summary>
    public const string AssignLocationCommandId = "locations.assign";

    /// <summary>Command id that clears the direct location assignment from the selected catalog entries.</summary>
    public const string ClearLocationCommandId = "locations.clear";

    private static readonly TimeSpan ResolutionSnapshotLifetime = TimeSpan.FromMilliseconds(250);
    private static readonly IReadOnlyDictionary<string, LocationDefinition> EmptyDefinitions =
        new Dictionary<string, LocationDefinition>(StringComparer.Ordinal);
    private static readonly IReadOnlyDictionary<string, JsonElement> EmptyMetadata =
        new Dictionary<string, JsonElement>(StringComparer.Ordinal);

    private static readonly EmbeddedTranslationCatalog Catalogs =
        new(typeof(LocationsPlugin).Assembly, "SkyCD.Plugin.Feature.Locations.Translations.");

    private readonly ITranslationService? text;
    private readonly IHttpClient httpClient;
    private readonly INetworkAvailability? networkAvailability;
    private readonly ICatalogService? catalogService;
    private readonly LocationStore presets;
    private readonly LocationDefinitionStore definitions;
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
        ICatalogService? catalogService = null)
    {
        text = translations;
        this.httpClient = httpClient;
        this.networkAvailability = networkAvailability;
        this.catalogService = catalogService;
        presets = new LocationStore(database.OpenCollection("location-presets"));
        definitions = new LocationDefinitionStore(
            database.OpenCollection(DefinitionsCollectionName), LoadLegacyDefinitions);
        translations?.RegisterCatalog(Catalogs);
    }

    private IReadOnlyList<LocationDefinition> LoadLegacyDefinitions(string catalogId)
    {
        if (catalogService is null)
        {
            return [];
        }

        try
        {
            using var current = catalogService.GetCatalogRepository();
            if (!string.Equals(current.Id, catalogId, StringComparison.Ordinal))
            {
                return [];
            }

            var legacy = catalogService.OpenCatalogCollection("locations");
            if (legacy is null)
            {
                return [];
            }

            return legacy.GetAll()
                .Select(static record => LocationDefinitionFactory.DecodeDefinitionFields(record.Fields))
                .Where(static location => location is not null)
                .Select(static location => location!)
                .ToArray();
        }
        catch (Exception)
        {
            return [];
        }
    }

    internal Task<LocationSearchResult[]> FindAddressAsync(string address, string city, string countryCode,
        CancellationToken cancellationToken) =>
        LocationMapSource.FindAsync(httpClient, address, city, countryCode, cancellationToken);

    /// <inheritdoc />
    public event EventHandler? DataChanged;

    /// <inheritdoc />
    public IDictionary<string, Type> PropertyModels { get; } =
        new Dictionary<string, Type>(StringComparer.Ordinal)
        {
            [ItemLocation.PropertyKey] = typeof(ItemLocation)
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
    public IReadOnlyList<EntryDecoration> GetEntryDecorations(IReadOnlyList<CatalogRecord> entries) => [];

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
            AppliesTo = entry => entry.Properties.ContainsKey(ItemLocation.PropertyKey)
        }
    ];

    /// <inheritdoc />
    public Task<bool> ExecuteEntryCommandAsync(string commandId, CatalogRecord entry,
        CancellationToken cancellationToken = default) =>
        ExecuteEntryCommandAsync(commandId, [entry], cancellationToken);

    /// <inheritdoc />
    public async Task<bool> ExecuteEntryCommandAsync(string commandId, IReadOnlyList<CatalogRecord> entries,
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

    /// <inheritdoc />
    public IReadOnlyDictionary<string, object?> GetCatalogMetadata(string catalogId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(catalogId);
        var locations = definitions.Read(catalogId);
        if (catalogService is not null)
        {
            try
            {
                using var repository = catalogService.GetCatalogRepository(catalogId);
                var records = repository.QueryDocuments().ToList();
                if (MergeDefinitionsFromEntries(locations, records))
                {
                    definitions.Replace(catalogId, locations.Values);
                }
            }
            catch (Exception)
            {
                // Export still carries the definitions the plugin already knows.
            }
        }

        var metadata = locations.Values
            .OrderBy(static location => location.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static location => location.Id, StringComparer.Ordinal)
            .Select(static location => location.ToMetadata())
            .ToArray();
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            [MetadataSectionName] = metadata
        };
    }

    /// <inheritdoc />
    public Task<ImportOutcome?> OnEntriesImportedAsync(IReadOnlyList<CatalogRecord> entries,
        CancellationToken cancellationToken = default) =>
        OnCatalogImportedAsync(entries, EmptyMetadata, cancellationToken);

    /// <inheritdoc />
    public Task<ImportOutcome?> OnCatalogImportedAsync(IReadOnlyList<CatalogRecord> entries,
        IReadOnlyDictionary<string, JsonElement> metadata, CancellationToken cancellationToken = default)
    {
        string? catalogId = null;
        if (catalogService is not null)
        {
            try
            {
                using var repository = catalogService.GetCatalogRepository();
                catalogId = repository.Id;
            }
            catch (Exception)
            {
                // Without a bound catalog the import pass has no storage key.
            }
        }

        return catalogId is null
            ? Task.FromResult<ImportOutcome?>(null)
            : OnCatalogImportedAsync(entries, metadata, catalogId, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ImportOutcome?> OnCatalogImportedAsync(IReadOnlyList<CatalogRecord> entries,
        IReadOnlyDictionary<string, JsonElement> metadata, string catalogId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentException.ThrowIfNullOrWhiteSpace(catalogId);
        cancellationToken.ThrowIfCancellationRequested();

        var parsed = TryReadMetadata(metadata);
        var sourceIds = parsed?.Select(static location => location.Id).ToHashSet(StringComparer.Ordinal);
        var target = parsed is not null
            ? parsed.ToDictionary(static location => location.Id, StringComparer.Ordinal)
            : definitions.Read(catalogId);
        var definitionsChanged = parsed is not null;
        var additions = false;
        var updates = new List<(string EntryId, ItemLocation Location)>();
        var affected = 0;
        var invalidEntries = new List<string>();

        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!entry.Properties.TryGetValue(ItemLocation.PropertyKey, out var raw) ||
                ItemLocation.Read(raw) is not { } item)
            {
                continue;
            }

            affected++;
            var resolved = BindImportedLocation(item, sourceIds, target, ref additions);
            if (!Equals(resolved, item))
            {
                updates.Add((entry.Id, resolved));
            }
        }

        if (definitionsChanged || additions)
        {
            definitions.Replace(catalogId, target.Values);
        }

        if (updates.Count > 0 && catalogService is not null)
        {
            try
            {
                using var repository = catalogService.GetCatalogRepository(catalogId);
                foreach (var (entryId, location) in updates)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        await SetEntryLocationAsync(repository, entryId, location, cancellationToken);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception exception)
                    {
                        PluginFailure.Publish(GetType(), "import", exception);
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(GetType(), "import", exception);
            }
        }

        if (parsed is null && affected == 0)
        {
            return null;
        }

        if (definitionsChanged || additions || updates.Count > 0)
        {
            NotifyDataChanged();
        }

        return new ImportOutcome([], affected);
    }

    internal IReadOnlyList<LocationPickerOption> GetLocationChoices(string catalogId)
    {
        var locations = definitions.Read(catalogId);
        var choices = locations.Values
            .OrderBy(static location => location.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static location => location.Id, StringComparer.Ordinal)
            .Select(static location => new LocationPickerOption(location.Id, location.Name, location))
            .ToList();
        var names = choices.Select(static choice => choice.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var preset in presets.Read().Values
                     .OrderBy(static location => location.Name, StringComparer.OrdinalIgnoreCase))
        {
            var definition = LocationDefinitionFactory.FromPreset(preset);
            if (definition.Name.Length > 0 && names.Add(definition.Name))
            {
                choices.Add(new LocationPickerOption($"preset:{preset.Id}", definition.Name, preset: preset));
            }
        }

        return choices.OrderBy(static choice => choice.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal async Task<bool> AssignLocationAsync(IReadOnlyList<CatalogRecord> entries,
        CancellationToken cancellationToken = default)
    {
        if (entries.Count == 0 || catalogService is null)
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var repository = catalogService.GetCatalogRepository();
        var catalogId = repository.Id;
        var choices = GetLocationChoices(catalogId);
        var selectedId = entries
            .Select(entry => ReadDirectLocation(entry)?.SourceId)
            .FirstOrDefault(static id => !string.IsNullOrWhiteSpace(id));
        var choice = await ChooseLocationAsync(choices, selectedId);
        if (choice is null)
        {
            return false;
        }

        var definition = choice.Definition;
        if (definition is null && choice.Preset is { } preset)
        {
            definition = definitions.GetOrCreate(catalogId, LocationDefinitionFactory.FromPreset(preset));
        }

        if (definition is null)
        {
            return false;
        }

        var snapshot = definition.ToItemLocation();
        var changed = false;
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await SetEntryLocationAsync(repository, entry.Id, snapshot, cancellationToken) > 0)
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

    internal async Task<bool> ClearLocationAsync(IReadOnlyList<CatalogRecord> entries,
        CancellationToken cancellationToken = default)
    {
        if (entries.Count == 0 || catalogService is null)
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var repository = catalogService.GetCatalogRepository();
        var changed = false;
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!entry.Properties.ContainsKey(ItemLocation.PropertyKey))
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

    private static Task<int> SetEntryLocationAsync(ICatalogRepository repository, string entryId,
        ItemLocation? location, CancellationToken cancellationToken)
    {
        var targetId = entryId;
        return repository.QueryDocuments()
            .Where(record => record.Id == targetId)
            .ExecuteUpdateAsync(setters =>
                setters.SetProperty(record => record.Properties[ItemLocation.PropertyKey], location),
                cancellationToken);
    }

    private static IReadOnlyList<LocationDefinition>? TryReadMetadata(
        IReadOnlyDictionary<string, JsonElement> metadata)
    {
        if (!TryGetMetadataSection(metadata, out var section))
        {
            return null;
        }

        return LocationDefinition.ParseMetadata(section);
    }

    private static bool TryGetMetadataSection(IReadOnlyDictionary<string, JsonElement> metadata,
        out JsonElement section)
    {
        if (metadata.TryGetValue(MetadataSectionName, out section))
        {
            return true;
        }

        foreach (var pair in metadata)
        {
            if (string.Equals(pair.Key, MetadataSectionName, StringComparison.OrdinalIgnoreCase))
            {
                section = pair.Value;
                return true;
            }
        }

        section = default;
        return false;
    }

    private static ItemLocation BindImportedLocation(ItemLocation item,
        IReadOnlySet<string>? sourceIds, Dictionary<string, LocationDefinition> target,
        ref bool additions)
    {
        LocationDefinition? location = null;
        if (item.SourceId is { } sourceId &&
            sourceIds?.Contains(sourceId) == true &&
            target.TryGetValue(sourceId, out var byId))
        {
            location = byId;
        }

        if (location is null && item.Name?.Trim() is { Length: > 0 } name)
        {
            location = target.Values.FirstOrDefault(existing =>
                string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase));
            if (location is null)
            {
                var candidate = LocationDefinitionFactory.FromItem(item);
                location = LocationDefinitionFactory.FromStored(candidate,
                    LocationDefinitionFactory.BuildLocationId(candidate.Name, target.Values));
                target[location.Id] = location;
                additions = true;
            }
        }

        if (location is not null)
        {
            return location.ToItemLocation();
        }

        if (item.SourceId is { } unboundId && target.ContainsKey(unboundId))
        {
            return item with { SourceId = null };
        }

        return item;
    }

    private static bool MergeDefinitionsFromEntries(Dictionary<string, LocationDefinition> locations,
        IReadOnlyList<CatalogRecord> records)
    {
        var changed = false;
        foreach (var record in records)
        {
            if (!record.Properties.TryGetValue(ItemLocation.PropertyKey, out var raw) ||
                ItemLocation.Read(raw) is not { } item)
            {
                continue;
            }

            var sourceId = item.SourceId?.Trim();
            if (!string.IsNullOrEmpty(sourceId) && locations.ContainsKey(sourceId))
            {
                continue;
            }

            var name = item.Name?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            if (locations.Values.Any(location =>
                    string.Equals(location.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var candidate = LocationDefinitionFactory.FromItem(item);
            var id = !string.IsNullOrEmpty(sourceId) && LocationDefinitionFactory.IsValidId(sourceId)
                ? sourceId
                : LocationDefinitionFactory.BuildLocationId(name, locations.Values);
            var definition = LocationDefinitionFactory.FromStored(candidate, id);
            locations[id] = definition;
            changed = true;
        }

        return changed;
    }

    private string? EffectiveLocationName(CatalogRecord entry)
    {
        if (catalogService is not null)
        {
            try
            {
                using var repository = catalogService.GetCatalogRepository();
                var snapshot = GetResolutionSnapshot(repository);
                return ResolveEffectiveName(entry, snapshot);
            }
            catch (Exception)
            {
                // Fall back to the entry snapshot when catalog storage is unavailable.
            }
        }

        return ResolveEffectiveName(entry, new ResolutionSnapshot(string.Empty, DateTime.MinValue,
            new Dictionary<string, CatalogRecord>(StringComparer.Ordinal), EmptyDefinitions));
    }

    private ResolutionSnapshot GetResolutionSnapshot(ICatalogRepository repository)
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

        var locations = definitions.Read(catalogId);
        var records = repository.QueryDocuments().ToList()
            .GroupBy(static record => record.Id, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.First(), StringComparer.Ordinal);
        var snapshot = new ResolutionSnapshot(catalogId, DateTime.UtcNow, records, locations);
        lock (snapshotGate)
        {
            resolutionSnapshot = snapshot;
        }

        return snapshot;
    }

    private static string? ResolveEffectiveName(CatalogRecord entry, ResolutionSnapshot snapshot)
    {
        var current = entry;
        var visited = new HashSet<string>(StringComparer.Ordinal);
        for (var depth = 0; current is not null && depth <= 10_000; depth++)
        {
            if (!visited.Add(current.Id))
            {
                break;
            }

            if (ReadDirectLocation(current) is { } direct)
            {
                return ResolveItemName(direct, snapshot.Definitions);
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
        IReadOnlyDictionary<string, LocationDefinition> definitions)
    {
        var sourceId = location.SourceId?.Trim();
        if (!string.IsNullOrEmpty(sourceId) &&
            definitions.TryGetValue(sourceId, out var definition) &&
            !string.IsNullOrWhiteSpace(definition.Name))
        {
            return definition.Name;
        }

        var name = location.Name?.Trim();
        return string.IsNullOrEmpty(name) ? null : name;
    }

    private static ItemLocation? ReadDirectLocation(CatalogRecord entry) =>
        entry.Properties.TryGetValue(ItemLocation.PropertyKey, out var raw) && !IsProtected(raw)
            ? ItemLocation.Read(raw)
            : null;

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
        IReadOnlyDictionary<string, CatalogRecord> Records,
        IReadOnlyDictionary<string, LocationDefinition> Definitions);
}
