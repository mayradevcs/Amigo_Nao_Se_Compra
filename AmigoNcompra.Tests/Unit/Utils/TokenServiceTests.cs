using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using AmigoNcompra.Tests.Infrastructure;
using AmigoNcompra_api.utils;
using Microsoft.IdentityModel.Tokens;

namespace AmigoNcompra.Tests.Unit.Utils;

[TestFixture]
[NonParallelizable]
public sealed class TokenServiceTests
{
    private const string TestKey = "UnitTestJwtSecretKey_MustBeAtLeast32BytesLong!";

    [Test]
    public void GenerateToken_ValidInputAndDefaultExpiration_ProducesValidJwtWithExpectedClaims()
    {
        using var _ = new EnvironmentScope(
            ("JWT_KEY", TestKey),
            ("JWT_EXPIRES_HOURS", null));

        var service = new TokenService();
        var before = DateTime.UtcNow;

        var token = service.GenerateToken("admin@amigo.org", "Admin");

        var after = DateTime.UtcNow;
        var handler = new JwtSecurityTokenHandler();
        var validationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.ASCII.GetBytes(TestKey)),
            ValidateIssuer = false,
            ValidateAudience = false,
            ClockSkew = TimeSpan.Zero
        };

        var principal = handler.ValidateToken(token, validationParameters, out var validatedToken);
        var jwt = (JwtSecurityToken)validatedToken;

        Assert.Multiple(() =>
        {
            Assert.That(token.Split('.'), Has.Length.EqualTo(3));
            Assert.That(principal.FindFirst(ClaimTypes.Name)?.Value, Is.EqualTo("admin@amigo.org"));
            Assert.That(principal.FindFirst(ClaimTypes.Role)?.Value, Is.EqualTo("Admin"));
            Assert.That(jwt.ValidTo, Is.InRange(before.AddHours(2).AddMinutes(-1), after.AddHours(2).AddMinutes(1)));
        });
    }

    [Test]
    public void GenerateToken_CustomExpirationHours_AppliesConfiguredExpiration()
    {
        using var _ = new EnvironmentScope(
            ("JWT_KEY", TestKey),
            ("JWT_EXPIRES_HOURS", "5"));

        var service = new TokenService();
        var before = DateTime.UtcNow;

        var token = service.GenerateToken("user@amigo.org", "Editor");

        var after = DateTime.UtcNow;
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);

        Assert.That(jwt.ValidTo, Is.InRange(before.AddHours(5).AddMinutes(-1), after.AddHours(5).AddMinutes(1)));
    }

    [Test]
    public void GenerateToken_MissingJwtKey_ThrowsArgumentNullException()
    {
        using var _ = new EnvironmentScope(("JWT_KEY", null));

        var service = new TokenService();

        Assert.Throws<ArgumentNullException>(() => service.GenerateToken("admin@amigo.org", "Admin"));
    }

    [Test]
    public void GenerateToken_NonIntegerExpiresHours_ThrowsFormatException()
    {
        using var _ = new EnvironmentScope(
            ("JWT_KEY", TestKey),
            ("JWT_EXPIRES_HOURS", "abc"));

        var service = new TokenService();

        Assert.Throws<FormatException>(() => service.GenerateToken("admin@amigo.org", "Admin"));
    }
}
