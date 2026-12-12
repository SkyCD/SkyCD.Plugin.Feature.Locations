using SkyCD.Plugin.Feature.Locations.Configuration;
using SkyCD.Plugin.Feature.Locations.Storage;
using Avalonia.Controls.Primitives;
using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mapsui.Extensions;
using SkyCD.UI.Controls.Inputs;
using SkyCD.Plugin.Feature.Locations.Exceptions;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.Plugin.Feature.Locations.Views;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.SDK.Services;
using SkyCD.UI.Localization;
using Xunit;

namespace SkyCD.Plugin.Feature.Locations.Ui.Tests;

public sealed class LocationsEditorFocusTests
{
    [AvaloniaTheory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void AddFocusesTheModalAndEscapeDiscardsChanges(double scaling)
    {
        var database = new TestLocationDatabase();
        var store = new LocationStore(database.OpenCollection("location-presets"));
        var initial = new LocationOptionsDraft(store);
        for (var index = 0; index < 30; index++)
        {
            initial.SaveLocation(null, $"Shelf {index}", null);
        }

        initial.Apply();
        var vm = new LocationsManagerViewModel(new LocationOptionsDraft(store), new UnusedDialogService());
        var view = new LocationsView { DataContext = vm };
        var window = new Window { Width = 600, Height = 300, Content = view };
        window.Show();
        try
        {
            window.SetRenderScaling(scaling);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(scaling, window.RenderScaling);
            var add = Assert.Single(view.GetVisualDescendants().OfType<Button>(), button => Equals(button.Content, "+"));
            Assert.True(add.Focus());
            ControlAutomationPeer.CreatePeerForElement(add).GetProvider<IInvokeProvider>()!.Invoke();
            Dispatcher.UIThread.RunJobs();

            var dialog = Assert.IsType<LocationEditorWindow>(Assert.Single(window.OwnedWindows));
            var editor = Assert.IsAssignableFrom<TextBox>(dialog.FocusManager?.GetFocusedElement());
            Assert.Same(dialog.FindControl<TextBox>("NameInput"), editor);
            dialog.KeyTextInput("New shelf");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("New shelf", editor.Text);
            Assert.Equal(30, vm.Locations.Count);

            dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Empty(window.OwnedWindows);
            Assert.Equal(30, store.Read().Count);
            Assert.Same(add, window.FocusManager?.GetFocusedElement());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void GeographicEditorCanSaveWithOrWithoutAnAvailableMap(bool hasCoordinates, bool mapAvailable)
    {
        var owner = new Window();
        owner.Show();
        var original = hasCoordinates
            ? new LocationGeography("Vilnius", 54.6872, 25.2797)
            : new LocationGeography("Vilnius", null, null);
        LocationGeography? saved = null;
        // Stubbed so the editor never depends on the address service being reachable to save.
        var dialog = new LocationEditorWindow("Archive", original, (_, details) =>
        {
            saved = details;
            return null;
        }, () => mapAvailable ? LoadWorldMap() : null, (_, _, _, _) => Task.FromResult<LocationSearchResult[]>([]));

        try
        {
            _ = dialog.ShowDialog(owner);
            Dispatcher.UIThread.RunJobs();

            var map = dialog.FindControl<Mapsui.UI.Avalonia.MapControl>("LocationMap")!;
            Assert.Equal(mapAvailable, map.Map.Layers.Count > 0);
            Assert.Equal(!mapAvailable, dialog.FindControl<TextBlock>("MapStatus")!.Text is not null);
            Assert.Equal(hasCoordinates && mapAvailable, dialog.FindControl<Control>("MapMarker")!.IsVisible);
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(original, saved);
            Assert.Empty(owner.OwnedWindows);
        }
        finally
        {
            owner.Close();
        }
    }

    [AvaloniaFact]
    public void EmptyGeographicLocationShowsTheWholeWorldWithoutAMarker()
    {
        var dialog = new LocationEditorWindow("Archive", new LocationGeography(null, null, null), null, LoadWorldMap);
        dialog.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var map = dialog.FindControl<Mapsui.UI.Avalonia.MapControl>("LocationMap")!;
            var raster = Assert.IsType<Mapsui.Layers.RasterFeature>(Assert.Single(
                Assert.IsType<Mapsui.Layers.MemoryLayer>(
                    Assert.Single(map.Map.Layers, layer => layer is Mapsui.Layers.MemoryLayer)).Features));
            Assert.Equal(-20037508.342789244, raster.Extent!.MinX, 3);
            Assert.Equal(20037508.342789244, raster.Extent.MaxY, 3);
            Assert.NotEmpty(raster.Raster!.Data);
            Assert.False(dialog.FindControl<Control>("MapMarker")!.IsVisible);

            var viewport = map.Map.Navigator.Viewport;
            var (left, top) = viewport.WorldToScreenXY(raster.Extent.MinX, raster.Extent.MaxY);
            var (right, bottom) = viewport.WorldToScreenXY(raster.Extent.MaxX, raster.Extent.MinY);
            Assert.InRange(left, -1, viewport.Width + 1);
            Assert.InRange(top, -1, viewport.Height + 1);
            Assert.InRange(right, -1, viewport.Width + 1);
            Assert.InRange(bottom, -1, viewport.Height + 1);
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaFact]
    public void TogglingGeographyKeepsTheLayoutAndDraggingTheMapSavesTheNewPin()
    {
        var original = new LocationGeography("High Street 1", null, null)
        {
            CountryCode = "GB",
            City = "Oxford",
            Floor = "-1",
            Unit = "B2"
        };
        LocationGeography? saved = null;
        // A result that matches the stored address: the pin the user drags has to outrank it.
        var storedAddress = new[] { new LocationSearchResult("GB", "Oxford", "High Street 1", 51.7543, -1.2574) };
        var dialog = new LocationEditorWindow("Archive", original, (_, details) =>
        {
            saved = details;
            return null;
        }, LoadWorldMap, (_, _, _, _) => Task.FromResult(storedAddress));
        dialog.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var size = dialog.ClientSize;
            var checkbox = dialog.FindControl<CheckBox>("GeographicInput")!;
            var fields = dialog.FindControl<Grid>("GeographicFields")!;
            var canvas = dialog.FindControl<Mapsui.UI.Avalonia.MapControl>("LocationMap")!;
            var mapBounds = canvas.Bounds;
            var mapFrame = dialog.FindControl<Border>("MapFrame")!;
            var latitudeInput = dialog.FindControl<TextBox>("LatitudeInput")!;
            var mapBottom = mapFrame.TranslatePoint(new Point(0, mapFrame.Bounds.Height), dialog)!.Value.Y;
            var inputBottom = latitudeInput.TranslatePoint(new Point(0, latitudeInput.Bounds.Height), dialog)!.Value.Y;
            Assert.Equal(inputBottom, mapBottom, 1);
            var address = dialog.FindControl<TextBox>("AddressInput")!;
            checkbox.IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(size, dialog.ClientSize);
            Assert.Equal(mapBounds, canvas.Bounds);
            Assert.True(canvas.IsVisible);
            Assert.False(fields.IsEnabled);
            Assert.False(address.IsEffectivelyEnabled);
            checkbox.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(size, dialog.ClientSize);
            Assert.True(address.IsEffectivelyEnabled);
            Assert.Equal(original.Address, address.Text);

            var start = canvas.TranslatePoint(new Point(canvas.Bounds.Width / 2, canvas.Bounds.Height / 2), dialog)!.Value;
            var end = canvas.TranslatePoint(new Point(canvas.Bounds.Width / 2 + 20, canvas.Bounds.Height / 2 - 20), dialog)!.Value;
            dialog.MouseDown(start, MouseButton.Left);
            dialog.MouseMove(end, RawInputModifiers.LeftMouseButton);
            dialog.MouseUp(end, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            var latitude = dialog.FindControl<TextBox>("LatitudeInput")!;
            var longitude = dialog.FindControl<TextBox>("LongitudeInput")!;
            var (expectedX, expectedY) = Mapsui.Extensions.ViewportExtensions.ScreenToWorldXY(
                canvas.Map.Navigator.Viewport, canvas.Bounds.Width / 2 + 20, canvas.Bounds.Height / 2 - 20);
            var (expectedLongitude, expectedLatitude) = Mapsui.Projections.SphericalMercator.ToLonLat(expectedX, expectedY);
            Assert.Equal(expectedLatitude, double.Parse(latitude.Text!, CultureInfo.CurrentCulture), 3);
            Assert.Equal(expectedLongitude, double.Parse(longitude.Text!, CultureInfo.CurrentCulture), 3);

            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(original with
            {
                Latitude = double.Parse(latitude.Text!, CultureInfo.CurrentCulture),
                Longitude = double.Parse(longitude.Text!, CultureInfo.CurrentCulture)
            }, saved);
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaFact]
    public async Task OfflineLookupResumesWhenConnectivityReturnsAndUnsubscribesOnClose()
    {
        var network = new TestNetworkAvailability();
        var firstLookup = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstResult = new TaskCompletionSource<LocationSearchResult[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var resumedLookup = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialog = new LocationEditorWindow("Office",
            new LocationGeography("Old address 1", null, null) { CountryCode = "LT", City = "Vilnius" },
            null, LoadWorldMap,
            (address, _, _, token) =>
            {
                if (firstLookup.TrySetResult(token))
                {
                    return firstResult.Task;
                }

                resumedLookup.SetResult(address);
                return Task.FromResult<LocationSearchResult[]>(
                    [new("LT", "Vilnius", address, 54.684922, 25.2600448)]);
            }, network);

        dialog.Show();
        try
        {
            var warning = FindFeedbackText(dialog, "AddressInput");
            var address = dialog.FindControl<TextBox>("AddressInput")!;
            var latitude = dialog.FindControl<TextBox>("LatitudeInput")!;
            var longitude = dialog.FindControl<TextBox>("LongitudeInput")!;
            Assert.True(network.HasSubscriber);
            Assert.Equal(Translate(LocationsKeys.SearchOffline), warning.Text);
            Assert.True(address.IsEffectivelyEnabled);
            Assert.True(dialog.FindControl<Control>("LocationMap")!.IsVisible);
            Assert.False(firstLookup.Task.IsCompleted);

            await Task.Run(() => network.SetOnline(true));
            var token = await firstLookup.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Null(warning.Text);

            await Task.Run(() => network.SetOnline(false));
            Dispatcher.UIThread.RunJobs();
            Assert.True(token.IsCancellationRequested);
            Assert.Equal(Translate(LocationsKeys.SearchOffline), warning.Text);
            address.Text = "Geležinio Vilko g. 14";
            latitude.Text = "54";
            longitude.Text = "25";
            firstResult.SetResult([new("LT", "Vilnius", "Old address 1", 55, 24)]);
            Dispatcher.UIThread.RunJobs();
            Assert.True(dialog.FindControl<Control>("MapMarker")!.IsVisible);
            Assert.Equal(Translate(LocationsKeys.SearchOffline), warning.Text);

            await Task.Run(() => network.SetOnline(true));
            Assert.Equal(address.Text, await resumedLookup.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Null(warning.Text);
            Assert.Equal("54", latitude.Text);
            Assert.Equal("25", longitude.Text);
        }
        finally
        {
            dialog.Close();
        }

        Assert.False(network.HasSubscriber);
    }

    private sealed class TestNetworkAvailability : INetworkAvailability
    {
        public bool IsOnline { get; private set; }
        public bool HasSubscriber => ChangedState is not null;
        public event EventHandler? ChangedState;

        public void SetOnline(bool isOnline)
        {
            IsOnline = isOnline;
            ChangedState?.Invoke(this, EventArgs.Empty);
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompleteAddressAutomaticallyShowsAnExactMatchOrWarnsUnderTheAddress(bool hasMatch)
    {
        var match = new LocationSearchResult("LT", "Vilnius", "Gedimino pr. 9", 54.6873532, 25.2817067);
        var wrongHouse = match with { Address = "Gedimino pr. 99" };
        var query = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialog = new LocationEditorWindow("Office", new LocationGeography(null, null, null)
        {
            CountryCode = "LT",
            City = "Vilnius"
        }, null, LoadWorldMap,
            (address, city, country, _) =>
            {
                Assert.Equal("9 Gedimino pr.", address);
                Assert.Equal("Vilnius", city);
                Assert.Equal("LT", country);
                query.SetResult();
                return Task.FromResult<LocationSearchResult[]>(hasMatch ? [wrongHouse, match] : [wrongHouse]);
            });
        dialog.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var address = dialog.FindControl<TextBox>("AddressInput")!;
            address.Text = "9 Gedimino pr.";
            await query.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("9 Gedimino pr.", address.Text);
            var marker = dialog.FindControl<Control>("MapMarker")!;
            var warning = FindFeedbackPopup(dialog, "AddressInput");
            Assert.Equal(hasMatch, marker.IsVisible);
            Assert.Equal(!hasMatch, warning.IsOpen);
            Assert.Equal(!hasMatch, address.Classes.Contains("warning"));
            if (hasMatch)
            {
                var map = dialog.FindControl<Mapsui.UI.Avalonia.MapControl>("LocationMap")!;
                var viewport = map.Map.Navigator.Viewport;
                var (longitude, latitude) = Mapsui.Projections.SphericalMercator.ToLonLat(viewport.CenterX, viewport.CenterY);
                Assert.Equal(match.Latitude, latitude, 6);
                Assert.Equal(match.Longitude, longitude, 6);
            }
            if (hasMatch)
            {
                Assert.True(marker.Bounds.Height >= 40);
                var attribution = dialog.FindControl<Border>("OsmAttributionBadge")!;
                var frame = dialog.FindControl<Border>("MapFrame")!;
                var attributionBottomRight = attribution.TranslatePoint(
                    new Point(attribution.Bounds.Width, attribution.Bounds.Height), frame)!.Value;
                Assert.Equal(frame.Bounds.Width - 1, attributionBottomRight.X, 1);
                Assert.Equal(frame.Bounds.Height - 1, attributionBottomRight.Y, 1);
            }
            else
            {
                address.Text = null;
                Dispatcher.UIThread.RunJobs();
                Assert.False(warning.IsOpen);
            }
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData("Geležinio Vilko gatvė 14", "Geležinio Vilko g. 14")]
    [InlineData("Geležinio Vilko g. 14", "Geležinio Vilko gatvės 14")]
    [InlineData("Geležinio Vilko 14", "Geležinio Vilko g. 14")]
    [InlineData("Gedimino prospektas 9", "Gedimino pr. 9")]
    public async Task MatchesAStreetAddressWhoseTypeTheProviderSpellsDifferently(string typed, string returned)
    {
        var (dialog, answered, asked) = GeographicEditor(() =>
            [new LocationSearchResult("LT", "Vilnius", returned, 54.684922, 25.2600448)]);
        dialog.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<TextBox>("AddressInput")!.Text = typed;
            await answered;
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(typed, asked[0]);
            Assert.Equal("Vilnius", asked[1]);
            Assert.Equal("LT", asked[2]);
            Assert.False(FindFeedbackPopup(dialog, "AddressInput").IsOpen);
            Assert.True(dialog.FindControl<Control>("MapMarker")!.IsVisible);
            var latitude = dialog.FindControl<TextBox>("LatitudeInput")!;
            var longitude = dialog.FindControl<TextBox>("LongitudeInput")!;
            Assert.Equal(54.684922, double.Parse(latitude.Text!, CultureInfo.CurrentCulture), 6);
            Assert.Equal(25.2600448, double.Parse(longitude.Text!, CultureInfo.CurrentCulture), 6);
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaFact]
    public async Task OffersTheStreetAndAsksForTheBuildingWhenNoHouseNumberIsMapped()
    {
        var (dialog, answered, _) = GeographicEditor(() =>
            [new LocationSearchResult("LT", "Vilnius", "Gedimino pr.", 54.6870, 25.2850)]);
        dialog.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<TextBox>("AddressInput")!.Text = "Gedimino pr. 9";
            await answered;
            Dispatcher.UIThread.RunJobs();

            Assert.True(FindFeedbackPopup(dialog, "AddressInput").IsOpen);
            Assert.Equal(Translate(LocationsKeys.SearchStreetOnly),
                FindFeedbackText(dialog, "AddressInput").Text);
            Assert.True(dialog.FindControl<Control>("MapMarker")!.IsVisible);
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TellsALookupThatFailedApartFromAnAddressThatIsNotFound(bool serviceFailed)
    {
        var (dialog, answered, _) = GeographicEditor(() =>
        {
            if (serviceFailed)
            {
                throw LocationLookupUnavailableException.ForStatus(429);
            }

            return [];
        });
        dialog.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<TextBox>("AddressInput")!.Text = "Nežinoma g. 7";
            await answered;
            Dispatcher.UIThread.RunJobs();

            Assert.True(FindFeedbackPopup(dialog, "AddressInput").IsOpen);
            Assert.Equal(
                Translate(serviceFailed ? LocationsKeys.SearchUnavailable : LocationsKeys.SearchNoMatches),
                FindFeedbackText(dialog, "AddressInput").Text);
            Assert.NotEqual(Translate(LocationsKeys.SearchUnavailable), Translate(LocationsKeys.SearchNoMatches));
            Assert.False(dialog.FindControl<Control>("MapMarker")!.IsVisible);
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaFact]
    public async Task CoordinatesTypedByHandOutrankAnAddressThatMatches()
    {
        var (dialog, answered, _) = GeographicEditor(() =>
            [new LocationSearchResult("LT", "Vilnius", "Geležinio Vilko g. 14", 54.684922, 25.2600448)]);
        dialog.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<TextBox>("AddressInput")!.Text = "Geležinio Vilko g. 14";
            var latitude = dialog.FindControl<TextBox>("LatitudeInput")!;
            var longitude = dialog.FindControl<TextBox>("LongitudeInput")!;
            latitude.Text = "54.9000";
            longitude.Text = "23.9000";
            await answered;
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("54.9000", latitude.Text);
            Assert.Equal("23.9000", longitude.Text);
            Assert.False(FindFeedbackPopup(dialog, "AddressInput").IsOpen);
        }
        finally
        {
            dialog.Close();
        }
    }

    /// <summary>
    /// Opens the editor on a Lithuanian geographic location with the address lookup replaced, so a test can answer
    /// with the spelling the provider really returns. The array is the query the editor sent, in order.
    /// </summary>
    private static (LocationEditorWindow Dialog, Task Answered, string[] Asked) GeographicEditor(
        Func<LocationSearchResult[]> results)
    {
        var answered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = new string[3];
        var dialog = new LocationEditorWindow("Depot",
            new LocationGeography(null, null, null) { CountryCode = "LT", City = "Vilnius" },
            null, LoadWorldMap,
            (address, city, country, _) =>
            {
                asked[0] = address;
                asked[1] = city;
                asked[2] = country;
                answered.TrySetResult();
                return Task.FromResult(results());
            });
        return (dialog, answered.Task, asked);
    }

    private static string Translate(string key) => LocalizationService.Current.Get(key);

    [AvaloniaFact]
    public void InvalidNameAndCoordinatesShowFieldCalloutsUntilCorrected()
    {
        var dialog = new LocationEditorWindow(null, new LocationGeography(null, null, null), null, LoadWorldMap);
        dialog.Show();
        try
        {
            var name = dialog.FindControl<TextBox>("NameInput")!;
            var latitude = dialog.FindControl<TextBox>("LatitudeInput")!;
            var longitude = dialog.FindControl<TextBox>("LongitudeInput")!;
            latitude.Text = "91";
            longitude.Text = "25";
            Dispatcher.UIThread.RunJobs();
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            var nameCallout = FindFeedbackPopup(dialog, "NameInput");
            var latitudeCallout = FindFeedbackPopup(dialog, "LatitudeInput");
            Assert.True(nameCallout.IsOpen);
            Assert.True(latitudeCallout.IsOpen);
            Assert.False(FindFeedbackPopup(dialog, "LongitudeInput").IsOpen);
            Assert.Contains("invalid", latitude.Classes);
            Assert.False(string.IsNullOrEmpty(Avalonia.Automation.AutomationProperties.GetHelpText(latitude)));

            name.Text = "Archive";
            latitude.Text = "54";
            Dispatcher.UIThread.RunJobs();
            Assert.False(nameCallout.IsOpen);
            Assert.False(latitudeCallout.IsOpen);
            Assert.DoesNotContain("invalid", latitude.Classes);
        }
        finally
        {
            dialog.Close();
        }
    }

    private static Popup FindFeedbackPopup(Window dialog, string fieldName) =>
        dialog.FindControl<LabeledTextBox>(fieldName)!.GetVisualDescendants().OfType<LabeledInput>().Single().FindControl<Popup>("FeedbackPopup")!;

    private static TextBlock FindFeedbackText(Window dialog, string fieldName) =>
        dialog.FindControl<LabeledTextBox>(fieldName)!.GetVisualDescendants().OfType<LabeledInput>().Single().FindControl<TextBlock>("FeedbackText")!;

    private static byte[] LoadWorldMap()
    {
        using var stream = Avalonia.Platform.AssetLoader.Open(
            new Uri("avares://SkyCD.Plugin.Feature.Locations/Assets/world-land-mercator.png"));
        using var buffer = new System.IO.MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private sealed class UnusedDialogService : IHostDialogService
    {
        public Task<QuestionResult> AskAsync(QuestionRequest request) =>
            throw new NotSupportedException();

        public Task<QuestionResult> ShowAsync(string title, int width, int height,
            Func<Action<QuestionResult>, object> createContent) =>
            throw new NotSupportedException();
    }
}
