using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.SDK.Capabilities.Networking;
using SkyCD.SDK.Services;
using SkyCD.UI.Configuration;

namespace SkyCD.Plugin.Feature.Locations.Views;

public partial class LocationsView : UserControl, IDeferredPluginSettings
{
    private LocationsManagerViewModel? boundViewModel;

    public LocationsView() => InitializeComponent();

    internal Func<string, string, string, CancellationToken, Task<LocationSearchResult[]>>? FindAddress { get; init; }

    internal IHttpClient? TileHttpClient { get; init; }

    internal INetworkAvailability? NetworkAvailability { get; init; }

    internal Action? ApplyLocationEdits { get; init; }

    int IDeferredPluginSettings.CommitOrder => int.MaxValue;

    public string? CommitPreparedSettings() =>
        ApplyLocationEdits is { } apply ? boundViewModel?.ApplyPreparedLocationEdits(apply) : null;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (ReferenceEquals(boundViewModel, DataContext))
        {
            return;
        }

        if (boundViewModel is not null)
        {
            boundViewModel.LocationEditorRequested -= OnLocationEditorRequested;
        }

        boundViewModel = DataContext as LocationsManagerViewModel;
        if (boundViewModel is not null)
        {
            boundViewModel.LocationEditorRequested += OnLocationEditorRequested;
        }
    }

    private void OnLocationsListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (boundViewModel is not { } viewModel ||
            FindLocationRow(e.Source as Visual) is not { } row)
        {
            return;
        }

        viewModel.SelectedLocation = row;
        e.Handled = true;
        viewModel.EditLocationCommand.Execute(row);
    }

    private void OnLocationsListKeyDown(object? sender, KeyEventArgs e)
    {
        if (boundViewModel is not { } viewModel || e.KeyModifiers != KeyModifiers.None ||
            e.Key is not (Key.F2 or Key.Enter) || viewModel.SelectedLocation is not { } selected)
        {
            return;
        }

        if (viewModel.EditLocationCommand.CanExecute(selected))
        {
            e.Handled = true;
            viewModel.EditLocationCommand.Execute(selected);
        }
    }

    private async void OnLocationEditorRequested(LocationRow? row)
    {
        if (boundViewModel is not { } viewModel || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var dialog = new LocationEditorWindow(row?.Name, viewModel.GetGeography(row),
            (name, geography) => viewModel.SaveLocation(row, name, geography),
            findAddress: FindAddress, networkAvailability: NetworkAvailability, tileHttpClient: TileHttpClient);
        await dialog.ShowDialog(owner);
    }

    private static LocationRow? FindLocationRow(Visual? source)
    {
        for (var visual = source; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual.DataContext is LocationRow row)
            {
                return row;
            }
        }

        return null;
    }
}
