using SkyCD.SDK.Localization;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.Locations.Models;

/// <summary>Short localization keys owned by the locations plugin, resolved in <see cref="Namespace"/>.</summary>
public static class LocationsKeys
{
    /// <summary>Translation namespace for this plugin, derived like the host registry derives it.</summary>
    public static readonly string Namespace = TranslationNamespace.FromAssemblyName(
        typeof(LocationsKeys).Assembly.GetName().Name, PluginId);

    /// <summary>Short-key lookups in <see cref="Namespace"/>.</summary>
    public static readonly ILocalizationScope Text = LocalizationService.Current.ForNamespace(Namespace);

    // Plugin id from AssemblyInfo.cs; used only when the assembly falls outside the SkyCD.Plugin.* convention.
    private const string PluginId = "skycd.locations";

    public const string NewLocation = "dialog.location_editor.new_title";
    public const string EditLocation = "dialog.location_editor.edit_title";
    public const string LocationName = "dialog.location_editor.name";
    public const string Geographic = "dialog.location_editor.geographic";
    public const string Address = "dialog.location_editor.address";
    public const string Country = "dialog.location_editor.country";
    public const string City = "dialog.location_editor.city";
    public const string Floor = "dialog.location_editor.floor";
    public const string Unit = "dialog.location_editor.unit";
    public const string Latitude = "dialog.location_editor.latitude";
    public const string Longitude = "dialog.location_editor.longitude";
    public const string LatitudeInvalid = "message.location_editor.latitude_invalid";
    public const string LongitudeInvalid = "message.location_editor.longitude_invalid";
    public const string MapUnavailable = "message.location_editor.map_unavailable";
    public const string StreetMapUnavailable = "message.location_editor.street_map_unavailable";
    public const string PinHelp = "dialog.location_editor.pin_help";
    public const string LookupHelp = "dialog.location_editor.lookup_help";
    public const string OsmAttribution = "dialog.location_editor.osm_attribution";
    public const string SearchNoMatches = "message.location_editor.search_no_matches";
    public const string SearchStreetOnly = "message.location_editor.search_street_only";
    public const string SearchOffline = "message.location_editor.search_offline";
    public const string SearchUnavailable = "exceptions.sky_cd.plugin.feature.locations.exceptions.location_lookup_unavailable_exception";

    public const string DeleteLocationTitle = "dialog.delete_location.title";
    public const string DeleteLocationConfirm = "dialog.delete_location.confirm";

    public const string Locations = "window.locations.title";
    public const string ManageHint = "window.locations.hint";
    public const string NameColumn = "column.locations.name";
    public const string AddLocationTooltip = "window.locations.add.tooltip";
    public const string EditLocationTooltip = "window.locations.edit.tooltip";
    public const string DeleteLocationTooltip = "window.locations.delete.tooltip";

    public const string LocationColumn = "column.catalog.location";
    public const string AssignLocation = "menu.catalog.assign_location";
    public const string ClearLocation = "menu.catalog.clear_location";
    public const string ChooseLocationTitle = "dialog.location_picker.title";
    public const string NoLocations = "message.location_picker.empty";

    public const string CoordinatesException = "exceptions.sky_cd.plugin.feature.locations.exceptions.location_api_coordinates_exception";
    public const string DuplicateNameException = "exceptions.sky_cd.plugin.feature.locations.exceptions.location_api_duplicate_name_exception";
    public const string NameRequiredException = "exceptions.sky_cd.plugin.feature.locations.exceptions.location_api_name_required_exception";
    public const string NotFoundException = "exceptions.sky_cd.plugin.feature.locations.exceptions.location_api_not_found_exception";

    public const string LocationNameRequired = "message.location.name_required";
    public const string LocationSaveFailed = "message.location.save_failed";
}
