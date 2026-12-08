using System;
using System.Globalization;

namespace SkyCD.Plugin.Feature.Locations.Exceptions;

/// <summary>
/// Raised when the address provider cannot carry a lookup out at all, as opposed to answering that it does not
/// know the address. The request carries a private street address, and a transport exception repeats the request
/// URL in its own text, so the cause is kept as a type name rather than an inner exception that a log entry
/// would expand back into that URL.
/// </summary>
internal sealed class LocationLookupUnavailableException : Exception
{
    private const string StatusMessage = "Address lookup was refused with status {0}.";
    private const string TransportMessage = "Address lookup could not reach the service ({0}).";
    private const string BodyMessage = "Address lookup answered with text that could not be read ({0}).";
    private const string FeaturesMessage = "Address lookup answered without a list of places.";

    private LocationLookupUnavailableException(string message) : base(message)
    {
    }

    internal static LocationLookupUnavailableException ForStatus(int statusCode) =>
        Format(StatusMessage, statusCode);

    internal static LocationLookupUnavailableException ForTransport(Exception cause) =>
        Format(TransportMessage, cause.GetType().Name);

    internal static LocationLookupUnavailableException ForBody(Exception cause) =>
        Format(BodyMessage, cause.GetType().Name);

    internal static LocationLookupUnavailableException ForMissingFeatures() => new(FeaturesMessage);

    private static LocationLookupUnavailableException Format(string message, object argument) =>
        new(string.Format(CultureInfo.InvariantCulture, message, argument));
}
