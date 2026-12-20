using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using SkyCD.Plugin.Feature.Locations.Configuration;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.Plugin.Feature.Locations.Views;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Menu;
using SkyCD.SDK.Properties;
using SkyCD.UI.Localization;
using Xunit;
using SkyCD.SDK.Models;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace SkyCD.Plugin.Feature.Locations.Tests;

public sealed class LocationsCatalogOwnershipTests : IDisposable
{
    private const string PresetCollection = "location-presets";

    public LocationsCatalogOwnershipTests() =>
        LocalizationService.Current.Register(LocationsKeys.Namespace, LocalizationCatalogTests.RegisteredCatalog().GetCatalog);

    public void Dispose() => LocalizationService.Current.Unregister(LocationsKeys.Namespace);

    [Fact]
    public void RegistersItemLocationModelAndParsesStoredGraphsTolerantly()
    {
        var plugin = CreatePlugin(new TestLocationDatabase());

        var itemRegistration = Assert.Single(plugin.ItemPropertyModels);
        Assert.Equal(ItemLocation.PropertyKey, itemRegistration.Key);
        Assert.Equal(typeof(ItemLocation), itemRegistration.Value);
        var catalogRegistration = Assert.Single(plugin.CatalogPropertyModels);
        Assert.Equal(LocationDefinitions.PropertyKey, catalogRegistration.Key);
        Assert.Equal(typeof(LocationDefinitions), catalogRegistration.Value);

        using var document = JsonDocument.Parse("""
            {"sourceId":"archive","name":"Archive","isGeographic":true,"address":"Gedimino 9",
             "countryCode":"LT","city":"Vilnius","floor":"2","unit":"B","latitude":54.6,"longitude":25.2}
            """);
        Assert.True(ItemLocation.TryParse(document.RootElement, out var parsed));
        Assert.Equal("archive", parsed.SourceId);
        Assert.Equal("Archive", parsed.Name);
        Assert.True(parsed.IsGeographic);
        Assert.Equal("Gedimino 9", parsed.Address);
        Assert.Equal("LT", parsed.CountryCode);
        Assert.Equal("Vilnius", parsed.City);
        Assert.Equal("2", parsed.Floor);
        Assert.Equal("B", parsed.Unit);
        Assert.Equal(54.6, parsed.Latitude);
        Assert.Equal(25.2, parsed.Longitude);

        var malformed = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["sourceId"] = "archive",
            ["name"] = 42
        };
        Assert.False(ItemLocation.TryParse(malformed, out var fallback));
        Assert.NotNull(fallback);
        Assert.Null(fallback.SourceId);

        Assert.False(ItemLocation.TryParse("text", out var scalarFallback));
        Assert.NotNull(scalarFallback);

