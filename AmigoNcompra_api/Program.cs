using System.Text.Json.Serialization;
using AmigoNcompra_api.Data;
using AmigoNcompra_api.Extensions;
using AmigoNcompra_api.Models;
using AmigoNcompra_api.utils;
using CloudinaryDotNet;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;

DotNetEnv.Env.Load();

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
                       ?? (builder.Environment.IsProduction()
                            ? "Data Source=/app/data/amigonaosecompra.db"
                            : "Data Source=data/amigonaosecompra.db");

var cloudName = Environment.GetEnvironmentVariable("CLOUD_NAME");
var apiKey = Environment.GetEnvironmentVariable("API_KEY");
var apiSecret = Environment.GetEnvironmentVariable("API_SECRET");
var account = new Account(cloudName, apiKey, apiSecret);
var cloudinaryInstance = new Cloudinary(account) { Api = { Secure = true } };
builder.Services.AddSingleton(cloudinaryInstance);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(connectionString));

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

var allowedOrigins = Environment.GetEnvironmentVariable("ALLOWED_ORIGINS")
                     ?? (builder.Environment.IsProduction()
                         ? "https://amigonaosecompra.mayradev.dev"
                         : "http://localhost:5173;http://localhost:8080");

var origins = allowedOrigins.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

if (origins.Length == 0 || origins.Any(origin => origin.Contains('*')))
{
    throw new InvalidOperationException("ALLOWED_ORIGINS deve conter origens explícitas sem wildcard '*' quando credenciais são permitidas.");
}

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowReact", policy =>
        policy.WithOrigins(origins)
              .AllowAnyMethod()
              .AllowAnyHeader()
              .AllowCredentials());
});

builder.Services.RateLimitingConfig();
builder.Services.AddSingleton<TokenService>();
builder.Services.AddJwtAuthentication();
builder.Services.AddHttpClient();
builder.Services.AddMemoryCache();
builder.Services.AddOpenApi();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddOutputCache(options =>
{
    options.AddBasePolicy(b => b.Expire(TimeSpan.FromMinutes(2)));
});

var app = builder.Build();

app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("AllowReact");

using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    var logger = services.GetRequiredService<ILogger<Program>>();
    try
    {
        var context = services.GetRequiredService<AppDbContext>();
        if (context.Database.GetPendingMigrations().Any())
        {
            context.Database.Migrate();
        }
        await context.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Erro ao aplicar migrations ou configurar WAL mode no SQLite.");
    }
}

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseOutputCache();

var apiGroup = app.MapGroup("/api");
apiGroup.MapAuthEndpoints();
apiGroup.MapOngEndpoints();
apiGroup.MapPetEndpoints();

app.MapGet("/health", () => Results.Ok());

_ = Task.Run(() => SeedCitiesAsync(app.Services, app.Lifetime.ApplicationStopping));

app.Run();

static async Task SeedCitiesAsync(IServiceProvider rootServices, CancellationToken cancellationToken)
{
    using var scope = rootServices.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var httpClientFactory = scope.ServiceProvider.GetRequiredService<IHttpClientFactory>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

    try
    {
        if (await db.Cities.AnyAsync(cancellationToken)) return;

        using var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(15);

        var response = await client.GetFromJsonAsync<List<IBGECity>>(
            "https://servicodados.ibge.gov.br/api/v1/localidades/municipios",
            cancellationToken);

        if (response is { Count: > 0 })
        {
            var cities = response.Select(c => new CityReference
            {
                Id = c.id,
                Name = c.nome ?? "Desconhecido",
                NormalizedName = (c.nome ?? "CIDADE").SearchToken()
            }).ToList();

            db.Cities.AddRange(cities);
            await db.SaveChangesAsync(cancellationToken);

            logger.LogInformation("[SEED]: {Count} cidades importadas com sucesso.", cities.Count);
        }
    }
    catch (OperationCanceledException)
    {
        logger.LogWarning("[SEED]: Importação de cidades cancelada pelo desligamento da aplicação.");
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "[SEED ERROR]: Falha ao buscar cidades do IBGE.");
    }
}

public record IBGECity(int id, string nome);