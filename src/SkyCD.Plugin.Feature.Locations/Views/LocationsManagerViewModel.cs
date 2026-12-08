using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.SDK.Capabilities.Catalog.Locations;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.SDK.Plugins;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.UI.Localization;
using SkyCD.UI.Configuration;

namespace SkyCD.Plugin.Feature.Locations.Views;

/// <summary>
/// Edits locations through the API supplied by the owning view.
/// </summary>
public sealed partial class LocationsManagerViewModel : ObservableObject
{
    private readonly ILocationApi api;
    private readonly Action? onChanged;
    private readonly IHostDialogService? dialogApi;

    public LocationsManagerViewModel(ILocationApi api, Action? onChanged = null, IHostDialogService? dialogApi = null)
    {
        this.api = api ?? throw new ArgumentNullException(nameof(api));
        this.onChanged = onChanged;
        this.dialogApi = dialogApi;
        Reload();
    }

    public ObservableCollection<LocationRow> Locations { get; } = [];

    [ObservableProperty] private LocationRow? selectedLocation;
    [ObservableProperty] private string statusText = string.Empty;
    [ObservableProperty] private string errorText = string.Empty;
    [ObservableProperty] private bool isCatalogOpen;

    public bool ShowCatalogUnavailable => !IsCatalogOpen;

    public bool HasStatus => !string.IsNullOrEmpty(StatusText);

    public bool HasError => !string.IsNullOrEmpty(ErrorText);

    /// <summary>Raised when Add or a row's Edit action runs; the view answers with the location editor.</summary>
    internal event Action<LocationRow?>? LocationEditorRequested;

    partial void OnIsCatalogOpenChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowCatalogUnavailable));
        NotifyCommands();
    }

    partial void OnStatusTextChanged(string value) => OnPropertyChanged(nameof(HasStatus));

    partial void OnErrorTextChanged(string value) => OnPropertyChanged(nameof(HasError));

    [RelayCommand(CanExecute = nameof(CanAddLocation))]
    private void AddLocation() => LocationEditorRequested?.Invoke(null);

    private bool CanAddLocation() => IsCatalogOpen;

    [RelayCommand(CanExecute = nameof(CanEditLocation))]
    private void EditLocation(LocationRow row) => LocationEditorRequested?.Invoke(row);

    private bool CanEditLocation(LocationRow row) => IsCatalogOpen && Locations.Contains(row);

    [RelayCommand(CanExecute = nameof(CanDeleteLocation))]
    private async Task DeleteLocationAsync(LocationRow row)
    {
        ErrorText = string.Empty;
        if (!Locations.Contains(row))
        {
            return;
        }

        if (dialogApi is not null && !await ConfirmDeleteAsync(row).ConfigureAwait(false))
        {
            return;
        }

        var usageCount = row.UsageCount;
        try
        {
            api.DeleteLocation(row.Id);
            Reload();
            StatusText = usageCount > 0
                ? LocationsKeys.Text.Format(LocationsKeys.LocationDeletedInUse, row.Name, usageCount)
                : LocationsKeys.Text.Format(LocationsKeys.LocationDeleted, row.Name);
            onChanged?.Invoke();
        }
        catch (LocationApiException exception)
        {
            ErrorText = Describe(exception);
        }
    }

    private bool CanDeleteLocation(LocationRow row) => IsCatalogOpen && Locations.Contains(row);

    private async Task<bool> ConfirmDeleteAsync(LocationRow row)
    {
        var localization = LocationsKeys.Text;
        var question = row.UsageCount > 0
            ? localization.Format(LocationsKeys.DeleteLocationInUseConfirm, row.Name, row.UsageCount)
            : localization.Format(LocationsKeys.DeleteLocationConfirm, row.Name);
        var result = await dialogApi!.AskAsync(new QuestionRequest(
            localization.Get(LocationsKeys.DeleteLocationTitle), question, QuestionButtons.YesNo)).ConfigureAwait(false);
        return result == QuestionResult.Yes;
    }

    internal LocationGeography? GetGeography(LocationRow? row) =>
        row is null ? null : (api as ILocationGeographyApi)?.GetGeography(row.Id);

    internal string? SaveLocation(LocationRow? row, string name, LocationGeography? geography)
    {
        ErrorText = string.Empty;
        var geographyApi = api as ILocationGeographyApi;
        try
        {
            if (geographyApi is null && geography is not null)
            {
                throw new LocationApiCatalogUnavailableException();
            }

            var previous = GetGeography(row);
            string id = string.Empty;
            void Save()
            {
                if (row is null)
                {
                    id = api.CreateLocation(name).Id;
                }
                else
                {
                    id = row.Id;
                    api.RenameLocation(id, name);
                }

                if (geography != previous)
                {
                    geographyApi?.SetGeography(id, geography);
                }
            }

            if (api is ILocationEditBatch batch)
            {
                batch.CaptureLocationEditBatch()(Save);
            }
            else
            {
                Save();
            }

            Reload(id);
            StatusText = LocationsKeys.Text.Format(
                row is null ? LocationsKeys.LocationCreated : LocationsKeys.LocationUpdated, name.Trim());
            onChanged?.Invoke();
            return null;
        }
        catch (LocationApiException exception)
        {
            return Describe(exception);
        }
    }

    internal string? ApplyPreparedLocationEdits(Action apply)
    {
        try
        {
            apply();
            ErrorText = string.Empty;
            return null;
        }
        catch (LocationApiException exception)
        {
            ErrorText = Describe(exception);
            return ErrorText;
        }
        catch (Exception exception)
        {
            PluginFailure.Publish(GetType(), "configure", exception);
            ErrorText = LocationsKeys.Text.Get(LocationsKeys.LocationSaveFailed);
            return ErrorText;
        }
    }

    private void Reload(string? selectId = null)
    {
        IsCatalogOpen = api.IsCatalogOpen;
        selectId ??= SelectedLocation?.Id;
        Locations.Clear();
        if (IsCatalogOpen)
        {
            foreach (var location in api.GetLocations())
            {
                Locations.Add(new LocationRow(location.Id, location.Name, location.UsageCount));
            }
        }

        SelectedLocation = Locations.FirstOrDefault(location => location.Id == selectId) ?? Locations.FirstOrDefault();
        NotifyCommands();
    }

    private void NotifyCommands()
    {
        AddLocationCommand.NotifyCanExecuteChanged();
        EditLocationCommand.NotifyCanExecuteChanged();
        DeleteLocationCommand.NotifyCanExecuteChanged();
    }

    private static string Describe(LocationApiException exception) => exception switch
    {
        LocationApiNameRequiredException => LocationsKeys.Text.Get(LocationsKeys.LocationNameRequired),
        LocationApiDuplicateNameException duplicate =>
            LocationsKeys.Text.Format(LocationsKeys.LocationNameDuplicate, duplicate.Name),
        LocationApiCatalogUnavailableException => LocationsKeys.Text.Get(LocationsKeys.CatalogUnavailable),
        LocationApiNotFoundException or LocationApiEntryNotFoundException =>
            LocationsKeys.Text.Get(LocationsKeys.LocationNotFound),
        _ => exception.Message
    };
}
