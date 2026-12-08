using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BruTile;
using BruTile.Predefined;
using BruTile.Web;
using SkyCD.SDK.Capabilities.Networking;

namespace SkyCD.Plugin.Feature.Locations.Sources;

internal sealed class LocationTileSource(IHttpClient httpClient, CancellationToken lifetime = default,
    string? cacheDirectory = null)
    : HttpTileSource(new GlobalSphericalMercator(), "https://tile.openstreetmap.org/{z}/{x}/{y}.png")
{
    private readonly string tileCache = cacheDirectory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkyCD", "location-map");

    public override async Task<byte[]?> GetTileAsync(HttpClient client, TileInfo tile, CancellationToken? cancellationToken = null)
    {
        var requestToken = cancellationToken.GetValueOrDefault();
        using var linked = requestToken.CanBeCanceled && lifetime.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(requestToken, lifetime)
            : null;
        var token = linked?.Token ?? (requestToken.CanBeCanceled ? requestToken : lifetime);
        token.ThrowIfCancellationRequested();

        var file = Path.Combine(tileCache, FormattableString.Invariant($"{tile.Index.Level}-{tile.Index.Col}-{tile.Index.Row}.png"));
        try
        {
            if (File.GetLastWriteTimeUtc(file) > DateTime.UtcNow)
            {
                return await File.ReadAllBytesAsync(file, token);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Recover from an unreadable cache entry by downloading the tile.
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, GetUrl(tile));
        request.Headers.UserAgent.ParseAdd("SkyCD/3 (+https://github.com/SkyCD/SkyCD)");
        using var response = await httpClient.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        var data = await response.Content.ReadAsByteArrayAsync(token);
        var now = DateTimeOffset.UtcNow;
        var cacheControl = response.Headers.CacheControl;
        var expiry = cacheControl?.MaxAge is { } maxAge
            ? now + maxAge - (response.Headers.Age ?? TimeSpan.Zero)
            : response.Content.Headers.Expires ?? now.AddDays(7);
        if (cacheControl?.NoStore != true && cacheControl?.NoCache != true && expiry > now)
        {
            TryCache(file, data, expiry.UtcDateTime);
        }

        return data;
    }

    private void TryCache(string file, byte[] data, DateTime expiry)
    {
        var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(tileCache);
            try
            {
                File.WriteAllBytes(temporary, data);
                File.SetLastWriteTimeUtc(temporary, expiry);
                File.Move(temporary, file, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The preview can still use the downloaded tile.
        }
    }
}
