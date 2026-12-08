using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Platform;
using Avalonia.Threading;
using Mapsui;
using Mapsui.Extensions;
using Mapsui.Layers;
using Mapsui.Projections;
using Mapsui.Styles;
using Mapsui.Tiling.Layers;
using SkyCD.Plugin.Feature.Locations.Exceptions;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.Plugin.Feature.Locations.Sources;
using SkyCD.SDK.Capabilities.Networking;
using SkyCD.SDK.Services;
using SkyCD.UI.Configuration;
using SkyCD.UI.Controls.Inputs;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.Locations.Views;

public partial class LocationEditorWindow : Window
{
    private readonly Func<string, LocationGeography?, string?>? save;
    private const double MaxMapLatitude = 85.0511287798066;
    private const double StreetResolution = 1.194328566955879;
    private static readonly MRect WorldExtent = new(-20037508.342789244, -20037508.342789244,
        20037508.342789244, 20037508.342789244);
    private readonly Func<string, string, string, CancellationToken, Task<LocationSearchResult[]>>? findAddress;
    private readonly CancellationTokenSource lifetime = new();
    private readonly bool hasWorldMap;
    private readonly TileLayer? streetLayer;
    private readonly INetworkAvailability? networkAvailability;
    private CancellationTokenSource? addressRequest;
    private bool lookupDeferred;
    private string? addressWarningKey;
    private bool IsOffline => networkAvailability?.IsOnline == false;
    private (string? Address, string? City, string? Country) lastAddressInput;
    private bool matchedAddress;

    /// <summary>Set once the user places the pin or types coordinates, which outrank a provider guess.</summary>
    private bool manualPlacement;

    private bool applyingMatch;
    private bool closed;

    public LocationEditorWindow() : this(null, null, null)
    {
    }

