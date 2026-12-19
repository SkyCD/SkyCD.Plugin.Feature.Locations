using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using SkyCD.Plugin.Feature.Locations.Configuration;
using SkyCD.Plugin.Feature.Locations.Exceptions;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.Plugin.Feature.Locations.Storage;
using SkyCD.Plugin.Feature.Locations.Views;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Properties;
using SkyCD.UI.Localization;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace SkyCD.Plugin.Feature.Locations.Tests;

public sealed class LocationsCatalogOwnershipTests : IDisposable
{
    private const string DefinitionsCollection = "location-definitions";
    private const string PresetCollection = "location-presets";

    public LocationsCatalogOwnershipTests() =>
        LocalizationService.Current.Register(LocationsKeys.Namespace, LocalizationCatalogTests.RegisteredCatalog().GetCatalog);

    public void Dispose() => LocalizationService.Current.Unregister(LocationsKeys.Namespace);

    [Fact]
    public void RegistersItemLocationModelAndParsesStoredGraphsTolerantly()
    {
        var plugin = CreatePlugin(new TestLocationDatabase());

        var registration = Assert.Single(plugin.PropertyModels);
        Assert.Equal(ItemLocation.PropertyKey, registration.Key);
        Assert.Equal(typeof(ItemLocation), registration.Value);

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
    }

    [Fact]
    public async Task AssignsFullDefinitionSnapshotAndClearsThroughRepository()
    {
        var database = new TestLocationDatabase();
        SeedPreset(database, "garage", "Garage", new LocationGeography("High Street 1", 51.5072, -0.1276)
        {
            CountryCode = "GB",
            City = "London",
            Floor = "2",
            Unit = "A"
        });
        var service = new TestCatalogService();
        var repository = service.Repository();
        repository.Seed(new CatalogRecord("file", "File", CatalogRecordKind.File));
        var plugin = CreatePlugin(database, service, (options, _) =>
            Task.FromResult<LocationPickerOption?>(options.Single(option => option.Name == "Garage")));
        var changed = 0;
        plugin.DataChanged += (_, _) => changed++;

        var commands = plugin.GetEntryCommands();
        var assign = commands.Single(command => command.CommandId == LocationsPlugin.AssignLocationCommandId);
        var clear = commands.Single(command => command.CommandId == LocationsPlugin.ClearLocationCommandId);
        var entry = repository.GetRecord("file")!;
        Assert.Null(assign.AppliesTo);
        Assert.False(clear.AppliesTo!.Invoke(entry));

        Assert.True(await plugin.ExecuteEntryCommandAsync(LocationsPlugin.AssignLocationCommandId, [entry]));

        Assert.Equal(1, changed);
        var updated = repository.GetRecord("file")!;
        var model = Assert.IsType<ItemLocation>(updated.Properties[ItemLocation.PropertyKey]);
        Assert.Equal("loc-garage", model.SourceId);
        Assert.Equal("Garage", model.Name);
        Assert.True(model.IsGeographic);
        Assert.Equal("High Street 1", model.Address);
        Assert.Equal("GB", model.CountryCode);
        Assert.Equal("London", model.City);
        Assert.Equal("2", model.Floor);
        Assert.Equal("A", model.Unit);
        Assert.Equal(51.5072, model.Latitude);
        Assert.Equal(-0.1276, model.Longitude);

        var definition = Assert.Single(Definitions(database, repository.Id));
        Assert.Equal(definition.Id, model.SourceId);
        Assert.Equal("Garage", definition.Name);
        Assert.Equal("High Street 1", definition.Address);

        var choice = Assert.Single(plugin.GetLocationChoices(repository.Id));
        Assert.Equal("loc-garage", choice.Id);
        Assert.Equal("Garage", choice.Name);

        var column = Assert.Single(plugin.GetDetailsColumns());
        var field = Assert.Single(plugin.GetAdvancedSearchFields());
        Assert.Equal("Garage", column.SelectValue(updated));
        Assert.Equal("Garage", field.SelectValue?.Invoke(updated));
        Assert.True(field.Matches(updated));

        Assert.True(clear.AppliesTo!.Invoke(updated));
        Assert.True(await plugin.ExecuteEntryCommandAsync(LocationsPlugin.ClearLocationCommandId, [updated]));
        Assert.Equal(2, changed);
        var cleared = repository.GetRecord("file")!;
        Assert.False(cleared.Properties.ContainsKey(ItemLocation.PropertyKey));
        Assert.Null(column.SelectValue(cleared));
        Assert.False(field.Matches(cleared));
        Assert.Single(Definitions(database, repository.Id));
    }

