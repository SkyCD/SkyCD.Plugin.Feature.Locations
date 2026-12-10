namespace SkyCD.Plugin.Feature.Locations.Exceptions;

public sealed class LocationApiCoordinatesException()
    : LocationApiException("The location must have a valid latitude and longitude.");
