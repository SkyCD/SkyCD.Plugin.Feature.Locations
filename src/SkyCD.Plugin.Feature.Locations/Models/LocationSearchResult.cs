using System;
using System.Collections.Generic;
using SkyCD.Plugin.Feature.Locations.Parsing;

namespace SkyCD.Plugin.Feature.Locations.Models;

internal sealed record LocationSearchResult(
    string? CountryCode, string? City, string Address, double Latitude, double Longitude)
{
    /// <summary>How well this result describes the requested place.</summary>
    internal AddressMatch Rank(string country, string city, string address) =>
        string.Equals(CountryCode, country, StringComparison.OrdinalIgnoreCase) &&
        AddressMatcher.SameWords(City, city)
            ? AddressMatcher.Compare(Address, address)
            : AddressMatch.None;

    /// <summary>
    /// The closest result to what was typed, preferring one that confirms the house number. Providers list
    /// their results by relevance, so the first exact one wins and a bare street is only used when nothing
    /// better came back.
    /// </summary>
    internal static (LocationSearchResult? Result, AddressMatch Rank) Best(
        IEnumerable<LocationSearchResult> results, string country, string city, string address)
    {
        LocationSearchResult? match = null;
        var rank = AddressMatch.None;
        foreach (var result in results)
        {
            var candidate = result.Rank(country, city, address);
            if (candidate <= rank)
            {
                continue;
            }

            match = result;
            rank = candidate;
            if (candidate == AddressMatch.Exact)
            {
                break;
            }
        }

        return (match, rank);
    }
}