    [Fact]
    public async Task ReusesDefinitionForRepeatedPresetChoiceAndSkipsDuplicatePresetNames()
    {
        var database = new TestLocationDatabase();
        SeedPreset(database, "office-preset", "Office");
        SeedPreset(database, "attic", "Attic");
        var service = new TestCatalogService();
        var repository = service.Repository();
        repository.Seed(new CatalogRecord("one", "One", CatalogRecordKind.File));
        repository.Seed(new CatalogRecord("two", "Two", CatalogRecordKind.File));
        var targetName = "Office";
        var plugin = CreatePlugin(database, service, (options, _) =>
            Task.FromResult<LocationPickerOption?>(options.Single(option => option.Name == targetName)));
        var store = new LocationDefinitionStore(database.OpenCollection(DefinitionsCollection));
        store.Save(repository.Id, Definition("loc-office", "Office", "Main Street"));

        var choices = plugin.GetLocationChoices(repository.Id);
        Assert.Equal(["Attic", "Office"], choices.Select(choice => choice.Name));
        Assert.Equal("loc-office", choices.Single(choice => choice.Name == "Office").Id);
        Assert.Equal("preset:attic", choices.Single(choice => choice.Name == "Attic").Id);

        Assert.True(await plugin.AssignLocationAsync([repository.GetRecord("one")!]));
        targetName = "Attic";
        Assert.True(await plugin.AssignLocationAsync([repository.GetRecord("two")!]));
        targetName = "Office";
        Assert.True(await plugin.AssignLocationAsync([repository.GetRecord("two")!]));

        var first = Assert.IsType<ItemLocation>(repository.GetRecord("one")!.Properties[ItemLocation.PropertyKey]);
        var second = Assert.IsType<ItemLocation>(repository.GetRecord("two")!.Properties[ItemLocation.PropertyKey]);
        Assert.Equal("loc-office", first.SourceId);
        Assert.Equal("Main Street", first.Address);
        Assert.Equal("loc-office", second.SourceId);
        Assert.Equal(2, Definitions(database, repository.Id).Count);
    }

    [Fact]
    public async Task InheritedLocationFollowsParentsDefinitionRenamesOverridesAndClear()
    {
        var database = new TestLocationDatabase();
        SeedPreset(database, "garage", "Garage", new LocationGeography("High Street 1", null, null));
        SeedPreset(database, "attic", "Attic", null);
        var service = new TestCatalogService();
        var repository = service.Repository();
        repository.Seed(new CatalogRecord("folder", "Folder", CatalogRecordKind.Folder));
        repository.Seed(new CatalogRecord("child", "Child", CatalogRecordKind.File) { ParentId = "folder" });
        repository.Seed(new CatalogRecord("grandchild", "Grandchild", CatalogRecordKind.File) { ParentId = "child" });
        var selectedName = "Garage";
        var plugin = CreatePlugin(database, service, (options, _) =>
            Task.FromResult<LocationPickerOption?>(options.Single(option => option.Name == selectedName)));
        var column = Assert.Single(plugin.GetDetailsColumns());

        Assert.True(await plugin.AssignLocationAsync([repository.GetRecord("folder")!]));
        Assert.Equal("Garage", column.SelectValue(repository.GetRecord("folder")!));
        Assert.Equal("Garage", column.SelectValue(repository.GetRecord("child")!));
        Assert.Equal("Garage", column.SelectValue(repository.GetRecord("grandchild")!));

        var sourceId = Assert.IsType<ItemLocation>(
            repository.GetRecord("folder")!.Properties[ItemLocation.PropertyKey]).SourceId!;
        var metadata = Metadata($$"""
            {"locationDefinitions":[{"id":"{{sourceId}}","name":"Workshop","isGeographic":true,"address":"High Street 1"}]}
            """);
        await plugin.OnCatalogImportedAsync([], metadata, repository.Id);
        Assert.Equal("Workshop", column.SelectValue(repository.GetRecord("child")!));
        Assert.Equal("Workshop", column.SelectValue(repository.GetRecord("grandchild")!));

        selectedName = "Attic";
        Assert.True(await plugin.AssignLocationAsync([repository.GetRecord("child")!]));
        Assert.Equal("Workshop", column.SelectValue(repository.GetRecord("folder")!));
        Assert.Equal("Attic", column.SelectValue(repository.GetRecord("child")!));
        Assert.Equal("Attic", column.SelectValue(repository.GetRecord("grandchild")!));

        Assert.True(await plugin.ClearLocationAsync([repository.GetRecord("child")!]));
        Assert.Equal("Workshop", column.SelectValue(repository.GetRecord("child")!));
        Assert.Equal("Workshop", column.SelectValue(repository.GetRecord("grandchild")!));
    }

