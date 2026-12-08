namespace SkyCD.Plugin.Feature.Locations.Models;

/// <summary>
/// How well an address returned by the provider describes the address that was typed.
/// </summary>
internal enum AddressMatch
{
    /// <summary>A different street, settlement or house number.</summary>
    None = 0,

    /// <summary>The street itself, with no house number confirmed by the provider.</summary>
    Street = 1,

    /// <summary>The same house number on the same street.</summary>
    Exact = 2
}
