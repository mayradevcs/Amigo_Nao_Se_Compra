using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using AmigoNcompra.Tests.Infrastructure;
using AmigoNcompra_api.utils;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.Tokens;

namespace AmigoNcompra.Tests.Unit.Utils;

[TestFixture]
[NonParallelizable]
public sealed class TokenServiceTests
{
    private const string TestKey = "UnitTestJwtSecretKey_MustBeAtLeast32BytesLong!";

    [Test]
    public void GenerateToken_ValidInputAndDefaultExpiration_ProducesValidJwtWith15MinuteExpiration()
    {
        using var _ = new EnvironmentScope(
            ("JWT_KEY", TestKey),
            ("JWT_EXPIRES_MINUTES", null));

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
            Assert.That(jwt.ValidTo, Is.InRange(before.AddMinutes(15).AddSeconds(-5), after.AddMinutes(15).AddSeconds(5)));
        });
    }

    [Test]
    public void GenerateToken_CustomExpirationMinutes_AppliesConfiguredExpiration()
    {
        using var _ = new EnvironmentScope(
            ("JWT_KEY", TestKey),
            ("JWT_EXPIRES_MINUTES", "30"));

        var service = new TokenService();
        var before = DateTime.UtcNow;

        var token = service.GenerateToken("user@amigo.org", "Editor");

        var after = DateTime.UtcNow;
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);

        Assert.That(jwt.ValidTo, Is.InRange(before.AddMinutes(30).AddSeconds(-5), after.AddMinutes(30).AddSeconds(5)));
    }

    [Test]
    public void GenerateToken_MissingJwtKey_ThrowsArgumentNullException()
    {
        using var _ = new EnvironmentScope(("JWT_KEY", null));

        var service = new TokenService();

        Assert.Throws<ArgumentNullException>(() => service.GenerateToken("admin@amigo.org", "Admin"));
    }

    [Test]
    public void GenerateToken_NonIntegerExpiresMinutes_ThrowsFormatException()
    {
        using var _ = new EnvironmentScope(
            ("JWT_KEY", TestKey),
            ("JWT_EXPIRES_MINUTES", "abc"));

        var service = new TokenService();

        Assert.Throws<FormatException>(() => service.GenerateToken("admin@amigo.org", "Admin"));
    }

    [TestCase("0")]
    [TestCase("-5")]
    public void GenerateToken_NonPositiveExpiresMinutes_ThrowsArgumentOutOfRangeException(string invalidMinutes)
    {
        using var _ = new EnvironmentScope(
            ("JWT_KEY", TestKey),
            ("JWT_EXPIRES_MINUTES", invalidMinutes));

        var service = new TokenService();

        Assert.Throws<ArgumentOutOfRangeException>(() => service.GenerateToken("admin@amigo.org", "Admin"));
    }

    [Test]
    public void GenerateRefreshToken_ProducesUnique256BitBase64UrlTokens()
    {
        var service = new TokenService();

        var token1 = service.GenerateRefreshToken();
        var token2 = service.GenerateRefreshToken();

        var bytes1 = WebEncoders.Base64UrlDecode(token1);
        var bytes2 = WebEncoders.Base64UrlDecode(token2);

        Assert.Multiple(() =>
        {
            Assert.That(bytes1, Has.Length.EqualTo(32));
            Assert.That(bytes2, Has.Length.EqualTo(32));
            Assert.That(token1, Is.Not.EqualTo(token2));
        });
    }

    [Test]
    public void HashRefreshToken_ValidInput_ProducesDeterministicLowercaseSha256Hex()
    {
        var service = new TokenService();

        var hash1 = service.HashRefreshToken("sample-refresh-token");
        var hash2 = service.HashRefreshToken("sample-refresh-token");
        var hashOther = service.HashRefreshToken("different-refresh-token");

        Assert.Multiple(() =>
        {
            Assert.That(hash1, Has.Length.EqualTo(64));
            Assert.That(hash1, Is.EqualTo(hash2));
            Assert.That(hash1, Is.Not.EqualTo(hashOther));
            Assert.That(hash1, Does.Match("^[0-9a-f]{64}$"));
        });
    }

    [TestCase("")]
    [TestCase("   ")]
    public void HashRefreshToken_EmptyOrWhitespace_ThrowsArgumentException(string rawToken)
    {
        var service = new TokenService();

        Assert.Throws<ArgumentException>(() => service.HashRefreshToken(rawToken));
    }
}
