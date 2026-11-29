using System.Net;
using System.Net.Http.Headers;
using System.Text;
using AmigoNcompra_api.Data;
using AmigoNcompra_api.Models;
using AmigoNcompra_api.utils;
using CloudinaryDotNet;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;

namespace AmigoNcompra.Tests.Infrastructure;

/// <summary>
/// Isolated <see cref="WebApplicationFactory{TEntryPoint}"/> for integration tests against <c>AmigoNcompra_api</c>.
/// </summary>
public sealed class AmigoApiFactory : WebApplicationFactory<AppDbContext>
{
    public const string TestJwtKey = "TestSuperSecretJwtKey_AmigoNaoSeCompra_2026_Min32Chars!";
    public const string TestAdminUser = "admin_test";
    public const string TestAdminPass = "pass_test_123";
    public const string TestAllowedOrigin = "http://localhost:8080";
    public const string TestWebhookUrl = "https://discord.test/api/webhooks/123/abc";

    private const string DefaultCloudinaryResponseJson =
        """{"secure_url":"https://res.cloudinary.com/test-cloud/image/upload/v1/mocked.jpg","url":"https://res.cloudinary.com/test-cloud/image/upload/v1/mocked.jpg","public_id":"mocked"}""";

    private readonly string _dbPath;
    private readonly EnvironmentScope _environmentScope;
    private readonly ClearableOutputCacheStore _outputCacheStore = new();
    private int _ipSequence;

    public FakeHttpMessageHandler CloudinaryHandler { get; } = new();
    public FakeHttpMessageHandler WebhookHandler { get; } = new();

    public AmigoApiFactory()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"amigo_test_{Guid.NewGuid():N}.db");

        _environmentScope = new EnvironmentScope(
            ("JWT_KEY", TestJwtKey),
            ("JWT_EXPIRES_MINUTES", "15"),
            ("CLOUD_NAME", "test-cloud"),
            ("API_KEY", "test-key"),
            ("API_SECRET", "test-secret"),
            ("ADMIN_USERNAME", TestAdminUser),
            ("ADMIN_PASSWORD", TestAdminPass),
            ("ALLOWED_ORIGINS", TestAllowedOrigin),
            ("WEB_HOOK_REGISTER", TestWebhookUrl));

        ResetHandlersToDefaults();
        SeedInitialDatabase();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:DefaultConnection", $"Data Source={_dbPath}");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<Cloudinary>();
            services.AddSingleton(_ =>
            {
                var account = new Account("test-cloud", "test-key", "test-secret");
                var cloudinary = new Cloudinary(account);
                cloudinary.Api.Secure = true;
                cloudinary.Api.Client = new HttpClient(CloudinaryHandler);
                return cloudinary;
            });

            services.RemoveAll<IHttpClientFactory>();
            var httpClientFactory = Substitute.For<IHttpClientFactory>();
            httpClientFactory.CreateClient(Arg.Any<string>())
                .Returns(_ => new HttpClient(WebhookHandler));
            services.AddSingleton(httpClientFactory);

            services.AddSingleton<IStartupFilter, TestClientIpStartupFilter>();

            services.RemoveAll<IOutputCacheStore>();
            services.AddSingleton<IOutputCacheStore>(_outputCacheStore);
        });
    }

    public HttpClient CreateClientWithIp(string? ip = null, bool handleCookies = true)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = handleCookies
        });
        var clientIp = ip ?? NextTestIp();
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.HeaderName, clientIp);
        return client;
    }

    public HttpClient CreateAdminClient(string? ip = null)
    {
        return CreateClientWithRole("Admin", ip);
    }

    public HttpClient CreateClientWithRole(string role, string? ip = null)
    {
        var client = CreateClientWithIp(ip);
        var tokenService = new TokenService();
        var token = tokenService.GenerateToken(TestAdminUser, role);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public async Task ExecuteDbAsync(Func<AppDbContext, Task> action)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await action(db);
    }

    public async Task<T> QueryDbAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await query(db);
    }

    public void ClearCitiesCache()
    {
        var cache = Services.GetRequiredService<IMemoryCache>();
        cache.Remove("all_cities_list");
        _outputCacheStore.Clear();
    }

    public async Task ResetStateAsync()
    {
        ResetHandlersToDefaults();
        _outputCacheStore.Clear();

        await ExecuteDbAsync(async db =>
        {
            await db.RefreshTokens.ExecuteDeleteAsync();
            await db.Ongs.ExecuteDeleteAsync();
            await db.Pets.ExecuteDeleteAsync();
            await db.Cities.ExecuteDeleteAsync();

            db.Cities.AddRange(
                new CityReference { Id = 3550308, Name = "São Paulo", NormalizedName = "SAOPAULO" },
                new CityReference { Id = 3304557, Name = "Rio de Janeiro", NormalizedName = "RIODEJANEIRO" },
                new CityReference { Id = 4106902, Name = "Curitiba", NormalizedName = "CURITIBA" }
            );
            await db.SaveChangesAsync();
        });

        ClearCitiesCache();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (!disposing)
        {
            return;
        }

        SqliteConnection.ClearAllPools();
        TryDeleteFile(_dbPath);
        TryDeleteFile($"{_dbPath}-wal");
        TryDeleteFile($"{_dbPath}-shm");

        CloudinaryHandler.Dispose();
        WebhookHandler.Dispose();
        _environmentScope.Dispose();
    }

    private void ResetHandlersToDefaults()
    {
        CloudinaryHandler.Reset((_, _, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(DefaultCloudinaryResponseJson, Encoding.UTF8, "application/json")
        }));

        WebhookHandler.Reset((_, _, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent)));
    }

    private void SeedInitialDatabase()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_dbPath}")
            .Options;

        using var db = new AppDbContext(options);
        db.Database.Migrate();

        if (!db.Cities.Any())
        {
            db.Cities.Add(new CityReference
            {
                Id = 3550308,
                Name = "São Paulo",
                NormalizedName = "SAOPAULO"
            });
            db.SaveChanges();
        }
    }

    private string NextTestIp()
    {
        var seq = Interlocked.Increment(ref _ipSequence);
        var thirdOctet = (seq / 250) % 250 + 1;
        var fourthOctet = seq % 250 + 1;
        return $"10.0.{thirdOctet}.{fourthOctet}";
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup of temp SQLite files.
        }
    }
}
