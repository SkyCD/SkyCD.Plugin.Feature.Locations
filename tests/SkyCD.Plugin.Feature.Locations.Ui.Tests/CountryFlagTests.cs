using SkyCD.Plugin.Feature.Locations.Models;
using System;
using System.Globalization;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Flags.Icons;
using Flags.Icons.Avalonia;
using SkyCD.Plugin.Feature.Locations.Views;
using Xunit;

namespace SkyCD.Plugin.Feature.Locations.Ui.Tests;

public sealed class CountryFlagTests
{
    [AvaloniaTheory]
    [InlineData("US", TwemojiFlag.US)]
    [InlineData("us", TwemojiFlag.US)]
    [InlineData("GB", TwemojiFlag.GB)]
    [InlineData("LT", TwemojiFlag.LT)]
    [InlineData("BQ", TwemojiFlag.BQ)]
    [InlineData("EA", TwemojiFlag.EA)]
    public void KnownIsoCodesMapToTheirTwemojiArtwork(string countryCode, TwemojiFlag expected) =>
        Assert.Equal(expected, CountryFlagConverter.Resolve(countryCode));

    [AvaloniaTheory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("AN")]
    [InlineData("ZZ")]
    [InlineData("12")]
    [InlineData("USA")]
    public void CodesWithoutFlagArtworkResolveToNone(string? countryCode) =>
        Assert.Equal(TwemojiFlag.None, CountryFlagConverter.Resolve(countryCode));

    [AvaloniaFact]
    public void SelectedCountryShowsMatchingFlagIconInTheClosedComboBox()
    {
        var dialog = NewDialog("US");
        dialog.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var combo = dialog.FindControl<ComboBox>("CountryInput")!;
            Assert.NotNull(combo.ItemTemplate);
            Assert.IsType<RegionInfo>(combo.SelectedItem);
            var icon = combo.GetVisualDescendants().OfType<FlagIcon>().FirstOrDefault();
            Assert.NotNull(icon);
            Assert.Equal(TwemojiFlag.US, icon!.Twemoji);
            Assert.NotNull(icon.Source);
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaFact]
    public void CountryWithoutFlagArtworkStillShowsItsName()
    {
        if (unmappedRegionCode is null)
        {
            Assert.Skip("Every country this platform offers has Twemoji artwork.");
        }

        var dialog = NewDialog(unmappedRegionCode!);
        dialog.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var combo = dialog.FindControl<ComboBox>("CountryInput")!;
            var selected = Assert.IsType<RegionInfo>(combo.SelectedItem);
            var icon = combo.GetVisualDescendants().OfType<FlagIcon>().FirstOrDefault();
            Assert.NotNull(icon);
            Assert.Equal(TwemojiFlag.None, icon!.Twemoji);
            Assert.Null(icon.Source);
            Assert.Contains(combo.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == selected.DisplayName);
        }
        finally
        {
            dialog.Close();
        }
    }

    // The picker lists the regions of the running platform, and Twemoji covers every current ISO 3166-1
    // code plus a few more, so only a platform that still offers a retired region reaches the fallback.
    private static readonly string? unmappedRegionCode = CultureInfo.GetCultures(CultureTypes.SpecificCultures)
        .Select(culture => new RegionInfo(culture.Name).TwoLetterISORegionName)
        .Distinct()
        .FirstOrDefault(code => CountryFlagConverter.Resolve(code) == TwemojiFlag.None);

    private static LocationEditorWindow NewDialog(string countryCode) =>
        new("Archive", new LocationGeography(null, null, null) { CountryCode = countryCode }, null, LoadWorldMap);

    private static byte[] LoadWorldMap()
    {
        using var stream = AssetLoader.Open(
            new Uri("avares://SkyCD.Plugin.Feature.Locations/Assets/world-land-mercator.png"));
        using var buffer = new System.IO.MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