    [Fact]
    public async Task ImportRestoresDefinitionsCanonicalizesEntriesAndRoundTripsMetadata()
    {
        var database = new TestLocationDatabase();
        var service = new TestCatalogService();
        var repository = service.Repository();
        repository.Seed(new CatalogRecord("file", "File", CatalogRecordKind.File)
        {
            Properties = new PropertiesCollection
            {
                [ItemLocation.PropertyKey] = new ItemLocation { SourceId = "archive", Name = "Old name" }
            }
        });
        var plugin = CreatePlugin(database, service);
        var metadata = Metadata("""
            {"locationDefinitions":[{"id":"archive","name":"Archive","isGeographic":true,
              "address":"Gedimino 9","countryCode":"LT","city":"Vilnius","floor":"2","unit":"B",
              "latitude":54.6872,"longitude":25.2797}]}
            """);

        var outcome = await plugin.OnCatalogImportedAsync(
            [repository.GetRecord("file")!], metadata, repository.Id);

        Assert.NotNull(outcome);
        Assert.Equal(1, outcome!.AffectedEntries);
        var updated = Assert.IsType<ItemLocation>(
            repository.GetRecord("file")!.Properties[ItemLocation.PropertyKey]);
        Assert.Equal("archive", updated.SourceId);
        Assert.Equal("Archive", updated.Name);
        Assert.True(updated.IsGeographic);
        Assert.Equal("Gedimino 9", updated.Address);
        Assert.Equal("LT", updated.CountryCode);
        Assert.Equal("Vilnius", updated.City);
        Assert.Equal("2", updated.Floor);
        Assert.Equal("B", updated.Unit);
        Assert.Equal(54.6872, updated.Latitude);
        Assert.Equal(25.2797, updated.Longitude);

        using var serialized = JsonDocument.Parse(JsonSerializer.Serialize(plugin.GetCatalogMetadata(repository.Id)));
        var exported = Assert.Single(serialized.RootElement.GetProperty("locationDefinitions").EnumerateArray());
        Assert.Equal("archive", exported.GetProperty("id").GetString());
        Assert.Equal("Archive", exported.GetProperty("name").GetString());
        Assert.True(exported.GetProperty("isGeographic").GetBoolean());
        Assert.Equal("Gedimino 9", exported.GetProperty("address").GetString());
        Assert.Equal("2", exported.GetProperty("floor").GetString());
        Assert.Equal(54.6872, exported.GetProperty("latitude").GetDouble());
    }

