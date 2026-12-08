using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using SkyCD.Plugin.Feature.Locations.Models;

namespace SkyCD.Plugin.Feature.Locations.Parsing;

/// <summary>
/// Compares the address a provider returned with the address that was typed. Providers echo a street type the
/// way OpenStreetMap stores it, so an abbreviation, a full or inflected name and no type at all have to read as
/// the same street, while a different type still has to read as a different place.
/// </summary>
internal static class AddressMatcher
{
    private static readonly Regex TokenPattern = new(@"[\p{L}\p{M}\p{Nd}]+", RegexOptions.Compiled);

    private static readonly (string From, string To)[] Folds =
    [
        ("ß", "ss"), ("ø", "o"), ("đ", "d"), ("ð", "d"), ("ł", "l"), ("þ", "th"),
        ("æ", "ae"), ("œ", "oe"), ("ç", "c"), ("ı", "i"), ("ğ", "g")
    ];

    /// <summary>
    /// Street types in the languages the catalog is likely to hold, each spelling mapped to one key per type. A
    /// token that is not listed stays a street-name token, so an unknown type is never guessed at and an
    /// abbreviated address simply falls back to the strict comparison. Single letters are limited to the types
    /// that dominate real addresses, because a lone letter is more often the initial of a name.
    /// </summary>
    private static readonly Dictionary<string, string> StreetTypes = new(StringComparer.Ordinal)
    {
        // Lithuanian.
        ["g"] = "street",
        ["gatve"] = "street",
        ["gatves"] = "street",
        ["gatvei"] = "street",
        ["gatveje"] = "street",
        ["pr"] = "prospect",
        ["prospektas"] = "prospect",
        ["prospekto"] = "prospect",
        ["prospekte"] = "prospect",
        ["al"] = "alley",
        ["aleja"] = "alley",
        ["alejos"] = "alley",
        ["alejai"] = "alley",
        ["alejoje"] = "alley",
        ["skg"] = "crossstreet",
        ["skersgatvis"] = "crossstreet",
        ["skersgatvio"] = "crossstreet",
        ["tak"] = "path",
        ["takas"] = "path",
        ["tako"] = "path",
        ["take"] = "path",
        ["a"] = "square",
        ["aikste"] = "square",
        ["aikstes"] = "square",
        ["aikstei"] = "square",

        // English.
        ["st"] = "street",
        ["street"] = "street",
        ["rd"] = "road",
        ["road"] = "road",
        ["ave"] = "avenue",
        ["av"] = "avenue",
        ["avenue"] = "avenue",
        ["blvd"] = "boulevard",
        ["boulevard"] = "boulevard",
        ["ln"] = "lane",
        ["lane"] = "lane",
        ["dr"] = "drive",
        ["drive"] = "drive",
        ["ct"] = "court",
        ["court"] = "court",
        ["hwy"] = "highway",
        ["highway"] = "highway",
        ["sq"] = "square",
        ["square"] = "square",
        ["ter"] = "terrace",
        ["terrace"] = "terrace",
        ["cir"] = "circle",
        ["circle"] = "circle",
        ["pkwy"] = "parkway",
        ["parkway"] = "parkway",
        ["pl"] = "place",
        ["place"] = "place",
        ["cres"] = "crescent",
        ["crescent"] = "crescent",
        ["way"] = "way",
        ["close"] = "close",
        ["path"] = "path",
        ["row"] = "row",
        ["mews"] = "mews",
        ["alley"] = "alley",
        ["quay"] = "quay",
        ["esplanade"] = "esplanade",

        // German.
        ["str"] = "street",
        ["strasse"] = "street",
        ["gasse"] = "lane",
        ["weg"] = "way",
        ["platz"] = "square",
        ["allee"] = "avenue",
        ["ring"] = "ring",
        ["chaussee"] = "road",

        // French.
        ["rue"] = "street",
        ["chemin"] = "path",
        ["imp"] = "lane",
        ["impasse"] = "lane",
        ["quai"] = "quay",
        ["rte"] = "road",
        ["route"] = "road",
        ["cours"] = "road",
        ["sente"] = "path",

        // Polish, Czech, Slovak.
        ["ul"] = "street",
        ["ulica"] = "street",
        ["os"] = "estate",
        ["osiedle"] = "estate",
        ["plac"] = "place",
        ["bulwary"] = "boulevard",
        ["namesti"] = "square",
        ["trida"] = "avenue",

        // Latvian, Estonian, Finnish.
        ["iela"] = "street",
        ["prospekts"] = "prospect",
        ["tanav"] = "street",
        ["maantee"] = "highway",
        ["katu"] = "street",
        ["kuja"] = "lane",

        // Hungarian.
        ["utca"] = "street",
        ["korut"] = "ring",
        ["koert"] = "square",
        ["sgt"] = "square",

        // Spanish, Italian, Portuguese.
        ["c"] = "street",
        ["cl"] = "street",
        ["calle"] = "street",
        ["via"] = "street",
        ["rua"] = "street",
        ["travesia"] = "crossstreet",
        ["pasaje"] = "lane",
        ["estrada"] = "road",
        ["carretera"] = "highway",
        ["vicolo"] = "lane",

        // Nordic.
        ["gatan"] = "street",
        ["vagen"] = "road",
        ["veien"] = "road",
        ["all"] = "alley",
        ["plass"] = "square",

        // East Slavic.
        ["per"] = "lane",
        ["tupik"] = "lane",
        ["nab"] = "quay",
        ["sh"] = "highway",
        ["prospekt"] = "prospect",

        // Dutch.
        ["straat"] = "street",
        ["laan"] = "avenue"
    };

