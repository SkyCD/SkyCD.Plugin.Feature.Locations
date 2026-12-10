using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Plugin.Feature.Locations.Configuration;
using SkyCD.Plugin.Feature.Locations.Exceptions;
using SkyCD.SDK.Capabilities.Ui;
using SkyCD.SDK.Plugins;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.Locations.Views;

/// <summary>
/// Edits reusable location presets in the Options page.
/// </summary>
public sealed partial class LocationsManagerViewModel : ObservableObject
{
    private readonly LocationOptionsDraft draft;
    private readonly IHostDialogService? dialogApi;

    internal LocationsManagerViewModel(LocationOptionsDraft draft, IHostDialogService? dialogApi = null)
    {
        this.draft = draft;
        this.dialogApi = dialogApi;
        Reload();
    }

    public ObservableCollection<LocationRow> Locations { get; } = [];

    [ObservableProperty] private LocationRow? selectedLocation;
    [ObservableProperty] private string statusText = string.Empty;
    [ObservableProperty] private string errorText = string.Empty;
    public bool HasStatus => !string.IsNullOrEmpty(StatusText);

    public bool HasError => !string.IsNullOrEmpty(ErrorText);

    /// <summary>Raised when Add or a row's Edit action runs; the view answers with the location editor.</summary>
    internal event Action<LocationRow?>? LocationEditorRequested;

    partial void OnStatusTextChanged(string value) => OnPropertyChanged(nameof(HasStatus));

    partial void OnErrorTextChanged(string value) => OnPropertyChanged(nameof(HasError));

    [RelayCommand]
    private void AddLocation() => LocationEditorRequested?.Invoke(null);

    [RelayCommand(CanExecute = nameof(CanEditLocation))]
    private void EditLocation(LocationRow row) => LocationEditorRequested?.Invoke(row);

    private bool CanEditLocation(LocationRow row) => Locations.Contains(row);

    [RelayCommand(CanExecute = nameof(CanDeleteLocation))]
    private async Task DeleteLocationAsync(LocationRow row)
    {
        ErrorText = string.Empty;
        if (!Locations.Contains(row))
        {
            return;
        }

        if (dialogApi is not null && !await ConfirmDeleteAsync(row))
        {
            return;
        }

        try
        {
            draft.DeleteLocation(row.Id);
            Reload();
            StatusText = LocationsKeys.Text.Format(LocationsKeys.LocationDeleted, row.Name);
        }
        catch (LocationApiException exception)
        {
            ErrorText = Describe(exception);
        }
    }

    private bool CanDeleteLocation(LocationRow row) => Locations.Contains(row);

    private async Task<bool> ConfirmDeleteAsync(LocationRow row)
    {
        var localization = LocationsKeys.Text;
        var question = localization.Format(LocationsKeys.DeleteLocationConfirm, row.Name);
        var result = await dialogApi!.AskAsync(new QuestionRequest(
            localization.Get(LocationsKeys.DeleteLocationTitle), question, QuestionButtons.YesNo));
        return result == QuestionResult.Yes;
    }

    internal LocationGeography? GetGeography(LocationRow? row) =>
        row is null ? null : draft.GetGeography(row.Id);

    internal string? SaveLocation(LocationRow? row, string name, LocationGeography? geography)
    {
        ErrorText = string.Empty;
        try
        {
            var location = draft.SaveLocation(row?.Id, name, geography);
            Reload(location.Id);
            StatusText = LocationsKeys.Text.Format(
                row is null ? LocationsKeys.LocationCreated : LocationsKeys.LocationUpdated, location.Name);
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
        selectId ??= SelectedLocation?.Id;
        Locations.Clear();
        foreach (var location in draft.GetLocations())
        {
            Locations.Add(new LocationRow(location.Id, location.Name));
        }

        SelectedLocation = Locations.FirstOrDefault(location => location.Id == selectId) ?? Locations.FirstOrDefault();
        NotifyCommands();
    }

    private void NotifyCommands()
    {
        EditLocationCommand.NotifyCanExecuteChanged();
        DeleteLocationCommand.NotifyCanExecuteChanged();
    }

    private static string Describe(LocationApiException exception)
    {
        var translated = exception switch
        {
            LocationApiNameRequiredException => LocationsKeys.Text.Get(LocationsKeys.NameRequiredException),
            LocationApiDuplicateNameException duplicate =>
                LocationsKeys.Text.Format(LocationsKeys.DuplicateNameException, duplicate.Name),
            LocationApiNotFoundException => LocationsKeys.Text.Get(LocationsKeys.NotFoundException),
            LocationApiCoordinatesException => LocationsKeys.Text.Get(LocationsKeys.CoordinatesException),
            _ => null
        };
        return translated is null || translated.StartsWith("exceptions.", StringComparison.Ordinal)
            ? exception.Message
            : translated;
    }
}
