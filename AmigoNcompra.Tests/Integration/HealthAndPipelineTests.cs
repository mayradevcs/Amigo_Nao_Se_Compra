using System.Net;
using System.Net.Http.Json;
using AmigoNcompra.Tests.Infrastructure;
using AmigoNcompra_api.DTOS;
using AmigoNcompra_api.Models.Enums;

namespace AmigoNcompra.Tests.Integration;

[TestFixture]
[NonParallelizable]
public sealed class HealthAndPipelineTests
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
    public async Task Health_ReturnsOk()
    {
        using var client = _factory.CreateClientWithIp();

        var response = await client.GetAsync("/health");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Cors_AllowedOrigin_ReturnsAllowOriginAndCredentialsHeaders()
    {
        using var client = _factory.CreateClientWithIp();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("Origin", AmigoApiFactory.TestAllowedOrigin);

        var response = await client.SendAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var origins), Is.True);
            Assert.That(origins, Does.Contain(AmigoApiFactory.TestAllowedOrigin));
            Assert.That(response.Headers.TryGetValues("Access-Control-Allow-Credentials", out var creds), Is.True);
            Assert.That(creds, Does.Contain("true"));
        });
    }

    [Test]
    public async Task Cors_DisallowedOrigin_OmitsAllowOriginHeader()
    {
        using var client = _factory.CreateClientWithIp();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("Origin", "https://untrusted.example.com");

        var response = await client.SendAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.Headers.Contains("Access-Control-Allow-Origin"), Is.False);
        });
    }

    [Test]
    public async Task JsonOptions_SerializesEnumFlagsAsStrings()
    {
        using var adminClient = _factory.CreateAdminClient();
        var payload = new OngRequest(
            "ONG Pipeline",
            "São Paulo",
            null,
            "contato@pipeline.org",
            ActivityType.Adocao | ActivityType.Resgate,
            "Sobre a ONG",
            "");

        var response = await adminClient.PostAsJsonAsync("/api/ongs/add", payload);
        var rawJson = await response.Content.ReadAsStringAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(rawJson, Does.Contain("Adocao, Resgate"));
        });
    }
}