    /// <summary>
    /// Street types written onto the end of the name, which is how German, Dutch and Scandinavian addresses
    /// store them, so that "Kantstr." reaches "Kantstraße". Only types that are never a word on their own are
    /// listed, and a full spelling always resolves through <see cref="StreetTypes"/> first.
    /// </summary>
    private static readonly (string Suffix, string Type)[] FusedTypes =
    [
        ("str", "street"), ("strasse", "street"), ("straat", "street"), ("gasse", "lane"),
        ("platz", "square"), ("allee", "avenue"), ("laan", "avenue"), ("gatan", "street"),
        ("vagen", "road"), ("veien", "road"), ("way", "way")
    ];

    /// <summary>
    /// Grades a provider address against the typed one. The house number and the street name have to agree; a
    /// result that carries no house number locates the street but not the building, which is reported apart.
    /// </summary>
    internal static AddressMatch Compare(string? candidate, string requested)
    {
        if (string.IsNullOrWhiteSpace(candidate) || string.IsNullOrWhiteSpace(requested))
        {
            return AddressMatch.None;
        }

        var found = Split(candidate);
        var typed = Split(requested);
        if (!SameTokens(found.Names, typed.Names) || !SameStreetType(found.Types, typed.Types))
        {
            return AddressMatch.None;
        }

        if (found.Numbers.Length == 0 || typed.Numbers.Length == 0)
        {
            return found.Numbers.Length == typed.Numbers.Length ? AddressMatch.Exact : AddressMatch.Street;
        }

        return SameTokens(found.Numbers, typed.Numbers) ? AddressMatch.Exact : AddressMatch.None;
    }

    /// <summary>
    /// True when both values list the same words. Used for the settlement, where an approximation would move the
    /// pin into a neighbouring town.
    /// </summary>
    internal static bool SameWords(string? candidate, string requested) =>
        !string.IsNullOrWhiteSpace(candidate) && !string.IsNullOrWhiteSpace(requested) &&
        SameTokens(Words(candidate), Words(requested));

    private static bool SameStreetType(string[] found, string[] typed) =>
        found.Length == 0 || typed.Length == 0 || found.Intersect(typed, StringComparer.Ordinal).Any();

    private static bool SameTokens(string[] found, string[] typed) =>
        found.Length == typed.Length &&
        found.Order(StringComparer.Ordinal).SequenceEqual(
            typed.Order(StringComparer.Ordinal), StringComparer.Ordinal);

    private static (string[] Names, string[] Numbers, string[] Types) Split(string value)
    {
        var names = new List<string>();
        var numbers = new List<string>();
        var types = new List<string>();
        foreach (var token in Words(value))
        {
            if (char.IsAsciiDigit(token[0]))
            {
                numbers.Add(token);
            }
            else if (StreetTypes.TryGetValue(token, out var type))
            {
                types.Add(type);
            }
            else if (Fuse(token) is (string name, string fused))
            {
                names.Add(name);
                types.Add(fused);
            }
            else
            {
                names.Add(token);
            }
        }

        return (names.ToArray(), numbers.ToArray(), types.ToArray());
    }

    private static (string Name, string Type)? Fuse(string token)
    {
        foreach (var (suffix, type) in FusedTypes)
        {
            if (token.Length > suffix.Length + 1 && token.EndsWith(suffix, StringComparison.Ordinal))
            {
                return (token[..^suffix.Length], type);
            }
        }

        return null;
    }

    private static string[] Words(string value) =>
        [.. TokenPattern.Matches(value).Select(match => Normalize(match.Value)).Where(token => token.Length > 0)];

    /// <summary>
    /// Lowercases a token and drops the diacritics and spelling variants that separate the word a user typed
    /// from the one OpenStreetMap stored.
    /// </summary>
    private static string Normalize(string token)
    {
        var decomposed = token.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var buffer = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                buffer.Append(character);
            }
        }

        var normalized = buffer.ToString().Normalize(NormalizationForm.FormC);
        foreach (var (from, to) in Folds)
        {
            normalized = normalized.Replace(from, to);
        }

        return normalized;
    }
}
