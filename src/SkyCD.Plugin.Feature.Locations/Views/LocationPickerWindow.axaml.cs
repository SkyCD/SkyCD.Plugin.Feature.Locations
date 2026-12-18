using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using SkyCD.Plugin.Feature.Locations.Models;

namespace SkyCD.Plugin.Feature.Locations.Views;

public partial class LocationPickerWindow : Window
{
    public LocationPickerWindow() => InitializeComponent();

    internal LocationPickerWindow(IReadOnlyList<LocationPickerOption> options, string? selectedId) : this()
    {
        Title = LocationsKeys.Text.Get(LocationsKeys.ChooseLocationTitle);
        ChoicesList.ItemsSource = options;
        ChoicesList.SelectedItem = options.FirstOrDefault(option =>
                                      string.Equals(option.Id, selectedId, StringComparison.Ordinal))
                                  ?? options.FirstOrDefault();
        EmptyText.IsVisible = options.Count == 0;
        SelectButton.IsEnabled = options.Count > 0;
    }

    private LocationPickerOption? SelectedOption => ChoicesList.SelectedItem as LocationPickerOption;

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e) =>
        SelectButton.IsEnabled = SelectedOption is not null;

    private void OnSelectClicked(object? sender, RoutedEventArgs e)
    {
        if (SelectedOption is { } option)
        {
            Close(option);
        }
    }

    private void OnChoicesDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (SelectedOption is { } option)
        {
            e.Handled = true;
            Close(option);
        }
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e) => Close((LocationPickerOption?)null);
}
