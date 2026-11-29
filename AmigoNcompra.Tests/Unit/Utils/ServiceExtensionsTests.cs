using System.Text;
using AmigoNcompra.Tests.Infrastructure;
using AmigoNcompra_api.utils;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace AmigoNcompra.Tests.Unit.Utils;

[TestFixture]
[NonParallelizable]
public sealed class ServiceExtensionsTests
{
    private const string TestKey = "UnitTestJwtSecretKey_MustBeAtLeast32BytesLong!";

    [TestCase(null)]
    [TestCase("")]
    public void AddJwtAuthentication_MissingOrEmptyKey_ThrowsException(string? jwtKey)
    {
        using var _ = new EnvironmentScope(("JWT_KEY", jwtKey));
        var services = new ServiceCollection();

        var ex = Assert.Throws<Exception>(() => services.AddJwtAuthentication());

        Assert.That(ex?.Message, Is.EqualTo("JWT_SECRET_KEY missing!"));
    }

    [Test]
    public async Task AddJwtAuthentication_ValidKey_ConfiguresJwtBearerAndAdminOnlyPolicy()
    {
        using var _ = new EnvironmentScope(("JWT_KEY", TestKey));
        var services = new ServiceCollection();
        services.AddLogging();

        services.AddJwtAuthentication();

        await using var provider = services.BuildServiceProvider();
        var schemeProvider = provider.GetRequiredService<IAuthenticationSchemeProvider>();
        var defaultAuthScheme = await schemeProvider.GetDefaultAuthenticateSchemeAsync();
        var defaultChallengeScheme = await schemeProvider.GetDefaultChallengeSchemeAsync();

        var jwtOptions = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        var policyProvider = provider.GetRequiredService<IAuthorizationPolicyProvider>();
        var adminPolicy = await policyProvider.GetPolicyAsync("AdminOnly");

        Assert.Multiple(() =>
        {
            Assert.That(defaultAuthScheme?.Name, Is.EqualTo(JwtBearerDefaults.AuthenticationScheme));
            Assert.That(defaultChallengeScheme?.Name, Is.EqualTo(JwtBearerDefaults.AuthenticationScheme));
            Assert.That(jwtOptions.RequireHttpsMetadata, Is.False);
            Assert.That(jwtOptions.SaveToken, Is.True);
            Assert.That(jwtOptions.TokenValidationParameters.ValidateIssuerSigningKey, Is.True);
            Assert.That(jwtOptions.TokenValidationParameters.ValidateIssuer, Is.False);
            Assert.That(jwtOptions.TokenValidationParameters.ValidateAudience, Is.False);
            Assert.That(jwtOptions.TokenValidationParameters.ClockSkew, Is.EqualTo(TimeSpan.Zero));
            Assert.That(jwtOptions.TokenValidationParameters.IssuerSigningKey, Is.InstanceOf<SymmetricSecurityKey>());

            var signingKey = (SymmetricSecurityKey)jwtOptions.TokenValidationParameters.IssuerSigningKey;
            Assert.That(signingKey.Key, Is.EqualTo(Encoding.ASCII.GetBytes(TestKey)));

            Assert.That(adminPolicy, Is.Not.Null);
            var roleRequirement = adminPolicy!.Requirements.OfType<RolesAuthorizationRequirement>().SingleOrDefault();
            Assert.That(roleRequirement, Is.Not.Null);
            Assert.That(roleRequirement!.AllowedRoles, Does.Contain("Admin"));
        });
    }

    [Test]
    public void RateLimitingConfig_ConfiguresGlobalLimiterAnd429StatusCode()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        services.RateLimitingConfig();

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<RateLimiterOptions>>().Value;

        Assert.Multiple(() =>
        {
            Assert.That(options.RejectionStatusCode, Is.EqualTo(StatusCodes.Status429TooManyRequests));
            Assert.That(options.GlobalLimiter, Is.Not.Null);
        });
    }
}
