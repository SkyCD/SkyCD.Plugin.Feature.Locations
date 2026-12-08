using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Feature.Locations.Exceptions;
using SkyCD.Plugin.Feature.Locations.Models;
using SkyCD.SDK.Capabilities.Networking;
using SkyCD.UI.Configuration;

namespace SkyCD.Plugin.Feature.Locations.Sources;

/// <summary>
/// Reads candidate places from the Photon geocoder. A lookup the service could not carry out is reported as
/// <see cref="LocationLookupUnavailableException"/> so the editor can tell it apart from an address the service
/// does not have.
/// </summary>
internal static class LocationMapSource
{
    private const string Endpoint = "https://photon.komoot.io/api/";
    private const string UserAgent = "SkyCD/3 (+https://github.com/SkyCD/SkyCD)";
    private const int CandidateLimit = 8;

    internal static async Task<LocationSearchResult[]> FindAsync(IHttpClient client, string address, string city,
        string countryCode, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var query = Uri.EscapeDataString($"{address}, {city}");
        var url = $"{Endpoint}?limit={CandidateLimit}&q={query}&countrycode={Uri.EscapeDataString(countryCode)}";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(UserAgent);

        try
        {
            using var response = await client.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                throw LocationLookupUnavailableException.ForStatus((int)response.StatusCode);
            }

            await using var body = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var document = await JsonDocument.ParseAsync(body, cancellationToken: timeout.Token);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("features", out var features) ||
                features.ValueKind != JsonValueKind.Array)
            {
                throw LocationLookupUnavailableException.ForMissingFeatures();
            }

            var results = new List<LocationSearchResult>();
            foreach (var feature in features.EnumerateArray())
            {
                // A feature without usable coordinates or without any street is not an address candidate.
                if (ReadResult(feature) is { } result && !results.Contains(result))
                {
                    results.Add(result);
                }
            }

            return [.. results];
        }
        catch (JsonException exception)
        {
            throw LocationLookupUnavailableException.ForBody(exception);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException ||
            exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw LocationLookupUnavailableException.ForTransport(exception);
        }
    }

    private static LocationSearchResult? ReadResult(JsonElement feature)
    {
        if (feature.ValueKind != JsonValueKind.Object ||
            !feature.TryGetProperty("geometry", out var geometry) || geometry.ValueKind != JsonValueKind.Object ||
            !geometry.TryGetProperty("coordinates", out var coordinates) ||
            coordinates.ValueKind != JsonValueKind.Array || coordinates.GetArrayLength() < 2 ||
            !TryNumber(coordinates[0], out var longitude) || !TryNumber(coordinates[1], out var latitude) ||
            !LocationGeography.HasValidCoordinates(latitude, longitude) ||
            !feature.TryGetProperty("properties", out var properties) ||
            properties.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var name = Read(properties, "name");
        var type = Read(properties, "type");
        var number = Read(properties, "housenumber");
        // Photon copies the settlement into whichever admin level OpenStreetMap tagged, so a house in a small
        // town comes back with "town" or "village" instead of "city".
        var city = Read(properties, "city", "town", "village", "municipality", "hamlet", "locality") ??
            (type is "city" or "town" or "village" or "municipality" ? name : null);
        var named = Read(properties, "street");
        // A feature that only names a place is a street candidate when the record says so; the number belongs to
        // the "street" property, so it is never appended to a place name.
        var street = named ?? (type is "street" or "house" ? name : null);
        if (street is null)
        {
            return null;
        }

        var country = Read(properties, "countrycode");
        return named is not null && number is not null
            ? new LocationSearchResult(country, city, $"{street} {number}", latitude, longitude)
            : new LocationSearchResult(country, city, street, latitude, longitude);
    }

    private static bool TryNumber(JsonElement value, out double result)
    {
        result = 0;
        return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out result);
    }

    private static string? Read(JsonElement properties, params string[] names)
    {
        foreach (var name in names)
        {
            if (properties.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
                value.GetString() is { Length: > 0 } text)
            {
                return text;
            }
        }

        return null;
    }
}
