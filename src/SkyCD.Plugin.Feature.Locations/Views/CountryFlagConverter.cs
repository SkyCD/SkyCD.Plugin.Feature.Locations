using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Flags.Icons;

namespace SkyCD.Plugin.Feature.Locations.Views;

/// <summary>
/// Maps an ISO 3166-1 alpha-2 country code to the matching Twemoji artwork of the country picker.
/// Codes without artwork resolve to <see cref="TwemojiFlag.None"/>, which paints nothing so the row
/// keeps its name and alignment.
/// </summary>
public sealed class CountryFlagConverter : IValueConverter
{
    public static TwemojiFlag Resolve(string? countryCode)
    {
        if (countryCode is not { Length: 2 } code ||
            !char.IsAsciiLetter(code[0]) || !char.IsAsciiLetter(code[1]))
        {
            return TwemojiFlag.None;
        }

        return Enum.TryParse<TwemojiFlag>(code, ignoreCase: true, out var flag) ? flag : TwemojiFlag.None;
    }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Resolve(value as string);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