    [Theory]
    [InlineData("""{"locationDefinitions":{}}""")]
    [InlineData("""{"locationDefinitions":null}""")]
    [InlineData("""{"locationDefinitions":[null]}""")]
    [InlineData("""{"locationDefinitions":[{"id":"","name":"Shelf"}]}""")]
    [InlineData("""{"locationDefinitions":[{"id":"shelf","name":"  "}]}""")]
    [InlineData("""{"locationDefinitions":[{"id":"shelf","name":"Shelf"},{"id":"shelf","name":"Other"}]}""")]
    [InlineData("""{"locationDefinitions":[{"id":"a","name":"Shelf"},{"id":"b","name":" shelf "}]}""")]
    [InlineData("""{"locationDefinitions":[{"id":"shelf","name":"Shelf","latitude":91,"longitude":0}]}""")]
    [InlineData("""{"locationDefinitions":[{"id":"shelf","name":"Shelf","latitude":10}]}""")]
    [InlineData("""{"locationDefinitions":[{"id":"shelf","name":"Shelf","isGeographic":"yes"}]}""")]
    public async Task RejectsMalformedDefinitionsWithoutChangingStoredDefinitions(string json)
    {
        var database = new TestLocationDatabase();
        var service = new TestCatalogService();
        var repository = service.Repository();
        new LocationDefinitionStore(database.OpenCollection(DefinitionsCollection))
            .Save(repository.Id, Definition("existing", "Existing", null));
        var plugin = CreatePlugin(database, service);

        await Assert.ThrowsAsync<LocationImportException>(() =>
            plugin.OnCatalogImportedAsync([], Metadata(json), repository.Id));

        var stored = Assert.Single(Definitions(database, repository.Id));
        Assert.Equal("existing", stored.Id);
    }

    [Fact]
    public async Task ImportWithoutMetadataPreservesDefinitionsAndClearsDanglingSourceId()
    {
        var database = new TestLocationDatabase();
        var service = new TestCatalogService();
        var repository = service.Repository();
        repository.Seed(new CatalogRecord("dangling", "Dangling", CatalogRecordKind.File)
        {
            Properties = new PropertiesCollection
            {
                [ItemLocation.PropertyKey] = new ItemLocation { SourceId = "shed" }
            }
        });
        repository.Seed(new CatalogRecord("matching", "Matching", CatalogRecordKind.File)
        {
            Properties = new PropertiesCollection
            {
                [ItemLocation.PropertyKey] = new ItemLocation { SourceId = "old-shed", Name = "Shed" }
            }
        });
        repository.Seed(new CatalogRecord("new", "New", CatalogRecordKind.File)
        {
            Properties = new PropertiesCollection
            {
                [ItemLocation.PropertyKey] = new ItemLocation { SourceId = "old-attic", Name = "Attic" }
            }
        });
        var store = new LocationDefinitionStore(database.OpenCollection(DefinitionsCollection));
        store.Save(repository.Id, Definition("shed", "Shed", "Back yard"));
        var plugin = CreatePlugin(database, service);

        var entries = new[] { "dangling", "matching", "new" }
            .Select(id => repository.GetRecord(id)!)
            .ToArray();
        var outcome = await plugin.OnCatalogImportedAsync([], new Dictionary<string, JsonElement>(), repository.Id);

        Assert.Null(outcome);
        outcome = await plugin.OnCatalogImportedAsync(entries, new Dictionary<string, JsonElement>(), repository.Id);
        Assert.NotNull(outcome);
        Assert.Equal(3, outcome!.AffectedEntries);
        var dangling = Assert.IsType<ItemLocation>(
            repository.GetRecord("dangling")!.Properties[ItemLocation.PropertyKey]);
        Assert.Null(dangling.SourceId);
        Assert.Null(dangling.Name);
        var matching = Assert.IsType<ItemLocation>(
            repository.GetRecord("matching")!.Properties[ItemLocation.PropertyKey]);
        Assert.Equal("shed", matching.SourceId);
        Assert.Equal("Back yard", matching.Address);
        var added = Assert.IsType<ItemLocation>(
            repository.GetRecord("new")!.Properties[ItemLocation.PropertyKey]);
        Assert.Equal("loc-attic", added.SourceId);
        Assert.Equal("Attic", added.Name);
        Assert.Equal(2, Definitions(database, repository.Id).Count);
    }