        using var referenceDocument = JsonDocument.Parse("""{"sourceId":"archive"}""");
        Assert.True(ItemLocation.TryParse(referenceDocument.RootElement, out var reference));
        Assert.Equal("archive", reference.SourceId);
        Assert.Null(reference.Name);
    }

    [Fact]
    public async Task AssignsDefinitionReferenceAndClearsThroughRepository()
    {
        var database = new TestLocationDatabase();
        SeedPreset(database, "garage", "Garage", new LocationGeography("High Street 1", 51.5072, -0.1276)
        {
            CountryCode = "GB",
            City = "London",
            Floor = "2",
            Unit = "A"
        });
        var service = new TestCatalogCollection();
        var repository = service.Repository();
        repository.Seed(new CatalogItem("file", "File", CatalogItemKind.File));
        var plugin = CreatePlugin(database, service, (options, _) =>
            Task.FromResult<LocationPickerOption?>(options.Single(option => option.Name == "Garage")));
        var changed = 0;
        plugin.DataChanged += (_, _) => changed++;

        var commands = plugin.ContextMenuContributions;
        var assign = commands.Single(command => command.CommandId == LocationsPlugin.AssignLocationCommandId);
        var clear = commands.Single(command => command.CommandId == LocationsPlugin.ClearLocationCommandId);
        var entry = repository.GetRecord("file")!;
        Assert.True(assign.CanExecute!.Invoke(new MenuCommandAvailabilityContext([entry], true)));
        Assert.False(clear.CanExecute!.Invoke(new MenuCommandAvailabilityContext([entry], true)));

        await plugin.ExecuteMenuCommandAsync(LocationsPlugin.AssignLocationCommandId, new MenuCommandContext { Selection = [entry] });

        Assert.Equal(1, changed);
        var updated = repository.GetRecord("file")!;
        var reference = Assert.IsType<ItemLocation>(updated.Properties[ItemLocation.PropertyKey]);
        Assert.Equal("loc-garage", reference.SourceId);
        Assert.Null(reference.Name);
        var storedDefinitions = Assert.IsType<LocationDefinitions>(
            repository.Properties[LocationDefinitions.PropertyKey]);
        var definition = Assert.Single(storedDefinitions);
        Assert.Equal("loc-garage", definition.Id);
        Assert.Equal("Garage", definition.Name);
        Assert.Equal("High Street 1", definition.Address);
        Assert.True(definition.IsGeographic);
        Assert.Equal("GB", definition.CountryCode);
        Assert.Equal("London", definition.City);
        Assert.Equal("2", definition.Floor);
        Assert.Equal("A", definition.Unit);
        Assert.Equal(51.5072, definition.Latitude);
        Assert.Equal(-0.1276, definition.Longitude);

        var choice = Assert.Single(plugin.GetLocationChoices(repository.Id));
        Assert.Equal("loc-garage", choice.Id);
        Assert.Equal("Garage", choice.Name);
        Assert.Equal("High Street 1", choice.Snapshot.Address);

        var column = Assert.Single(plugin.DetailsColumns);
        var field = Assert.Single(plugin.DetailsColumns);
        Assert.Equal("Garage", column.GetValue(updated));
        Assert.Equal("Garage", field.GetValue(updated));
        Assert.True(field.BuildFilter(CatalogComparisonMethod.IsPresent, string.Empty).Compile()(updated));

        Assert.True(clear.CanExecute!.Invoke(new MenuCommandAvailabilityContext([updated], true)));
        await plugin.ExecuteMenuCommandAsync(LocationsPlugin.ClearLocationCommandId, new MenuCommandContext { Selection = [updated] });
        Assert.Equal(2, changed);
        var cleared = repository.GetRecord("file")!;
        Assert.False(cleared.Properties.ContainsKey(ItemLocation.PropertyKey));
        Assert.Null(column.GetValue(cleared));
        Assert.False(field.BuildFilter(CatalogComparisonMethod.IsPresent, string.Empty).Compile()(cleared));
        var clearedChoice = Assert.Single(plugin.GetLocationChoices(repository.Id));
        Assert.Equal("loc-garage", clearedChoice.Id);
        Assert.Equal("loc-garage", clearedChoice.Snapshot.SourceId);
    }

    [Fact]
    public async Task ReusesLegacySnapshotAsDefinitionForRepeatedPresetChoiceAndSkipsDuplicatePresetNames()
    {
        var database = new TestLocationDatabase();
        SeedPreset(database, "office-preset", "Office");
        SeedPreset(database, "attic", "Attic");
        var service = new TestCatalogCollection();
        var repository = service.Repository();
        repository.Seed(new CatalogItem("one", "One", CatalogItemKind.File)
        {
            Properties = new PropertiesCollection
            {
                [ItemLocation.PropertyKey] = new ItemLocation
                {
                    SourceId = "loc-office",
                    Name = "Office",
                    Address = "Main Street"
                }
            }
        });
        repository.Seed(new CatalogItem("two", "Two", CatalogItemKind.File));
        var targetName = "Office";
        var plugin = CreatePlugin(database, service, (options, _) =>
            Task.FromResult<LocationPickerOption?>(options.Single(option => option.Name == targetName)));

        var choices = plugin.GetLocationChoices(repository.Id);
        Assert.Equal(["Attic", "Office"], choices.Select(choice => choice.Name));
        var office = choices.Single(choice => choice.Name == "Office");
        Assert.Equal("loc-office", office.Id);
        Assert.Equal("Main Street", office.Snapshot.Address);
        Assert.Equal("preset:attic", choices.Single(choice => choice.Name == "Attic").Id);

        Assert.True(await plugin.AssignLocationAsync([repository.GetRecord("one")!]));
        targetName = "Attic";
        Assert.True(await plugin.AssignLocationAsync([repository.GetRecord("two")!]));
        targetName = "Office";
        Assert.True(await plugin.AssignLocationAsync([repository.GetRecord("two")!]));

        var first = repository.GetRecord("one")!;
        var second = repository.GetRecord("two")!;
        Assert.Equal("loc-office", Assert.IsType<ItemLocation>(first.Properties[ItemLocation.PropertyKey]).SourceId);
        Assert.Equal("loc-office", Assert.IsType<ItemLocation>(second.Properties[ItemLocation.PropertyKey]).SourceId);
        var definitions = Assert.IsType<LocationDefinitions>(
            repository.Properties[LocationDefinitions.PropertyKey]);
        Assert.Equal(["loc-attic", "loc-office"], definitions.Select(definition => definition.Id));
        var definition = definitions.Single(item => item.Id == "loc-office");
        Assert.Equal("Office", definition.Name);
        Assert.Equal("Main Street", definition.Address);
    }

    [Fact]
    public async Task InheritedLocationFollowsParentReferenceChangesOverridesAndClear()
    {
        var database = new TestLocationDatabase();
        SeedPreset(database, "garage", "Garage", new LocationGeography("High Street 1", null, null));
        SeedPreset(database, "attic", "Attic", null);
        SeedPreset(database, "workshop", "Workshop", null);
        var service = new TestCatalogCollection();
        var repository = service.Repository();
        repository.Seed(new CatalogItem("folder", "Folder", CatalogItemKind.Folder));
        repository.Seed(new CatalogItem("child", "Child", CatalogItemKind.File) { ParentId = "folder" });
        repository.Seed(new CatalogItem("grandchild", "Grandchild", CatalogItemKind.File) { ParentId = "child" });
        var selectedName = "Garage";
        var plugin = CreatePlugin(database, service, (options, _) =>
            Task.FromResult<LocationPickerOption?>(options.Single(option => option.Name == selectedName)));
        var column = Assert.Single(plugin.DetailsColumns);

        Assert.True(await plugin.AssignLocationAsync([repository.GetRecord("folder")!]));
        Assert.Equal("Garage", column.GetValue(repository.GetRecord("folder")!));
        Assert.Equal("Garage", column.GetValue(repository.GetRecord("child")!));
        Assert.Equal("Garage", column.GetValue(repository.GetRecord("grandchild")!));

        selectedName = "Workshop";
        Assert.True(await plugin.AssignLocationAsync([repository.GetRecord("folder")!]));
        Assert.Equal("Workshop", column.GetValue(repository.GetRecord("folder")!));
        Assert.Equal("Workshop", column.GetValue(repository.GetRecord("child")!));
        Assert.Equal("Workshop", column.GetValue(repository.GetRecord("grandchild")!));

        selectedName = "Attic";
        Assert.True(await plugin.AssignLocationAsync([repository.GetRecord("child")!]));
        Assert.Equal("Workshop", column.GetValue(repository.GetRecord("folder")!));
        Assert.Equal("Attic", column.GetValue(repository.GetRecord("child")!));
        Assert.Equal("Attic", column.GetValue(repository.GetRecord("grandchild")!));

        Assert.True(await plugin.ClearLocationAsync([repository.GetRecord("child")!]));
        Assert.Equal("Workshop", column.GetValue(repository.GetRecord("child")!));
        Assert.Equal("Workshop", column.GetValue(repository.GetRecord("grandchild")!));
    }

    [Fact]
    public async Task PresetRenameDoesNotChangeExistingCatalogDefinitions()
    {
        var database = new TestLocationDatabase();
        var presets = database.OpenCollection(PresetCollection);
        SeedPreset(database, "garage", "Garage", new LocationGeography("High Street 1", null, null));
        var service = new TestCatalogCollection();
        var repository = service.Repository();
        repository.Seed(new CatalogItem("file", "File", CatalogItemKind.File));
        var plugin = CreatePlugin(database, service, (options, _) =>
            Task.FromResult<LocationPickerOption?>(options.Single(option => option.Name == "Garage")));
        var column = Assert.Single(plugin.DetailsColumns);

        Assert.True(await plugin.AssignLocationAsync([repository.GetRecord("file")!]));
        presets.Upsert("garage", new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["name"] = "Workshop",
            ["address"] = "High Street 1"
        });

        Assert.Equal("Garage", column.GetValue(repository.GetRecord("file")!));
        var choices = plugin.GetLocationChoices(repository.Id);
        Assert.Equal(["Garage", "Workshop"], choices.Select(choice => choice.Name));
        Assert.Equal("loc-garage", choices.Single(choice => choice.Name == "Garage").Id);
        Assert.Equal("preset:garage", choices.Single(choice => choice.Name == "Workshop").Id);
    }

    [Fact]
    public async Task ResolvesItemLocationReferencesAgainstImportedDefinitionArrays()
    {
        var database = new TestLocationDatabase();
        var service = new TestCatalogCollection();
        var repository = service.Repository();
        using var definitionsJson = JsonDocument.Parse("""
            [{"id":"loc-garage","name":"Archive","isGeographic":true,"address":"Gedimino 9"}]
            """);
        repository.SetProperties(new PropertiesCollection
        {
            [LocationDefinitions.PropertyKey] = definitionsJson.RootElement.Clone()
        });
        repository.Seed(new CatalogItem("file", "File", CatalogItemKind.File)
        {
            Properties = new PropertiesCollection
            {
                [ItemLocation.PropertyKey] = new ItemLocation { SourceId = "loc-garage" }
            }
        });
        var plugin = CreatePlugin(database, service);
        var column = Assert.Single(plugin.DetailsColumns);

        Assert.Equal("Archive", column.GetValue(repository.GetRecord("file")!));
        var choice = Assert.Single(plugin.GetLocationChoices(repository.Id));
        Assert.Equal("loc-garage", choice.Id);
        Assert.Equal("Archive", choice.Name);
        Assert.Equal("Gedimino 9", choice.Snapshot.Address);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task CatalogDefinitionNameTakesPrecedenceOverLegacyItemSnapshot()
    {
        var database = new TestLocationDatabase();
        var service = new TestCatalogCollection();
        var repository = service.Repository();
        repository.SetProperties(new PropertiesCollection
        {
            [LocationDefinitions.PropertyKey] = new LocationDefinitions
            {
                new()
                {
                    Id = "loc-garage",
                    Name = "Archive",
                    IsGeographic = true,
                    Address = "Gedimino 9"
                }
            }
        });
        repository.Seed(new CatalogItem("file", "File", CatalogItemKind.File)
        {
            Properties = new PropertiesCollection
            {
                [ItemLocation.PropertyKey] = new ItemLocation
                {
                    SourceId = "loc-garage",
                    Name = "Custom garage"
                }
            }
        });
        var plugin = CreatePlugin(database, service);
        var column = Assert.Single(plugin.DetailsColumns);

        Assert.Equal("Archive", column.GetValue(repository.GetRecord("file")!));
        var choice = Assert.Single(plugin.GetLocationChoices(repository.Id));
        Assert.Equal("Archive", choice.Name);
        Assert.Equal("Gedimino 9", choice.Snapshot.Address);
        await Task.CompletedTask;
    }

    [Fact]
    public void ParsesAndSerializesCatalogDefinitionArraysStrictly()
    {
        using var document = JsonDocument.Parse("""
            [{"id":"archive","name":"Archive","isGeographic":true,"address":"Gedimino 9",
              "countryCode":"LT","city":"Vilnius","floor":"2","unit":"B","latitude":54.6,"longitude":25.2}]
            """);
        Assert.True(LocationDefinitions.TryParse(document.RootElement, out var parsed));
        var definition = Assert.Single(parsed);
        Assert.Equal("archive", definition.Id);
        Assert.Equal("Archive", definition.Name);
        Assert.True(definition.IsGeographic);
        Assert.Equal("Gedimino 9", definition.Address);
        Assert.Equal(54.6, definition.Latitude);

        using var serialized = JsonDocument.Parse(JsonSerializer.Serialize(parsed));
        Assert.Equal(JsonValueKind.Array, serialized.RootElement.ValueKind);
        Assert.Equal("archive", serialized.RootElement[0].GetProperty("id").GetString());
        Assert.Equal("2", serialized.RootElement[0].GetProperty("floor").GetString());

        foreach (var json in new[]
                 {
                     """{}""", """null""", """[null]""", """[{"id":"","name":"Shelf"}]""",
                     """[{"id":"a","name":"Shelf"},{"id":"b","name":" shelf "}]""",
                     """[{"id":"a","name":"Shelf","latitude":10}]""",
                     """[{"id":"a","name":"Shelf","isGeographic":"yes"}]"""
                 })
        {
            using var invalid = JsonDocument.Parse(json);
            Assert.False(LocationDefinitions.TryParse(invalid.RootElement, out var fallback));
            Assert.Empty(fallback);
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<LocationDefinitions>(json));
        }
    }

    [Fact]
    public async Task ChoicesAndAssignmentsStayScopedToEachCatalog()
    {
        var database = new TestLocationDatabase();
        var service = new TestCatalogCollection();
        var plugin = CreatePlugin(database, service);
        var temporary = Assert.IsType<TestCatalogRepository>(service.CreateTemporary());
        temporary.Seed(new CatalogItem("file", "File", CatalogItemKind.File)
        {
            Properties = new PropertiesCollection
            {
                [ItemLocation.PropertyKey] = new ItemLocation
                {
                    SourceId = "loc-temp",
                    Name = "Temporary shelf"
                }
            }
        });

        var temporaryChoices = plugin.GetLocationChoices(temporary.Id);
        var choice = Assert.Single(temporaryChoices);
        Assert.Equal("loc-temp", choice.Id);
        Assert.Equal("Temporary shelf", choice.Name);
        Assert.Empty(plugin.GetLocationChoices(TestCatalogCollection.DefaultCatalogId));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task LongPresetNamesProduceBoundedSnapshotSourceIds()
    {
        var database = new TestLocationDatabase();
        var name = new string('界', 300);
        SeedPreset(database, "long", name);
        var service = new TestCatalogCollection();
        var repository = service.Repository();
        repository.Seed(new CatalogItem("file", "File", CatalogItemKind.File));
        var plugin = CreatePlugin(database, service, (options, _) =>
            Task.FromResult<LocationPickerOption?>(options.Single()));

        var choice = Assert.Single(plugin.GetLocationChoices(repository.Id));
        Assert.Equal(name, choice.Name);
        Assert.True(LocationSnapshotFactory.IsValidId(choice.Snapshot.SourceId));
        Assert.InRange(Encoding.UTF8.GetByteCount(choice.Snapshot.SourceId!), 1, 240);

        Assert.True(await plugin.AssignLocationAsync([repository.GetRecord("file")!]));
        var updated = Assert.IsType<ItemLocation>(
            repository.GetRecord("file")!.Properties[ItemLocation.PropertyKey]);
        Assert.Equal(choice.Snapshot.SourceId, updated.SourceId);
        Assert.InRange(Encoding.UTF8.GetByteCount(updated.SourceId!), 1, 240);
        var definition = Assert.Single(Assert.IsType<LocationDefinitions>(
            repository.Properties[LocationDefinitions.PropertyKey]));
        Assert.Equal(updated.SourceId, definition.Id);
    }

    [Fact]
    public async Task UnknownCommandDoesNothingAndOptionsCommitRaisesDataChanged()
    {
        var database = new TestLocationDatabase();
        SeedPreset(database, "garage", "Garage");
        var plugin = CreatePlugin(database);
        var changed = 0;
        plugin.DataChanged += (_, _) => changed++;

        await plugin.ExecuteMenuCommandAsync("missing", new MenuCommandContext { Selection = [new CatalogItem("file", "File", CatalogItemKind.File)] });
        Assert.Equal(0, changed);

        using var page = await plugin.CreatePageAsync(new SkyCD.SDK.Capabilities.Configuration.PluginConfigurationRequest
        {
            ConfigurationId = "locations"
        });
        var view = Assert.IsType<LocationsView>(page.Content);
        var manager = Assert.IsType<LocationsManagerViewModel>(view.DataContext);
        manager.SaveLocation(null, "Attic", null);
        Assert.Equal(0, changed);
        Assert.Null(view.CommitPreparedSettings());
        Assert.Equal(1, changed);
    }

    private static LocationsPlugin CreatePlugin(TestLocationDatabase database, TestCatalogCollection? service = null,
        Func<IReadOnlyList<LocationPickerOption>, string?, Task<LocationPickerOption?>>? choose = null) =>
        new(UnusedHttpClient.Instance, database, catalogs: service)
        {
            ChooseLocationAsync = choose ??
                ((_, _) => Task.FromResult<LocationPickerOption?>(null))
        };

    private static void SeedPreset(TestLocationDatabase database, string id, string name,
        LocationGeography? geography = null)
    {
        var fields = new Dictionary<string, object?>(StringComparer.Ordinal) { ["name"] = name };
        if (geography is not null)
        {
            fields["address"] = geography.Address;
            fields["latitude"] = geography.Latitude;
            fields["longitude"] = geography.Longitude;
            fields["countryCode"] = geography.CountryCode;
            fields["city"] = geography.City;
            fields["floor"] = geography.Floor;
            fields["unit"] = geography.Unit;
        }

        database.OpenCollection(PresetCollection).Upsert(id, fields);
    }
}