    internal LocationEditorWindow(string? name, LocationGeography? geography,
        Func<string, LocationGeography?, string?>? save, Func<byte[]?>? loadMap = null,
        Func<string, string, string, CancellationToken, Task<LocationSearchResult[]>>? findAddress = null,
        INetworkAvailability? networkAvailability = null, IHttpClient? tileHttpClient = null)
    {
        this.save = save;
        this.networkAvailability = networkAvailability;
        this.findAddress = findAddress;
        InitializeComponent();
        Title = LocationsKeys.Text.Get(name is null ? LocationsKeys.NewLocation : LocationsKeys.EditLocation);
        NameInput.Text = name;
        GeographicInput.IsChecked = geography is not null;
        var countries = CultureInfo.GetCultures(CultureTypes.SpecificCultures)
            .Select(culture => new RegionInfo(culture.Name))
            .DistinctBy(region => region.TwoLetterISORegionName)
            .OrderBy(region => region.DisplayName)
            .ToArray();
        CountryInput.ItemsSource = countries;
        CountryInput.SelectedItem = countries.FirstOrDefault(region => region.TwoLetterISORegionName == geography?.CountryCode);
        CityInput.Text = geography?.City;
        AddressInput.Text = geography?.Address;
        FloorInput.Text = geography?.Floor;
        UnitInput.Text = geography?.Unit;
        LatitudeInput.Text = geography?.Latitude?.ToString("R", CultureInfo.CurrentCulture);
        LongitudeInput.Text = geography?.Longitude?.ToString("R", CultureInfo.CurrentCulture);
        lastAddressInput = ReadAddressInput();
        CountryInput.SelectionChanged += OnAddressInputChanged;
        CityInput.TextChanged += OnAddressInputChanged;
        AddressInput.TextChanged += OnAddressInputChanged;
        GeographicInput.IsCheckedChanged += async (_, _) =>
        {
            RefreshMap();
            RefreshLookupHelp();
            if (GeographicFields.IsEnabled)
            {
                await PreviewInitialLocationAsync();
            }
            else
            {
                addressRequest?.Cancel();
                lookupDeferred = false;
                ShowAddressWarning(null);
                ValidateCoordinateFields();
            }
        };
        NameInput.TextChanged += (_, _) =>
        {
            if (NameInput.State == LabeledTextBoxState.Error)
            {
                ValidateName();
            }
        };
        LatitudeInput.TextChanged += OnCoordinatesChanged;
        LongitudeInput.TextChanged += OnCoordinatesChanged;
        var map = LocationMap.Map;
        var worldMap = (loadMap ?? LoadMap)();
        hasWorldMap = worldMap is not null;
        if (worldMap is not null)
        {
            map.Layers.Add(new MemoryLayer
            {
                Features = [new RasterFeature(new MRaster(worldMap, WorldExtent))],
                Style = new RasterStyle()
            });
        }

        if (loadMap is null && tileHttpClient is not null)
        {
            // Mapsui 5.2 does not supply a tile cancellation token.
            streetLayer = new TileLayer(new LocationTileSource(tileHttpClient, lifetime.Token)) { Enabled = GeographicFields.IsEnabled };
            streetLayer.DataChanged += (_, e) =>
            {
                if (e.Error is not null)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!closed && streetLayer.Enabled)
                        {
                            MapStatus.Text = Translate(hasWorldMap ? LocationsKeys.StreetMapUnavailable : LocationsKeys.MapUnavailable);
                        }
                    });
                }
            };
            map.Layers.Add(streetLayer);
        }

        map.Navigator.RotationLock = true;
        map.ViewportInitialized += (_, _) =>
        {
            if (TryReadCoordinates(out _, out _))
            {
                CenterOnPin();
            }
            else
            {
                map.Navigator.ZoomToBox(WorldExtent);
            }
        };
        map.Navigator.ViewportChanged += (_, _) => RefreshMarker();
        LocationMap.AddHandler(PointerPressedEvent, OnMapPressed, RoutingStrategies.Tunnel);
        LocationMap.AddHandler(PointerMovedEvent, OnMapMoved, RoutingStrategies.Tunnel);
        LocationMap.AddHandler(PointerReleasedEvent, OnMapReleased, RoutingStrategies.Tunnel);
        Opened += async (_, _) =>
        {
            if (networkAvailability is not null)
            {
                networkAvailability.ChangedState += OnNetworkChanged;
            }

            NameInput.Focus();
            RefreshLookupHelp();
            await PreviewInitialLocationAsync();
        };
        Closed += (_, _) =>
        {
            closed = true;
            if (networkAvailability is not null)
            {
                networkAvailability.ChangedState -= OnNetworkChanged;
            }

            lifetime.Cancel();
            lifetime.Dispose();
            LocationMap.Dispose();
        };
        RefreshMap();
    }

    private void RefreshMap()
    {
        if (closed)
        {
            return;
        }

        GeographicFields.IsEnabled = GeographicInput.IsChecked == true;
        if (streetLayer is not null)
        {
            streetLayer.Enabled = GeographicFields.IsEnabled;
        }

        OsmAttributionBadge.IsVisible = streetLayer?.Enabled == true || matchedAddress;
        MapStatus.Text = hasWorldMap || streetLayer is not null ? null : Translate(LocationsKeys.MapUnavailable);
        RefreshMarker();
    }

    private void RefreshMarker()
    {
        if (closed)
        {
            return;
        }

        var valid = TryReadCoordinates(out var latitude, out var longitude);
        var viewport = LocationMap.Map.Navigator.Viewport;
        MapMarker.IsVisible = valid && (hasWorldMap || streetLayer?.Enabled == true);
        if (!MapMarker.IsVisible)
        {
            return;
        }

        var (x, y) = ProjectPin(latitude, longitude);
        var (pinX, pinY) = viewport.WorldToScreenXY(x, y);
        var pointDown = pinY >= MapMarker.Height || pinY >= viewport.Height / 2;
        MapMarker.RenderTransform = pointDown ? null : new Avalonia.Media.ScaleTransform(1, -1);
        Canvas.SetLeft(MapMarker, pinX - MapMarker.Width / 2);
        Canvas.SetTop(MapMarker, pointDown ? pinY - 42 : pinY - 2);
    }

    private static string Translate(string key) => LocationsKeys.Text.Get(key);

    private void OnMapPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!GeographicFields.IsEnabled || (!hasWorldMap && streetLayer is null) ||
            !e.GetCurrentPoint(LocationMap).Properties.IsLeftButtonPressed)
        {
            return;
        }

        addressRequest?.Cancel();
        e.Pointer.Capture(LocationMap);
        PlacePin(e.GetPosition(LocationMap));
        e.Handled = true;
    }

    private void OnMapMoved(object? sender, PointerEventArgs e)
    {
        if (e.Pointer.Captured == LocationMap && e.GetCurrentPoint(LocationMap).Properties.IsLeftButtonPressed)
        {
            PlacePin(e.GetPosition(LocationMap));
            e.Handled = true;
        }
    }

    private void OnMapReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer.Captured == LocationMap)
        {
            PlacePin(e.GetPosition(LocationMap));
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    private void PlacePin(Avalonia.Point point)
    {
        var (x, y) = LocationMap.Map.Navigator.Viewport.ScreenToWorldXY(point.X, point.Y);
        var (longitude, latitude) = SphericalMercator.ToLonLat(
            Math.Clamp(x, WorldExtent.MinX, WorldExtent.MaxX), Math.Clamp(y, WorldExtent.MinY, WorldExtent.MaxY));
        manualPlacement = true;
        SetCoordinates(latitude, Math.Clamp(longitude, -180, 180));
    }

    private void SetCoordinates(double latitude, double longitude)
    {
        applyingMatch = true;
        try
        {
            LatitudeInput.Text = latitude.ToString("R", CultureInfo.CurrentCulture);
            LongitudeInput.Text = longitude.ToString("R", CultureInfo.CurrentCulture);
        }
        finally
        {
            applyingMatch = false;
        }

        RefreshMap();
    }

    private void OnNameLostFocus(object? sender, RoutedEventArgs e) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (!closed && !NameInput.IsKeyboardFocusWithin)
            {
                ValidateName();
            }
        });

    private void OnCoordinateLostFocus(object? sender, RoutedEventArgs e) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (!closed && !LatitudeInput.IsKeyboardFocusWithin && !LongitudeInput.IsKeyboardFocusWithin)
            {
                ValidateCoordinateFields();
                CenterOnPin();
            }
        });

    private void OnCoordinatesChanged(object? sender, TextChangedEventArgs e)
    {
        if (!applyingMatch)
        {
            manualPlacement = true;
        }

        RefreshMap();
        if (!closed && (LatitudeInput.State == LabeledTextBoxState.Error || LongitudeInput.State == LabeledTextBoxState.Error))
        {
            ValidateCoordinateFields();
        }
    }

    private bool ValidateName()
    {
        var valid = Clean(NameInput.Text) is not null;
        SetFieldTooltip(NameInput, valid ? null : LocationsKeys.LocationNameRequired, LabeledTextBoxState.Error);
        return valid;
    }

    private bool ValidateCoordinateFields()
    {
        var optional = GeographicInput.IsChecked != true || CoordinatesEmpty;
        var latitudeValid = optional || (TryReadCoordinate(LatitudeInput.Text, out var latitude) && latitude is >= -90 and <= 90);
        var longitudeValid = optional || (TryReadCoordinate(LongitudeInput.Text, out var longitude) && longitude is >= -180 and <= 180);
        SetFieldTooltip(LatitudeInput, latitudeValid ? null : LocationsKeys.LatitudeInvalid, LabeledTextBoxState.Error);
        SetFieldTooltip(LongitudeInput, longitudeValid ? null : LocationsKeys.LongitudeInvalid, LabeledTextBoxState.Error);
        return latitudeValid && longitudeValid;
    }

    private static (double X, double Y) ProjectPin(double latitude, double longitude) =>
        SphericalMercator.FromLonLat(longitude, Math.Clamp(latitude, -MaxMapLatitude, MaxMapLatitude));

    private void CenterOnPin()
    {
        if (!closed && GeographicFields.IsEnabled && TryReadCoordinates(out var latitude, out var longitude))
        {
            var (x, y) = ProjectPin(latitude, longitude);
            LocationMap.Map.Navigator.CenterOnAndZoomTo(new MPoint(x, y), StreetResolution);
        }
    }

    private string? CountryCode => (CountryInput.SelectedItem as RegionInfo)?.TwoLetterISORegionName;

    private (string? Address, string? City, string? Country) ReadAddressInput() =>
        (Clean(AddressInput.Text), Clean(CityInput.Text), CountryCode);

    private void OnNetworkChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(async () =>
        {
            if (closed)
            {
                return;
            }

            RefreshLookupHelp();
            if (IsOffline)
            {
                lookupDeferred |= addressRequest is { IsCancellationRequested: false };
                addressRequest?.Cancel();
                ShowAddressWarning(GeographicFields.IsEnabled ? LocationsKeys.SearchOffline : null);
            }
            else if (lookupDeferred)
            {
                await MatchAddressAsync();
            }
            else if (addressWarningKey == LocationsKeys.SearchOffline)
            {
                ShowAddressWarning(null);
            }
        });

    private void RefreshLookupHelp() =>
        ToolTip.SetTip(AddressInput, Translate(IsOffline ? LocationsKeys.SearchOffline : LocationsKeys.LookupHelp));

    private Task PreviewInitialLocationAsync()
    {
        if (!TryReadCoordinates(out _, out _))
        {
            return MatchAddressAsync();
        }

        ShowAddressWarning(IsOffline && GeographicFields.IsEnabled ? LocationsKeys.SearchOffline : null);
        CenterOnPin();
        return Task.CompletedTask;
    }

    private async void OnAddressInputChanged(object? sender, RoutedEventArgs e)
    {
        var input = ReadAddressInput();
        if (input != lastAddressInput)
        {
            lastAddressInput = input;
            await MatchAddressAsync();
        }
    }

    private async Task MatchAddressAsync()
    {
        if (closed)
        {
            return;
        }

        addressRequest?.Cancel();
        var offline = IsOffline;
        var (address, city, country) = ReadAddressInput();
        lookupDeferred = false;
        ShowAddressWarning(offline && GeographicFields.IsEnabled ? LocationsKeys.SearchOffline : null);
        if (findAddress is null || !GeographicFields.IsEnabled || address is null || city is null || country is null)
        {
            return;
        }

        if (offline)
        {
            lookupDeferred = true;
            return;
        }

        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        addressRequest = request;
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500), request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (DeferLookupIfOffline())
            {
                return;
            }

            var results = await findAddress(address, city, country, request.Token);
            if (request.IsCancellationRequested || (address, city, country) != ReadAddressInput() ||
                DeferLookupIfOffline())
            {
                return;
            }

            var (match, rank) = LocationSearchResult.Best(results, country, city, address);
            if (match is null || rank == AddressMatch.None)
            {
                // The provider answered the request, so this is a place it does not have rather than a lookup
                // that failed.
                ShowAddressSuggestion(LocationsKeys.SearchNoMatches);
                return;
            }

            matchedAddress = true;
            if (!manualPlacement)
            {
                SetCoordinates(match.Latitude, match.Longitude);
                CenterOnPin();
            }

            // Only the street was confirmed: the pin needs moving before the location is trusted.
            ShowAddressSuggestion(rank == AddressMatch.Street ? LocationsKeys.SearchStreetOnly : null);
            RefreshMap();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // A newer address, a manual pin placement or closing the dialog canceled this lookup.
        }
        catch (Exception exception) when (exception is LocationLookupUnavailableException or HttpRequestException
            or IOException or OperationCanceledException or JsonException or InvalidOperationException
            or System.Collections.Generic.KeyNotFoundException or FormatException)
        {
            if (!request.IsCancellationRequested && (address, city, country) == ReadAddressInput() &&
                !DeferLookupIfOffline())
            {
                ShowAddressSuggestion(LocationsKeys.SearchUnavailable);
            }
        }
        finally
        {
            if (ReferenceEquals(addressRequest, request))
            {
                addressRequest = null;
            }
        }
    }

    private bool DeferLookupIfOffline()
    {
        if (!IsOffline)
        {
            return false;
        }

        lookupDeferred = true;
        ShowAddressWarning(LocationsKeys.SearchOffline);
        return true;
    }

    private void ShowAddressWarning(string? key)
    {
        addressWarningKey = key;
        SetFieldTooltip(AddressInput, key, LabeledTextBoxState.Warning);
    }

    private static void SetFieldTooltip(LabeledTextBox field, string? key, LabeledTextBoxState state)
    {
        field.State = key is null ? LabeledTextBoxState.Normal : state;
        field.Tooltip = key is null ? null : Translate(key);
    }

    /// <summary>Address advisories only speak while the pin is still the one the provider placed.</summary>
    private void ShowAddressSuggestion(string? key) => ShowAddressWarning(manualPlacement ? null : key);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private bool CoordinatesEmpty =>
        string.IsNullOrWhiteSpace(LatitudeInput.Text) && string.IsNullOrWhiteSpace(LongitudeInput.Text);

    private bool TryReadCoordinates(out double latitude, out double longitude)
    {
        var latitudeValid = TryReadCoordinate(LatitudeInput.Text, out latitude);
        var longitudeValid = TryReadCoordinate(LongitudeInput.Text, out longitude);
        return latitudeValid && longitudeValid && LocationGeography.HasValidCoordinates(latitude, longitude);
    }

    private static bool TryReadCoordinate(string? text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static byte[]? LoadMap()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri(
                "avares://SkyCD.Plugin.Feature.Locations/Assets/world-land-mercator.png"));
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private void OnSaveClicked(object? sender, RoutedEventArgs e)
    {
        EditorError.Text = null;
        var validName = ValidateName();
        var validCoordinates = ValidateCoordinateFields();
        if (!validName || !validCoordinates)
        {
            return;
        }

        var name = NameInput.Text!.Trim();
        LocationGeography? geography = null;
        if (GeographicInput.IsChecked == true)
        {
            var address = Clean(AddressInput.Text);
            if (TryReadCoordinates(out var latitude, out var longitude))
            {
                geography = new LocationGeography(address, latitude, longitude);
            }
            else
            {
                geography = new LocationGeography(address, null, null);
            }
            geography = geography with
            {
                CountryCode = CountryCode,
                City = Clean(CityInput.Text),
                Floor = Clean(FloorInput.Text),
                Unit = Clean(UnitInput.Text)
            };
        }

        if (save?.Invoke(name, geography) is { } error)
        {
            EditorError.Text = error;
            return;
        }

        Close();
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e) => Close();
}
