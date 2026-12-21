using SkyCD.SDK.Database.Catalog.Properties;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.Plugin.Feature.Locations.Views;
using SkyCD.SDK.UI.Catalog.Columns;
using SkyCD.SDK.UI.Configuration;
using SkyCD.SDK.UI.Menu;
using SkyCD.SDK.Database.PluginData;
using SkyCD.Plugin.Feature.Locations.Storage;
using SkyCD.UI.Dialogs;
using SkyCD.TestSupport;
using SkyCD.UI.Localization;
using Xunit;
using SkyCD.SDK.Database.Catalog.Items;

namespace SkyCD.Plugin.Feature.Locations.Tests;

public sealed class LocationsPluginTests : IDisposable
{
    public LocationsPluginTests() =>
        LocalizationService.Current.Register(LocationsKeys.Namespace, LocalizationCatalogTests.RegisteredCatalog().GetCatalog);

    public void Dispose() => LocalizationService.Current.Unregister(LocationsKeys.Namespace);

    [Fact]
    public void ContributesTheProjectedLocationToColumnAndSearch()
    {
        var plugin = CreatePlugin(new TestLocationDatabase());
        var mapped = new CatalogItem("file", "File", CatalogItemKind.File)
        {
            Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection
            {
                [ItemLocation.PropertyKey] = new ItemLocation { SourceId = "garage", Name = "Garage" }
            }
        };
        var unmapped = mapped with
        {
            Properties = new SkyCD.SDK.Database.Catalog.Properties.PropertiesCollection
            {
                [ItemLocation.PropertyKey] = new ItemLocation { SourceId = "unresolved" }
            }
        };

        var column = Assert.Single(plugin.DetailsColumns);
        Assert.Equal("location", column.Key);
        Assert.Equal("Garage", column.GetValue(mapped));
        Assert.Null(column.GetValue(unmapped));

        var field = Assert.Single(plugin.DetailsColumns);
        Assert.True(field.BuildFilter(CatalogComparisonMethod.IsPresent, string.Empty).Compile()(mapped));
        Assert.False(field.BuildFilter(CatalogComparisonMethod.IsPresent, string.Empty).Compile()(unmapped));
        Assert.Equal("Garage", field.GetValue(mapped));
        Assert.Contains(CatalogComparisonMethod.Contains, field.SupportedExpressions);
        Assert.True(field.BuildFilter(CatalogComparisonMethod.Contains, "GAR").Compile()(mapped));
        Assert.True(field.BuildFilter(CatalogComparisonMethod.IsMissing, string.Empty).Compile()(unmapped));
        Assert.Empty(plugin.MenuContributions);
        Assert.Equal(2, plugin.ContextMenuContributions.Count);
    }

    [Fact]
    public async Task OptionsManagesPresetsWithoutCatalogAccess()
    {
        var plugin = CreatePlugin(new TestLocationDatabase());
        var descriptor = Assert.Single(plugin.ConfigurationPages);
        Assert.Equal("locations", descriptor.Key);
        using var page = await plugin.ConfigurationPages["locations"].CreatePageAsync();
        var (_, manager) = GetView(page);
        Assert.Empty(manager.Locations);
        Assert.True(manager.AddLocationCommand.CanExecute(null));
    }

