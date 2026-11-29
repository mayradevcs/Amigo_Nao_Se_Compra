using System.Security.Cryptography;
using System.Text;
using AmigoNcompra_api.Data;
using AmigoNcompra_api.Models;
using AmigoNcompra_api.utils;
using Microsoft.EntityFrameworkCore;

namespace AmigoNcompra_api.Extensions;

public record LoginRequest(string Username, string Password);

public static class AuthEndpoints
{
    public const string RefreshTokenCookieName = "refresh_token";
    public const string RefreshTokenCookiePath = "/api/auth";

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var authGroup = app.MapGroup("/auth");

        authGroup.MapPost("/login", async (
            LoginRequest request,
            TokenService tokenService,
            AppDbContext db,
            HttpContext httpContext,
            IHostEnvironment env) =>
        {
            var adminUser = Environment.GetEnvironmentVariable("ADMIN_USERNAME");
            var adminPass = Environment.GetEnvironmentVariable("ADMIN_PASSWORD");

            if (string.IsNullOrEmpty(adminUser) || string.IsNullOrEmpty(adminPass))
                return Results.Problem("Variáveis de ambiente de administração não configuradas no servidor.");

            if (!ConstantTimeEquals(request.Username, adminUser) || !ConstantTimeEquals(request.Password, adminPass))
                return Results.Unauthorized();

            var now = DateTime.UtcNow;
            var accessToken = tokenService.GenerateToken(request.Username, "Admin");
            var rawRefreshToken = tokenService.GenerateRefreshToken();
            var tokenHash = tokenService.HashRefreshToken(rawRefreshToken);

            var refreshToken = new RefreshToken
            {
                Id = Guid.NewGuid(),
                TokenHash = tokenHash,
                Username = request.Username,
                Role = "Admin",
                FamilyId = Guid.NewGuid(),
                CreatedAtUtc = now,
                ExpiresAtUtc = now.Add(TokenService.RefreshTokenLifetime),
                RevokedAtUtc = null
            };

            db.RefreshTokens.Add(refreshToken);
            await db.SaveChangesAsync();

            httpContext.Response.Cookies.Append(
                RefreshTokenCookieName,
                rawRefreshToken,
                BuildRefreshCookieOptions(httpContext, env));

            return Results.Ok(new { token = accessToken });
        }).RequireRateLimiting("strict");

        authGroup.MapPost("/refresh", async (
            TokenService tokenService,
            AppDbContext db,
            HttpContext httpContext,
            IHostEnvironment env) =>
        {
            if (!httpContext.Request.Cookies.TryGetValue(RefreshTokenCookieName, out var rawToken) ||
                string.IsNullOrWhiteSpace(rawToken))
            {
                ClearRefreshCookie(httpContext, env);
                return Results.Unauthorized();
            }

            var tokenHash = tokenService.HashRefreshToken(rawToken);
            await using var transaction = await db.Database.BeginTransactionAsync();

            var existing = await db.RefreshTokens
                .SingleOrDefaultAsync(t => t.TokenHash == tokenHash);

            if (existing is null)
            {
                ClearRefreshCookie(httpContext, env);
                return Results.Unauthorized();
            }

            var now = DateTime.UtcNow;

            // Reuse detection: if a previously revoked token is presented again, revoke the entire session family.
            if (existing.RevokedAtUtc is not null)
            {
                await db.RefreshTokens
                    .Where(t => t.FamilyId == existing.FamilyId && t.RevokedAtUtc == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, now));

                await transaction.CommitAsync();
                ClearRefreshCookie(httpContext, env);
                return Results.Unauthorized();
            }

            // Absolute 8-hour session ceiling from initial login.
            if (existing.ExpiresAtUtc <= now)
            {
                existing.RevokedAtUtc = now;
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
                ClearRefreshCookie(httpContext, env);
                return Results.Unauthorized();
            }

            var newRawToken = tokenService.GenerateRefreshToken();
            var newHash = tokenService.HashRefreshToken(newRawToken);

            existing.RevokedAtUtc = now;
            existing.ReplacedByTokenHash = newHash;

            var rotatedToken = new RefreshToken
            {
                Id = Guid.NewGuid(),
                TokenHash = newHash,
                Username = existing.Username,
                Role = existing.Role,
                FamilyId = existing.FamilyId,
                CreatedAtUtc = now,
                ExpiresAtUtc = existing.ExpiresAtUtc,
                RevokedAtUtc = null
            };

            db.RefreshTokens.Add(rotatedToken);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            var newAccessToken = tokenService.GenerateToken(existing.Username, existing.Role);

            httpContext.Response.Cookies.Append(
                RefreshTokenCookieName,
                newRawToken,
                BuildRefreshCookieOptions(httpContext, env));

            return Results.Ok(new { token = newAccessToken });
        }).RequireRateLimiting("fixed");

        authGroup.MapPost("/logout", async (
            TokenService tokenService,
            AppDbContext db,
            HttpContext httpContext,
            IHostEnvironment env) =>
        {
            if (httpContext.Request.Cookies.TryGetValue(RefreshTokenCookieName, out var rawToken) &&
                !string.IsNullOrWhiteSpace(rawToken))
            {
                var tokenHash = tokenService.HashRefreshToken(rawToken);
                var now = DateTime.UtcNow;

                await db.RefreshTokens
                    .Where(t => t.TokenHash == tokenHash && t.RevokedAtUtc == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, now));
            }

            ClearRefreshCookie(httpContext, env);
            return Results.NoContent();
        }).RequireRateLimiting("fixed");
    }

    private static CookieOptions BuildRefreshCookieOptions(HttpContext httpContext, IHostEnvironment env) => new()
    {
        HttpOnly = true,
        Secure = httpContext.Request.IsHttps || !env.IsDevelopment(),
        SameSite = SameSiteMode.Strict,
        Path = RefreshTokenCookiePath,
        IsEssential = true
    };

    private static void ClearRefreshCookie(HttpContext httpContext, IHostEnvironment env) =>
        httpContext.Response.Cookies.Delete(RefreshTokenCookieName, BuildRefreshCookieOptions(httpContext, env));

    private static bool ConstantTimeEquals(string left, string right)
    {
        var leftHash = SHA256.HashData(Encoding.UTF8.GetBytes(left));
        var rightHash = SHA256.HashData(Encoding.UTF8.GetBytes(right));
        return CryptographicOperations.FixedTimeEquals(leftHash, rightHash);
    }
}
