using System;

namespace SkyCD.Plugin.Feature.Locations.Exceptions;

/// <summary>Thrown when imported location metadata is malformed.</summary>
public sealed class LocationImportException : Exception
{
    /// <summary>Creates the exception with the fixed import failure message.</summary>
    public LocationImportException() : base("The imported location data is invalid.")
    {
    }
}
