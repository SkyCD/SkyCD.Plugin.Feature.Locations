using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.Plugin.Feature.Locations.Parsing;
using Xunit;

namespace SkyCD.Plugin.Feature.Locations.Tests;

/// <summary>
/// Coverage for the way a geocoder really spells the addresses it returns (#2427): the street type comes back in
/// the abbreviated form OpenStreetMap stores, so the variants a resident types still have to be recognised as the
/// same place while a different street, number or type must not be.
/// </summary>
public sealed class AddressMatchingTests
{
    [Theory]
    [InlineData("Geležinio Vilko g. 14", "Geležinio Vilko g. 14", "Exact")]
    [InlineData("Geležinio Vilko g. 14", "Geležinio Vilko gatvė 14", "Exact")]
    [InlineData("Geležinio Vilko g. 14", "Geležinio Vilko gatvės 14", "Exact")]
    [InlineData("Geležinio Vilko g. 14", "14 Geležinio Vilko gatvė", "Exact")]
    [InlineData("Geležinio Vilko g. 14", "GELEŽINIO VILKO G 14", "Exact")]
    [InlineData("Gedimino pr. 9", "Gedimino prospektas 9", "Exact")]
    [InlineData("Gedimino pr. 9", "Gedimino prospekto 9", "Exact")]
    [InlineData("Laisvės a. 5", "Laisvės aikštė 5", "Exact")]
    [InlineData("Kantstraße 5", "Kantstr. 5", "Exact")]
    [InlineData("Oxford Street 100", "100 Oxford St", "Exact")]
    [InlineData("Marszałkowska 15", "ul. Marszałkowska 15", "Exact")]
    [InlineData("Naruto road 101", "Naruto Rd. 101", "Exact")]
    [InlineData("Geležinio Vilko g. 14", "Geležinio Vilko 14", "Exact")]
    [InlineData("Gedimino pr.", "Gedimino pr.", "Exact")]
    [InlineData("Vilko g. 14", "Vilko 14", "Exact")]
    [InlineData("Oxford Road 100", "Oxford Street 100", "None")]
    [InlineData("Gedimino pr. 99", "Gedimino pr. 9", "None")]
    [InlineData("Geležinkelio g. 14", "Geležinio Vilko g. 14", "None")]
    [InlineData("Neue Kantstraße 5", "Kantstr. 5", "None")]
    [InlineData("Springfield Ave 4", "Spring Ave 4", "None")]
    [InlineData("Vilko g. 14", "Geležinio Vilko g. 14", "None")]
    [InlineData("Gedimino pr. 9", "Gedimino a. 9", "None")]
    [InlineData("Gedimino pr. 9", "", "None")]
    [InlineData("Gedimino pr.", "Gedimino pr. 9", "Street")]
    [InlineData("High Street 73", "High Street", "Street")]
    public void GradesProviderSpellingAgainstTheTypedAddress(
        string providerAddress, string typedAddress, string expected) =>
        Assert.Equal(expected, AddressMatcher.Compare(providerAddress, typedAddress).ToString());

    [Fact]
    public void RequiresTheSameCountryAndSettlementBeforeGradingTheStreet()
    {
        var result = new LocationSearchResult("LT", "Vilnius", "Geležinio Vilko g. 14", 54.684922, 25.2600448);

        Assert.Equal(AddressMatch.Exact, result.Rank("LT", "Vilnius", "Geležinio Vilko gatvė 14"));
        Assert.Equal(AddressMatch.None, result.Rank("lv", "Vilnius", "Geležinio Vilko gatvė 14"));
        Assert.Equal(AddressMatch.None, result.Rank("LT", "Kaunas", "Geležinio Vilko gatvė 14"));
        Assert.Equal(AddressMatch.None, result.Rank("LT", "Vilnius", "Geležinio Vilko g. 15"));
    }

    [Fact]
    public void TreatsOnlyTheIdenticalWordsAsTheSameSettlement()
    {
        Assert.True(AddressMatcher.SameWords("Vilnius", "vilnius"));
        Assert.True(AddressMatcher.SameWords("Vilnius m.", "M. Vilnius"));
        Assert.False(AddressMatcher.SameWords("Visaginas", "Vilnius"));
        Assert.False(AddressMatcher.SameWords("Vilniaus m.", "Vilnius m"));
        Assert.False(AddressMatcher.SameWords(null, "Vilnius"));
        Assert.False(AddressMatcher.SameWords("Vilnius", " "));
    }

    [Fact]
    public void PrefersTheResultConfirmingTheHouseNumberOverAnEarlierStreet()
    {
        var street = new LocationSearchResult("LT", "Vilnius", "Gedimino pr.", 54.6870, 25.2850);
        var house = new LocationSearchResult("LT", "Vilnius", "Gedimino pr. 9", 54.6873532, 25.2817067);

        var (match, rank) = LocationSearchResult.Best([street, house], "LT", "Vilnius", "Gedimino pr. 9");

        Assert.Equal(AddressMatch.Exact, rank);
        Assert.Same(house, match);
    }

    [Fact]
    public void FallsBackToTheStreetResultWhenNoHouseNumberWasConfirmed()
    {
        var elsewhere = new LocationSearchResult("LT", "Kėdainiai", "Gedimino pr. 9", 55.29, 23.96);
        var street = new LocationSearchResult("LT", "Vilnius", "Gedimino pr.", 54.6870, 25.2850);

        var (match, rank) = LocationSearchResult.Best([elsewhere, street], "LT", "Vilnius", "Gedimino pr. 9");

        Assert.Equal(AddressMatch.Street, rank);
        Assert.Same(street, match);
    }

    [Fact]
    public void ReturnsNothingWhenNoResultDescribesTheTypedPlace()
    {
        var elsewhere = new LocationSearchResult("LT", "Vilnius", "Gedimino pr. 9", 54.68, 25.28);

        var (match, rank) = LocationSearchResult.Best([elsewhere], "LT", "Vilnius", "Kęstučio g. 3");

        Assert.Null(match);
        Assert.Equal(AddressMatch.None, rank);
    }
}
