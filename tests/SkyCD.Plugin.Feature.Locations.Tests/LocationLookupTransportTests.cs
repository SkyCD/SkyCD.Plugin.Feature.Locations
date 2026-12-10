using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Feature.Locations.Exceptions;
using SkyCD.Plugin.Feature.Locations.Sources;
using SkyCD.SDK.Services;
using SkyCD.SDK.Capabilities.Networking;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.Feature.Locations.Tests;

/// <summary>
/// Request and result mapping of the address provider behind a mocked transport (#2427). The lookup has to tell
/// an address the service does not have apart from a lookup the service never carried out, and the private street
/// address in the request must never reach the text of a failure.
/// </summary>
public sealed class LocationLookupTransportTests
{
    private const string Street = "Geležinio Vilko g. 14";
    private const string City = "Vilnius";
    private const string Country = "LT";
    private const string Collection = """{"type":"FeatureCollection","features":[]}""";

    [Fact]
    public async Task SendsTheTypedAddressAndCountryWithAnIdentifyingUserAgent()
    {
        var (client, handler) = Stub(Collection);

        await LocationMapSource.FindAsync(client, Street, City, Country, CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        var query = Query(request.RequestUri!.Query);
        Assert.Equal("https", request.RequestUri.Scheme);
        Assert.Equal("photon.komoot.io", request.RequestUri.Host);
        Assert.Equal("/api/", request.RequestUri.AbsolutePath);
        Assert.Equal($"{Street}, {City}", query["q"]);
        Assert.Equal(Country, query["countrycode"]);
        Assert.Equal("8", query["limit"]);
        Assert.Contains("SkyCD", request.Headers.UserAgent.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadsHousesAndStreetsAndIgnoresFeaturesThatDescribeNeither()
    {
        var body = """
        {"type":"FeatureCollection","features":[
          {"geometry":{"coordinates":[25.2600448,54.684922]},"properties":
            {"countrycode":"LT","city":"Vilnius","street":"Geležinio Vilko g.","housenumber":"14","type":"house"}},
          {"geometry":{"coordinates":[25.2817067,54.6873532]},"properties":
            {"countrycode":"LT","city":"Vilnius","name":"Gedimino pr.","type":"street"}},
          {"geometry":{"coordinates":[25.5208811,54.806111]},"properties":
            {"countrycode":"LT","town":"Bezdonys","street":"Geležinkelio g.","housenumber":"14","type":"house"}},
          {"geometry":{"coordinates":[25.29,54.69]},"properties":
            {"countrycode":"LT","city":"Vilnius","name":"Cathedral"}},
          {"properties":{"countrycode":"LT","city":"Vilnius","street":"Broken g.","housenumber":"1"}},
          {"geometry":{"coordinates":[null,null]},"properties":"unreadable"},
          null,
          {"geometry":{"coordinates":[999,54.69]},"properties":
            {"countrycode":"LT","city":"Vilnius","street":"Offworld g.","housenumber":"2"}}
        ]}
        """;
        var (client, _) = Stub(body);

        var results = await LocationMapSource.FindAsync(client, Street, City, Country, CancellationToken.None);

        Assert.Equal(3, results.Length);
        Assert.Equal("Geležinio Vilko g. 14", results[0].Address);
        Assert.Equal("Vilnius", results[0].City);
        Assert.Equal("Gedimino pr.", results[1].Address);
        Assert.Equal("Bezdonys", results[2].City);
        Assert.Equal(54.684922, results[0].Latitude, 6);
        Assert.Equal(25.2600448, results[0].Longitude, 6);
    }

    [Fact]
    public async Task TreatsAnEmptyResultListAsAnAnswerRatherThanAFailure()
    {
        var (client, _) = Stub(Collection);

        Assert.Empty(await LocationMapSource.FindAsync(client, Street, City, Country, CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task ReportsARefusedRequestAsAnUnavailableLookup(HttpStatusCode status)
    {
        var (client, _) = Stub("<html><body>try later</body></html>", status);

        var exception = await Assert.ThrowsAsync<LocationLookupUnavailableException>(() =>
            LocationMapSource.FindAsync(client, Street, City, Country, CancellationToken.None));

        Assert.Contains(((int)status).ToString(), exception.Message, StringComparison.Ordinal);
        AssertSafe(exception);
    }

    [Theory]
    [InlineData("<html><body>Gateway Timeout</body></html>")]
    [InlineData("{\"message\":\"q parameter is required\"}")]
    [InlineData("[]")]
    public async Task ReportsAnUnreadableOrIncompleteBodyAsAnUnavailableLookup(string body)
    {
        var (client, _) = Stub(body);

        var exception = await Assert.ThrowsAsync<LocationLookupUnavailableException>(() =>
            LocationMapSource.FindAsync(client, Street, City, Country, CancellationToken.None));

        AssertSafe(exception);
    }

    [Fact]
    public async Task ReportsAnUnreachableServiceAsAnUnavailableLookup()
    {
        var client = new FaultClient(new HttpRequestException("no route to host"));

        var exception = await Assert.ThrowsAsync<LocationLookupUnavailableException>(() =>
            LocationMapSource.FindAsync(client, Street, City, Country, CancellationToken.None));

        Assert.Contains("HttpRequestException", exception.Message, StringComparison.Ordinal);
        AssertSafe(exception);
    }

    [Fact]
    public async Task ReportsATimeoutAsAnUnavailableLookup()
    {
        var client = new FaultClient(new TaskCanceledException(
            "The request timed out", new TimeoutException()));

        var exception = await Assert.ThrowsAsync<LocationLookupUnavailableException>(() =>
            LocationMapSource.FindAsync(client, Street, City, Country, CancellationToken.None));

        Assert.Contains("TaskCanceledException", exception.Message, StringComparison.Ordinal);
        AssertSafe(exception);
    }

    [Fact]
    public async Task LetsACancellationRequestedByTheCallerStayCancellation()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var (client, _) = Stub(Collection);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            LocationMapSource.FindAsync(client, Street, City, Country, cancelled.Token));
    }

    [Fact]
    public async Task CancelsPromptlyWhileTheInjectedClientIsWaiting()
    {
        var client = new WaitingClient();
        var plugin = new LocationsPlugin(TestHostDialogService.Instance, client, new TestLocationDatabase());
        using var cancellation = new CancellationTokenSource();
        var lookup = plugin.FindAddressAsync(Street, City, Country, cancellation.Token);

        Assert.True((await client.Started.Task.WaitAsync(TimeSpan.FromSeconds(2))).CanBeCanceled);
        Assert.False(lookup.IsCompleted);
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lookup.WaitAsync(TimeSpan.FromSeconds(2)));
    }

    /// <summary>
    /// The request URL carries a private street address and transport exceptions repeat it, so no failure may
    /// quote the address, the settlement or the endpoint back into a message or a log entry.
    /// </summary>
    private static void AssertSafe(LocationLookupUnavailableException exception)
    {
        foreach (var text in new[] { exception.Message, exception.ToString() })
        {
            Assert.DoesNotContain("Vilko", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(City, text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("photon", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("komoot", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static (IHttpClient Client, StubClient Stub) Stub(
        string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        var client = new StubClient(body, status);
        return (client, client);
    }

    private static Dictionary<string, string> Query(string query) =>
        query.TrimStart('?').Split('&').ToDictionary(
            pair => pair[..pair.IndexOf('=')],
            pair => Uri.UnescapeDataString(pair[(pair.IndexOf('=') + 1)..]));

    private sealed class StubClient(string body, HttpStatusCode status) : IHttpClient
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken,
            TimeSpan minimumRequestInterval = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class FaultClient(Exception failure) : IHttpClient
    {
        public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken,
            TimeSpan minimumRequestInterval = default) =>
            Task.FromException<HttpResponseMessage>(failure);
    }

    private sealed class WaitingClient : IHttpClient
    {
        private readonly TaskCompletionSource<HttpResponseMessage> response =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource<CancellationToken> Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken,
            TimeSpan minimumRequestInterval = default)
        {
            Started.SetResult(cancellationToken);
            return response.Task.WaitAsync(cancellationToken);
        }
    }
}
