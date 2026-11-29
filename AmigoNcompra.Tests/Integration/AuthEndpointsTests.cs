using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using AmigoNcompra.Tests.Infrastructure;
using AmigoNcompra_api.Extensions;

namespace AmigoNcompra.Tests.Integration;

[TestFixture]
[NonParallelizable]
public sealed class AuthEndpointsTests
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
    public async Task Login_ValidCredentials_ReturnsJwtTokenThatAuthorizesAdminEndpoints()
    {
        using var client = _factory.CreateClientWithIp();
        var request = new LoginRequest(AmigoApiFactory.TestAdminUser, AmigoApiFactory.TestAdminPass);

        var response = await client.PostAsJsonAsync("/api/login", request);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var token = body.GetProperty("token").GetString();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(token, Is.Not.Null.And.Not.Empty);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token!);
        var nameClaim = jwt.Claims.FirstOrDefault(c => c.Type is "unique_name" or ClaimTypes.Name)?.Value;
        var roleClaim = jwt.Claims.FirstOrDefault(c => c.Type is "role" or ClaimTypes.Role)?.Value;

        Assert.Multiple(() =>
        {
            Assert.That(nameClaim, Is.EqualTo(AmigoApiFactory.TestAdminUser));
            Assert.That(roleClaim, Is.EqualTo("Admin"));
        });

        using var authedClient = _factory.CreateClientWithIp();
        authedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var petsResponse = await authedClient.GetAsync("/api/pets/");

        Assert.That(petsResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Login_InvalidPassword_ReturnsUnauthorized()
    {
        using var client = _factory.CreateClientWithIp();
        var request = new LoginRequest(AmigoApiFactory.TestAdminUser, "wrong_password");

        var response = await client.PostAsJsonAsync("/api/login", request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Login_InvalidUsername_ReturnsUnauthorized()
    {
        using var client = _factory.CreateClientWithIp();
        var request = new LoginRequest("wrong_user", AmigoApiFactory.TestAdminPass);

        var response = await client.PostAsJsonAsync("/api/login", request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [TestCase(null, AmigoApiFactory.TestAdminPass)]
    [TestCase("", AmigoApiFactory.TestAdminPass)]
    [TestCase(AmigoApiFactory.TestAdminUser, null)]
    [TestCase(AmigoApiFactory.TestAdminUser, "")]
    public async Task Login_MissingAdminEnvVariables_ReturnsInternalServerErrorProblem(string? adminUser, string? adminPass)
    {
        using var _ = new EnvironmentScope(
            ("ADMIN_USERNAME", adminUser),
            ("ADMIN_PASSWORD", adminPass));
        using var client = _factory.CreateClientWithIp();
        var request = new LoginRequest(AmigoApiFactory.TestAdminUser, AmigoApiFactory.TestAdminPass);

        var response = await client.PostAsJsonAsync("/api/login", request);
        var content = await response.Content.ReadAsStringAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
            Assert.That(content, Does.Contain("Variáveis de ambiente de administração não configuradas no servidor."));
        });
    }
}