    [Fact]
    public async Task CatalogImportedWithoutMetadataSynthesizesDefinitionsByName()
    {
        var database = new TestLocationDatabase();
        var service = new TestCatalogService();
        var repository = service.Repository();
        repository.Seed(new CatalogRecord("file", "File", CatalogRecordKind.File)
        {
            Properties = new PropertiesCollection
            {
                [ItemLocation.PropertyKey] = new ItemLocation { SourceId = "legacy", Name = "Attic" }
            }
        });
        var plugin = CreatePlugin(database, service);

        var outcome = await plugin.OnCatalogImportedAsync(
            [repository.GetRecord("file")!], new Dictionary<string, JsonElement>(), repository.Id);

        Assert.NotNull(outcome);
        Assert.Equal(1, outcome!.AffectedEntries);
        var updated = Assert.IsType<ItemLocation>(
            repository.GetRecord("file")!.Properties[ItemLocation.PropertyKey]);
        Assert.Equal("loc-attic", updated.SourceId);
        Assert.Equal("Attic", updated.Name);
        var definition = Assert.Single(Definitions(database, repository.Id));
        Assert.Equal("loc-attic", definition.Id);
    }

    [Fact]
    public async Task MetadataSynthesizesDefinitionsFromEntrySnapshots()
    {
        var database = new TestLocationDatabase();
        var service = new TestCatalogService();
        var repository = service.Repository();
        repository.Seed(new CatalogRecord("file", "File", CatalogRecordKind.File)
        {
            Properties = new PropertiesCollection
            {
                [ItemLocation.PropertyKey] = new ItemLocation
                {
                    SourceId = "manual",
                    Name = "Attic",
                    Address = "Roof 1",
                    Latitude = 1.5,
                    Longitude = 2.5
                }
            }
        });
        var plugin = CreatePlugin(database, service);

        using var document = JsonDocument.Parse(JsonSerializer.Serialize(plugin.GetCatalogMetadata(repository.Id)));

        var definition = Assert.Single(document.RootElement.GetProperty("locationDefinitions").EnumerateArray());
        Assert.Equal("manual", definition.GetProperty("id").GetString());
        Assert.Equal("Attic", definition.GetProperty("name").GetString());
        Assert.Equal("Roof 1", definition.GetProperty("address").GetString());
        Assert.True(definition.GetProperty("isGeographic").GetBoolean());
        var stored = Assert.Single(Definitions(database, repository.Id));
        Assert.Equal("manual", stored.Id);
    }

    [Fact]
    public async Task ConversionWithoutCatalogServiceStillPreservesDefinitionsInMetadata()
    {
        var database = new TestLocationDatabase();
        var plugin = CreatePlugin(database);
        var entries = new[]
        {
            new CatalogRecord("file", "File", CatalogRecordKind.File)
            {
                Properties = new PropertiesCollection
                {
                    [ItemLocation.PropertyKey] = new ItemLocation
                    {
                        SourceId = "archive",
                        Name = "Archive",
                        Address = "Gedimino 9",
                        Floor = "2"
                    }
                }
            }
        };
        var metadata = Metadata("""
            {"locationDefinitions":[{"id":"archive","name":"Archive","isGeographic":true,
              "address":"Gedimino 9","floor":"2"}]}
            """);

        var outcome = await plugin.OnCatalogImportedAsync(entries, metadata, "conversion-catalog");

        Assert.NotNull(outcome);
        Assert.Equal(1, outcome!.AffectedEntries);
        using var document = JsonDocument.Parse(
            JsonSerializer.Serialize(plugin.GetCatalogMetadata("conversion-catalog")));
        var definition = Assert.Single(document.RootElement.GetProperty("locationDefinitions").EnumerateArray());
        Assert.Equal("archive", definition.GetProperty("id").GetString());
        Assert.Equal("Archive", definition.GetProperty("name").GetString());
        Assert.Equal("2", definition.GetProperty("floor").GetString());
    }

