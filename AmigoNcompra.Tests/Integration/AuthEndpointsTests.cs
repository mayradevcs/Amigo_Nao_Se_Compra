using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using AmigoNcompra.Tests.Infrastructure;
using AmigoNcompra_api.Extensions;
using AmigoNcompra_api.utils;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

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
    public async Task Login_ValidCredentials_Returns15MinJwtSetsHttpOnlySessionCookieAndPersistsHashedToken()
    {
        using var client = _factory.CreateClientWithIp(handleCookies: false);
        var request = new LoginRequest(AmigoApiFactory.TestAdminUser, AmigoApiFactory.TestAdminPass);
        var before = DateTime.UtcNow;

        var response = await client.PostAsJsonAsync("/api/auth/login", request);
        var after = DateTime.UtcNow;
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var token = body.GetProperty("token").GetString();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(token, Is.Not.Null.And.Not.Empty);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token!);
        var nameClaim = jwt.Claims.FirstOrDefault(c => c.Type is "unique_name" or ClaimTypes.Name)?.Value;
        var roleClaim = jwt.Claims.FirstOrDefault(c => c.Type is "role" or ClaimTypes.Role)?.Value;

        var setCookie = ExtractRefreshSetCookieHeader(response);
        var rawRefreshToken = ExtractCookieValue(setCookie, AuthEndpoints.RefreshTokenCookieName);

        var tokenService = new TokenService();
        var expectedHash = tokenService.HashRefreshToken(rawRefreshToken);
        var persistedToken = await _factory.QueryDbAsync(db => db.RefreshTokens.SingleAsync());

        Assert.Multiple(() =>
        {
            Assert.That(nameClaim, Is.EqualTo(AmigoApiFactory.TestAdminUser));
            Assert.That(roleClaim, Is.EqualTo("Admin"));
            Assert.That(jwt.ValidTo, Is.InRange(before.AddMinutes(15).AddSeconds(-5), after.AddMinutes(15).AddSeconds(5)));

            Assert.That(setCookie.ToLowerInvariant(), Does.Contain("httponly"));
            Assert.That(setCookie.ToLowerInvariant(), Does.Contain("samesite=strict"));
            Assert.That(setCookie.ToLowerInvariant(), Does.Contain("path=/api/auth"));
            Assert.That(setCookie.ToLowerInvariant(), Does.Not.Contain("expires="));
            Assert.That(setCookie.ToLowerInvariant(), Does.Not.Contain("max-age="));

            Assert.That(persistedToken.TokenHash, Is.EqualTo(expectedHash));
            Assert.That(persistedToken.TokenHash, Is.Not.EqualTo(rawRefreshToken));
            Assert.That(persistedToken.Username, Is.EqualTo(AmigoApiFactory.TestAdminUser));
            Assert.That(persistedToken.Role, Is.EqualTo("Admin"));
            Assert.That(persistedToken.RevokedAtUtc, Is.Null);
            Assert.That(persistedToken.ExpiresAtUtc, Is.InRange(before.AddHours(8).AddSeconds(-5), after.AddHours(8).AddSeconds(5)));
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

        var response = await client.PostAsJsonAsync("/api/auth/login", request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Login_InvalidUsername_ReturnsUnauthorized()
    {
        using var client = _factory.CreateClientWithIp();
        var request = new LoginRequest("wrong_user", AmigoApiFactory.TestAdminPass);

        var response = await client.PostAsJsonAsync("/api/auth/login", request);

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

        var response = await client.PostAsJsonAsync("/api/auth/login", request);
        var content = await response.Content.ReadAsStringAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
            Assert.That(content, Does.Contain("Variáveis de ambiente de administração não configuradas no servidor."));
        });
    }

    [Test]
    public async Task Refresh_ValidCookie_RotatesTokenPreservingFamilyAndOriginalExpirationCeiling()
    {
        using var client = _factory.CreateClientWithIp(handleCookies: false);
        var loginResponse = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(AmigoApiFactory.TestAdminUser, AmigoApiFactory.TestAdminPass));

        var initialSetCookie = ExtractRefreshSetCookieHeader(loginResponse);
        var token1Raw = ExtractCookieValue(initialSetCookie, AuthEndpoints.RefreshTokenCookieName);

        var token1EntityBefore = await _factory.QueryDbAsync(db => db.RefreshTokens.SingleAsync());

        var refreshRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        refreshRequest.Headers.Add("Cookie", $"{AuthEndpoints.RefreshTokenCookieName}={token1Raw}");
        var refreshResponse = await client.SendAsync(refreshRequest);

        Assert.That(refreshResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var body = await refreshResponse.Content.ReadFromJsonAsync<JsonElement>();
        var newJwt = body.GetProperty("token").GetString();
        var rotatedSetCookie = ExtractRefreshSetCookieHeader(refreshResponse);
        var token2Raw = ExtractCookieValue(rotatedSetCookie, AuthEndpoints.RefreshTokenCookieName);

        var tokenService = new TokenService();
        var hash1 = tokenService.HashRefreshToken(token1Raw);
        var hash2 = tokenService.HashRefreshToken(token2Raw);

        var allTokens = await _factory.QueryDbAsync(db => db.RefreshTokens.OrderBy(t => t.CreatedAtUtc).ToListAsync());
        var oldEntity = allTokens.Single(t => t.TokenHash == hash1);
        var newEntity = allTokens.Single(t => t.TokenHash == hash2);

        Assert.Multiple(() =>
        {
            Assert.That(newJwt, Is.Not.Null.And.Not.Empty);
            Assert.That(token2Raw, Is.Not.EqualTo(token1Raw));
            Assert.That(oldEntity.RevokedAtUtc, Is.Not.Null);
            Assert.That(oldEntity.ReplacedByTokenHash, Is.EqualTo(hash2));
            Assert.That(newEntity.RevokedAtUtc, Is.Null);
            Assert.That(newEntity.FamilyId, Is.EqualTo(token1EntityBefore.FamilyId));
            Assert.That(newEntity.ExpiresAtUtc, Is.EqualTo(token1EntityBefore.ExpiresAtUtc));
        });

        using var authedClient = _factory.CreateClientWithIp();
        authedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", newJwt);
        var petsResponse = await authedClient.GetAsync("/api/pets/");
        Assert.That(petsResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Refresh_ReusedRevokedToken_RevokesEntireFamilyClearsCookieAndReturnsUnauthorized()
    {
        using var client = _factory.CreateClientWithIp(handleCookies: false);
        var loginResponse = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(AmigoApiFactory.TestAdminUser, AmigoApiFactory.TestAdminPass));

        var token1Raw = ExtractCookieValue(ExtractRefreshSetCookieHeader(loginResponse), AuthEndpoints.RefreshTokenCookieName);

        // Rotate T1 -> T2
        var rotateRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        rotateRequest.Headers.Add("Cookie", $"{AuthEndpoints.RefreshTokenCookieName}={token1Raw}");
        var rotateResponse = await client.SendAsync(rotateRequest);
        Assert.That(rotateResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var token2Raw = ExtractCookieValue(ExtractRefreshSetCookieHeader(rotateResponse), AuthEndpoints.RefreshTokenCookieName);

        // Replay already-revoked T1 -> Reuse Detection must revoke T2 as well
        var replayRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        replayRequest.Headers.Add("Cookie", $"{AuthEndpoints.RefreshTokenCookieName}={token1Raw}");
        var replayResponse = await client.SendAsync(replayRequest);

        Assert.That(replayResponse.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        var clearedCookie = ExtractRefreshSetCookieHeader(replayResponse);
        Assert.That(clearedCookie.ToLowerInvariant(), Does.Contain("expires="));

        var familyTokens = await _factory.QueryDbAsync(db => db.RefreshTokens.ToListAsync());
        Assert.That(familyTokens, Has.Count.EqualTo(2));
        Assert.That(familyTokens.All(t => t.RevokedAtUtc is not null), Is.True);

        // Subsequent attempt with T2 must also fail
        var followUpRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        followUpRequest.Headers.Add("Cookie", $"{AuthEndpoints.RefreshTokenCookieName}={token2Raw}");
        var followUpResponse = await client.SendAsync(followUpRequest);
        Assert.That(followUpResponse.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Refresh_ExpiredToken_ReturnsUnauthorizedAndClearsCookie()
    {
        using var client = _factory.CreateClientWithIp(handleCookies: false);
        var loginResponse = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(AmigoApiFactory.TestAdminUser, AmigoApiFactory.TestAdminPass));
        var tokenRaw = ExtractCookieValue(ExtractRefreshSetCookieHeader(loginResponse), AuthEndpoints.RefreshTokenCookieName);

        await _factory.ExecuteDbAsync(async db =>
        {
            await db.RefreshTokens.ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAtUtc, DateTime.UtcNow.AddMinutes(-1)));
        });

        var refreshRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        refreshRequest.Headers.Add("Cookie", $"{AuthEndpoints.RefreshTokenCookieName}={tokenRaw}");
        var refreshResponse = await client.SendAsync(refreshRequest);

        Assert.That(refreshResponse.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        var clearedCookie = ExtractRefreshSetCookieHeader(refreshResponse);
        Assert.That(clearedCookie.ToLowerInvariant(), Does.Contain("expires="));
    }

    [Test]
    public async Task Refresh_MissingOrUnknownCookie_ReturnsUnauthorized()
    {
        using var client = _factory.CreateClientWithIp(handleCookies: false);

        var missingResponse = await client.PostAsync("/api/auth/refresh", null);
        Assert.That(missingResponse.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        var unknownRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        unknownRequest.Headers.Add("Cookie", $"{AuthEndpoints.RefreshTokenCookieName}=non_existent_token");
        var unknownResponse = await client.SendAsync(unknownRequest);
        Assert.That(unknownResponse.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Logout_ValidCookie_RevokesTokenClearsCookieAndBlocksSubsequentRefresh()
    {
        using var client = _factory.CreateClientWithIp(handleCookies: false);
        var loginResponse = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(AmigoApiFactory.TestAdminUser, AmigoApiFactory.TestAdminPass));
        var tokenRaw = ExtractCookieValue(ExtractRefreshSetCookieHeader(loginResponse), AuthEndpoints.RefreshTokenCookieName);

        var logoutRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        logoutRequest.Headers.Add("Cookie", $"{AuthEndpoints.RefreshTokenCookieName}={tokenRaw}");
        var logoutResponse = await client.SendAsync(logoutRequest);

        Assert.That(logoutResponse.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var clearedCookie = ExtractRefreshSetCookieHeader(logoutResponse);
        Assert.Multiple(() =>
        {
            Assert.That(clearedCookie.ToLowerInvariant(), Does.Contain("path=/api/auth"));
            Assert.That(clearedCookie.ToLowerInvariant(), Does.Contain("expires="));
        });

        var persisted = await _factory.QueryDbAsync(db => db.RefreshTokens.SingleAsync());
        Assert.That(persisted.RevokedAtUtc, Is.Not.Null);

        var refreshAfterLogout = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        refreshAfterLogout.Headers.Add("Cookie", $"{AuthEndpoints.RefreshTokenCookieName}={tokenRaw}");
        var refreshResponse = await client.SendAsync(refreshAfterLogout);
        Assert.That(refreshResponse.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Cors_ExplicitAllowedOrigin_AllowsCredentialsAndBlocksDisallowedOrigin()
    {
        using var client = _factory.CreateClientWithIp();

        var allowedRequest = new HttpRequestMessage(HttpMethod.Options, "/api/auth/refresh");
        allowedRequest.Headers.Add("Origin", AmigoApiFactory.TestAllowedOrigin);
        allowedRequest.Headers.Add("Access-Control-Request-Method", "POST");
        var allowedResponse = await client.SendAsync(allowedRequest);

        Assert.Multiple(() =>
        {
            Assert.That(allowedResponse.Headers.TryGetValues("Access-Control-Allow-Origin", out var origins), Is.True);
            Assert.That(origins, Does.Contain(AmigoApiFactory.TestAllowedOrigin));
            Assert.That(allowedResponse.Headers.TryGetValues("Access-Control-Allow-Credentials", out var creds), Is.True);
            Assert.That(creds, Does.Contain("true"));
        });

        var disallowedRequest = new HttpRequestMessage(HttpMethod.Options, "/api/auth/refresh");
        disallowedRequest.Headers.Add("Origin", "https://evil.example.com");
        disallowedRequest.Headers.Add("Access-Control-Request-Method", "POST");
        var disallowedResponse = await client.SendAsync(disallowedRequest);

        Assert.That(disallowedResponse.Headers.Contains("Access-Control-Allow-Origin"), Is.False);
    }

    [Test]
    public void Cors_WildcardOriginWithCredentials_ThrowsInvalidOperationExceptionOnStartup()
    {
        using var _ = new EnvironmentScope(("ALLOWED_ORIGINS", "*"));
        using var wildcardFactory = _factory.WithWebHostBuilder(builder => builder.UseEnvironment("Development"));

        Assert.Throws<InvalidOperationException>(() => wildcardFactory.CreateClient());
    }

    [Test]
    public async Task Login_HttpsRequest_SetsSecureAttributeOnRefreshCookie()
    {
        using var httpsClient = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false
        });
        httpsClient.DefaultRequestHeaders.Add(TestClientIpStartupFilter.HeaderName, "10.99.99.1");

        var response = await httpsClient.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(AmigoApiFactory.TestAdminUser, AmigoApiFactory.TestAdminPass));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var setCookie = ExtractRefreshSetCookieHeader(response).ToLowerInvariant();

        Assert.Multiple(() =>
        {
            Assert.That(setCookie, Does.Contain("secure"));
            Assert.That(setCookie, Does.Contain("httponly"));
            Assert.That(setCookie, Does.Contain("samesite=strict"));
            Assert.That(setCookie, Does.Contain("path=/api/auth"));
        });
    }

    private static string ExtractRefreshSetCookieHeader(HttpResponseMessage response)
    {
        Assert.That(response.Headers.TryGetValues("Set-Cookie", out var setCookies), Is.True, "Cabeçalho Set-Cookie ausente.");
        var header = setCookies!.SingleOrDefault(c => c.StartsWith($"{AuthEndpoints.RefreshTokenCookieName}=", StringComparison.Ordinal));
        Assert.That(header, Is.Not.Null, $"Cookie '{AuthEndpoints.RefreshTokenCookieName}' não encontrado em Set-Cookie.");
        return header!;
    }

    private static string ExtractCookieValue(string setCookieHeader, string cookieName)
    {
        var prefix = $"{cookieName}=";
        var start = setCookieHeader.IndexOf(prefix, StringComparison.Ordinal) + prefix.Length;
        var end = setCookieHeader.IndexOf(';', start);
        return end >= 0 ? setCookieHeader[start..end] : setCookieHeader[start..];
    }
}