    [Fact]
    public async Task PresetsPersistOnlyWhenCommitted()
    {
        var database = new TestLocationDatabase();
        using var page = await CreatePlugin(database).ConfigurationPages["locations"].CreatePageAsync();
        var (_, manager) = GetView(page);
        var details = new LocationGeography("High Street 1", 51.5072, -0.1276)
        {
            CountryCode = "GB",
            City = "London",
            Floor = "2",
            Unit = "A"
        };
        Assert.Null(manager.SaveLocation(null, " Garage ", details));
        var pending = Assert.Single(manager.Locations);

        Assert.True(page.IsChanged);
        Assert.True(await page.ValidateAsync());
        Assert.Empty(Presets(database).AsEnumerable());
        await page.CommitAsync();
        Assert.False(page.IsChanged);

        var stored = Assert.Single(Presets(database).AsEnumerable());
        Assert.Equal(pending.Id, stored.Id);
        Assert.Equal("Garage", stored.Name);
        Assert.Equal("High Street 1", stored.Address);
        Assert.Equal(51.5072, stored.Latitude);
        Assert.Equal(-0.1276, stored.Longitude);
        Assert.Equal("GB", stored.CountryCode);
        Assert.Equal("London", stored.City);
        Assert.Equal("2", stored.Floor);
        Assert.Equal("A", stored.Unit);

        using var reopened = await CreatePlugin(database).ConfigurationPages["locations"].CreatePageAsync();
        var (_, reopenedManager) = GetView(reopened);
        Assert.Equal(details, reopenedManager.GetGeography(Assert.Single(reopenedManager.Locations)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PresetEditAndDeleteWaitForOptionsCommit(bool save)
    {
        var database = new TestLocationDatabase();
        var presets = Presets(database);
        Seed(presets, "garage", "Garage");
        Seed(presets, "shed", "Shed");
        using var page = await CreatePlugin(database, (_, _, _) => Task.FromResult(QuestionResult.Yes)).ConfigurationPages["locations"].CreatePageAsync();
        var (_, manager) = GetView(page);
        var garage = manager.Locations.Single(row => row.Id == "garage");
        var shed = manager.Locations.Single(row => row.Id == "shed");
        Assert.Null(manager.SaveLocation(garage, "Workshop", new LocationGeography("Main Street", null, null)));
        await manager.DeleteLocationCommand.ExecuteAsync(manager.Locations.Single(row => row.Id == shed.Id));
        Assert.Equal("Workshop", Assert.Single(manager.Locations).Name);
        Assert.Equal("Garage", presets.FindById("garage")!.Name);
        Assert.NotNull(presets.FindById("shed"));

        if (save)
        {
            Assert.True(await page.ValidateAsync());
            await page.CommitAsync();
            Assert.Equal("Workshop", Assert.Single(presets.AsEnumerable()).Name);
            Assert.Equal("garage", Assert.Single(presets.AsEnumerable()).Id);
        }
    }

    [Fact]
    public async Task ConcurrentDuplicatePreventsTheWholeDraftFromBeingApplied()
    {
        var database = new TestLocationDatabase();
        var presets = Presets(database);
        Seed(presets, "garage", "Garage");
        using var page = await CreatePlugin(database).ConfigurationPages["locations"].CreatePageAsync();
        var (_, manager) = GetView(page);
        Assert.Null(manager.SaveLocation(null, "Attic", null));
        Assert.Null(manager.SaveLocation(manager.Locations.Single(row => row.Id == "garage"), "Annex", null));
        Seed(presets, "annex", "Annex");

        Assert.False(await page.ValidateAsync());
        Assert.True(manager.HasError);
        Assert.Equal(["Annex", "Garage"], presets.AsEnumerable().Select(row => Assert.IsType<string>(row.Name)).Order());
    }

    [Theory]
    [InlineData("  ")]
    [InlineData(" garage ")]
    public async Task PresetEditorRejectsInvalidNamesAndAllowsRetry(string name)
    {
        var database = new TestLocationDatabase();
        Seed(Presets(database), "garage", "Garage");
        using var page = await CreatePlugin(database).ConfigurationPages["locations"].CreatePageAsync();
        var (_, manager) = GetView(page);

        Assert.False(string.IsNullOrWhiteSpace(manager.SaveLocation(null, name, null)));
        Assert.Equal("Garage", Assert.Single(manager.Locations).Name);
        Assert.Null(manager.SaveLocation(null, "Shelf B", null));
        await page.CommitAsync();
        Assert.Contains(Presets(database).AsEnumerable(), row => Equals(row.Name, "Shelf B"));
    }

    [Fact]
    public async Task LongPresetNamesRetainBoundedStorageIds()
    {
        var database = new TestLocationDatabase();
        using var page = await CreatePlugin(database).ConfigurationPages["locations"].CreatePageAsync();
        var (_, manager) = GetView(page);
        var name = new string('界', 300);

        Assert.Null(manager.SaveLocation(null, name, null));
        await page.CommitAsync();

        var saved = Assert.Single(Presets(database).AsEnumerable());
        Assert.Equal(name, saved.Name);
        Assert.InRange(Encoding.UTF8.GetByteCount(saved.Id), 1, 240);
    }

    [Theory]
    [InlineData(QuestionResult.Yes, true)]
    [InlineData(QuestionResult.No, false)]
    [InlineData(QuestionResult.Cancel, false)]
    public async Task DeletePresetHonorsConfirmationAndTargetsItsOwnRow(QuestionResult answer, bool deleted)
    {
        var database = new TestLocationDatabase();
        var presets = Presets(database);
        Seed(presets, "attic", "Attic");
        Seed(presets, "garage", "Garage");
        var dialogs = new RecordingDialogApi(answer);
        using var page = await CreatePlugin(database, dialogs.AskAsync).ConfigurationPages["locations"].CreatePageAsync();
        var (_, manager) = GetView(page);
        var garage = manager.Locations.Single(row => row.Id == "garage");
        manager.SelectedLocation = manager.Locations.Single(row => row.Id == "attic");

        await manager.DeleteLocationCommand.ExecuteAsync(garage);

        var question = Assert.Single(dialogs.Questions);
        Assert.Equal(QuestionButtons.YesNo, question.Buttons);
        Assert.Contains("Garage", question.Question, StringComparison.Ordinal);
        Assert.Contains("save Options", question.Question, StringComparison.Ordinal);
        Assert.Contains("Catalog entries keep their assigned locations.", question.Question, StringComparison.Ordinal);
        Assert.Equal("attic", manager.SelectedLocation?.Id);
        Assert.Equal(!deleted, manager.Locations.Contains(garage));
        Assert.NotNull(presets.FindById("garage"));
        await page.CommitAsync();
        Assert.Equal(!deleted, presets.FindById("garage") is not null);
    }

    private static LocationsPlugin CreatePlugin(TestLocationDatabase database, Func<string, string, QuestionButtons, Task<QuestionResult>>? askDeleteAsync = null) =>
        askDeleteAsync is null ? new(UnusedHttpClient.Instance, database)
            : new(UnusedHttpClient.Instance, database) { AskDeleteAsync = askDeleteAsync };

    private static IPluginCollection<LocationPresetRecord, string> Presets(TestLocationDatabase database) =>
        database.GetCollection<LocationPresetRecord, string>(TestLocationDatabase.CollectionName);

    private static void Seed(IPluginCollection<LocationPresetRecord, string> collection, string id, string name) =>
        collection[id] = new LocationPresetRecord { Id = id, Name = name };

    private static (LocationsView View, LocationsManagerViewModel Manager) GetView(IPluginConfigurationPageInstance page)
    {
        var view = Assert.IsType<LocationsView>(page.Content);
        return (view, Assert.IsType<LocationsManagerViewModel>(view.DataContext));
    }

    private sealed class RecordingDialogApi(QuestionResult answer)
    {
        internal List<(string Title, string Question, QuestionButtons Buttons)> Questions { get; } = new();

        public Task<QuestionResult> AskAsync(string title, string question, QuestionButtons buttons)
        {
            Questions.Add((title, question, buttons));
            return Task.FromResult(answer);
        }
    }
}