    [Fact]
    public async Task TemporaryAndIndependentCatalogSnapshotsRetainTheirDefinitions()
    {
        var database = new TestLocationDatabase();
        var service = new TestCatalogService();
        var plugin = CreatePlugin(database, service);
        var temporary = Assert.IsType<TestCatalogRepository>(service.CreateTemporaryCatalogRepository());
        temporary.Seed(new CatalogRecord("file", "File", CatalogRecordKind.File)
        {
            Properties = new PropertiesCollection
            {
                [ItemLocation.PropertyKey] = new ItemLocation { SourceId = "loc-temp", Name = "Temporary shelf" }
            }
        });

        var metadata = Metadata(JsonSerializer.Serialize(plugin.GetCatalogMetadata(temporary.Id)));
        await plugin.OnCatalogImportedAsync([], metadata, "independent-catalog");

        using var document = JsonDocument.Parse(JsonSerializer.Serialize(plugin.GetCatalogMetadata("independent-catalog")));
        var definition = Assert.Single(document.RootElement.GetProperty("locationDefinitions").EnumerateArray());
        Assert.Equal("loc-temp", definition.GetProperty("id").GetString());
        Assert.Equal("Temporary shelf", definition.GetProperty("name").GetString());
    }

    [Fact]
    public async Task MigratesDefinitionsFromLegacyLocationsCollection()
    {
        var database = new TestLocationDatabase();
        var service = new TestCatalogService();
        var repository = service.Repository();
        var legacy = service.LegacyCollection("locations");
        legacy.Upsert("loc-garage", new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["Id"] = "loc-garage",
            ["Name"] = "Garage",
            ["IsGeographic"] = true,
            ["Address"] = "High Street 1",
            ["Latitude"] = 51.5072,
            ["Longitude"] = -0.1276
        });
        repository.Seed(new CatalogRecord("file", "File", CatalogRecordKind.File)
        {
            Properties = new PropertiesCollection
            {
                [ItemLocation.PropertyKey] = new ItemLocation { SourceId = "loc-garage" }
            }
        });
        var plugin = CreatePlugin(database, service);

        var column = Assert.Single(plugin.GetDetailsColumns());
        Assert.Equal("Garage", column.SelectValue(repository.GetRecord("file")!));
        var migrated = Assert.Single(Definitions(database, repository.Id));
        Assert.Equal("loc-garage", migrated.Id);
        Assert.Equal("Garage", migrated.Name);
        Assert.Equal("High Street 1", migrated.Address);
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(plugin.GetCatalogMetadata(repository.Id)));
        var exported = Assert.Single(document.RootElement.GetProperty("locationDefinitions").EnumerateArray());
        Assert.Equal("loc-garage", exported.GetProperty("id").GetString());
    }

    [Fact]
    public async Task UnknownCommandReturnsFalseAndOptionsCommitRaisesDataChanged()
    {
        var database = new TestLocationDatabase();
        SeedPreset(database, "garage", "Garage");
        var plugin = CreatePlugin(database);
        var changed = 0;
        plugin.DataChanged += (_, _) => changed++;

        Assert.False(await plugin.ExecuteEntryCommandAsync("missing", new CatalogRecord("file", "File", CatalogRecordKind.File)));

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

    private static LocationsPlugin CreatePlugin(TestLocationDatabase database, TestCatalogService? service = null,
        Func<IReadOnlyList<LocationPickerOption>, string?, Task<LocationPickerOption?>>? choose = null) =>
        new(UnusedHttpClient.Instance, database, catalogService: service)
        {
            ChooseLocationAsync = choose ??
                ((_, _) => Task.FromResult<LocationPickerOption?>(null))
        };

    private static LocationDefinition Definition(string id, string name, string? address) => new()
    {
        Id = id,
        Name = name,
        IsGeographic = address is not null,
        Address = address
    };

    private static IReadOnlyList<LocationDefinition> Definitions(TestLocationDatabase database, string catalogId) =>
        new LocationDefinitionStore(database.OpenCollection(DefinitionsCollection))
            .Read(catalogId).Values.ToArray();

    private static IReadOnlyDictionary<string, JsonElement> Metadata(string json)
    {
        using var document = JsonDocument.Parse(json);
        var metadata = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            metadata[property.Name] = property.Value.Clone();
        }

        return metadata;
    }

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
