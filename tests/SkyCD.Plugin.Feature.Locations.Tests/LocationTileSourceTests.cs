using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Mapsui;
using Mapsui.Layers;
using Mapsui.Rendering;
using Mapsui.Rendering.Skia;
using Mapsui.Tiling.Layers;
using SkyCD.Plugin.Feature.Locations.Sources;
using SkyCD.SDK.Capabilities.Networking;
using SkiaSharp;
using Xunit;

namespace SkyCD.Plugin.Feature.Locations.Tests;

public sealed class LocationTileSourceTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGP4z8AAAAMBAQDJ/pLvAAAAAElFTkSuQmCC");

    [Fact]
    public async Task MapsuiRendersTheFreshDiskCacheWhileOffline()
    {
        var cache = Directory.CreateTempSubdirectory();
        try
        {
            var online = new TileHttpClient((request, _) =>
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.Equal("https://tile.openstreetmap.org/0/0/0.png", request.RequestUri?.AbsoluteUri);
                Assert.Equal("SkyCD/3 (+https://github.com/SkyCD/SkyCD)", request.Headers.UserAgent.ToString());
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(Png),
                    Headers = { CacheControl = new CacheControlHeaderValue { MaxAge = TimeSpan.FromHours(1) } }
                });
            });
            using (var onlineLayer = new TileLayer(new LocationTileSource(online, cacheDirectory: cache.FullName)))
            {
                var (section, fetch) = StartWorldTileFetch(onlineLayer);
                await fetch.WaitAsync(TestTimeout);
                Assert.IsType<RasterFeature>(Assert.Single(onlineLayer.GetFeatures(section.Extent, section.Resolution)));
                Assert.Equal(1, online.RequestCount);
            }

            var offline = new TileHttpClient((_, _) => throw new HttpRequestException("Offline"));
            using var offlineLayer = new TileLayer(new LocationTileSource(offline, cacheDirectory: cache.FullName));
            var (offlineSection, offlineFetch) = StartWorldTileFetch(offlineLayer);
            await offlineFetch.WaitAsync(TestTimeout);
            var viewport = new Viewport(0, 0, offlineSection.Resolution, 0, 256, 256);
            using var renderService = new RenderService();
            using var rendered = new MapRenderer().RenderToBitmapStream(viewport, [offlineLayer], renderService);
            using var bitmap = SKBitmap.Decode(rendered.ToArray());
            Assert.Equal(SKColors.Red, bitmap.GetPixel(128, 128));
            Assert.Equal(0, offline.RequestCount);
        }
        finally
        {
            cache.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CancelingTheEditorLifetimeReleasesAnUncachedMapsuiTileFetch()
    {
        using var lifetime = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var http = new TileHttpClient(async (_, token) =>
        {
            entered.SetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                throw new InvalidOperationException("The tile request should be canceled.");
            }
            finally
            {
                released.SetResult();
            }
        });

        var cache = Directory.CreateTempSubdirectory();
        try
        {
            using var layer = new TileLayer(new LocationTileSource(http, lifetime.Token, cache.FullName));
            var (section, fetch) = StartWorldTileFetch(layer);
            await entered.Task.WaitAsync(TestTimeout);
            lifetime.Cancel();

            await released.Task.WaitAsync(TestTimeout);
            await fetch.WaitAsync(TestTimeout);
            Assert.Empty(layer.GetFeatures(section.Extent, section.Resolution));
            Assert.Empty(cache.GetFiles());
        }
        finally
        {
            cache.Delete(recursive: true);
        }
    }

    private static (MSection Section, Task Fetch) StartWorldTileFetch(TileLayer layer)
    {
        var section = new MSection(layer.Extent!, layer.Resolutions[0]);
        layer.ViewportChanged(new FetchInfo(section));
        return (section, Assert.Single(layer.GetFetchJobs(0, 1)).FetchFunc());
    }

    private sealed class TileHttpClient(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : IHttpClient
    {
        public int RequestCount { get; private set; }

        public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken,
            TimeSpan minimumRequestInterval = default)
        {
            RequestCount++;
            return send(request, cancellationToken);
        }
    }
}
