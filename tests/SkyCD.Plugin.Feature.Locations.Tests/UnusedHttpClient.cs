using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Networking;

namespace SkyCD.Plugin.Feature.Locations.Tests;

internal sealed class UnusedHttpClient : IHttpClient
{
    public static UnusedHttpClient Instance { get; } = new();

    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken,
        TimeSpan minimumRequestInterval = default) =>
        throw new NotSupportedException("This test does not perform address lookups.");
}
