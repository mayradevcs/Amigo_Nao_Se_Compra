using System.Net;
using System.Net.Http.Json;
using AmigoNcompra.Tests.Infrastructure;
using AmigoNcompra_api.Extensions;

namespace AmigoNcompra.Tests.Integration;

[TestFixture]
[NonParallelizable]
public sealed class RateLimitingTests
{
    private AmigoApiFactory _factory = null!;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        _factory = new AmigoApiFactory();
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _factory.Dispose();
    }

    [SetUp]
    public async Task SetUp()
    {
        await _factory.ResetStateAsync();
    }

    [Test]
    public async Task StrictPolicy_ExceedingPermitAndQueueLimits_Returns429TooManyRequests()
    {
        const string sharedIp = "198.51.100.42";
        using var client = _factory.CreateClientWithIp(sharedIp);
        var badLogin = new LoginRequest("invalid", "invalid");

        // Exhaust the 5 permits in the 1-minute sliding window.
        for (var i = 0; i < 5; i++)
        {
            var res = await client.PostAsJsonAsync("/api/auth/login", badLogin);
            Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        }

        // Launch 6 concurrent requests: 5 enter the queue (QueueLimit = 5), 6th is rejected immediately with 429.
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var pending = Enumerable.Range(0, 6)
            .Select(_ => client.PostAsJsonAsync("/api/auth/login", badLogin, cts.Token))
            .ToList();

        var firstCompleted = await Task.WhenAny(pending);
        var firstResponse = await firstCompleted;

        await cts.CancelAsync();
        try
        {
            await Task.WhenAll(pending);
        }
        catch (OperationCanceledException)
        {
            // Expected for queued requests cancelled once 429 was observed.
        }

        Assert.That(firstResponse.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
    }
}
