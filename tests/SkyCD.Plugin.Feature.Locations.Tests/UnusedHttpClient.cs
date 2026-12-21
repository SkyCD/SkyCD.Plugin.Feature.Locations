using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Networking;

namespace SkyCD.Plugin.Feature.Locations.Tests;

internal sealed class UnusedHttpClient : IHttpClientService
{
    public static UnusedHttpClient Instance { get; } = new();

    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken,
        TimeSpan minimumRequestInterval = default) =>
        throw new NotSupportedException("This test does not perform address lookups.");
}
