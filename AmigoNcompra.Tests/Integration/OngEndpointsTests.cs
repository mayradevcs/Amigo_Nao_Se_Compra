using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AmigoNcompra.Tests.Infrastructure;
using AmigoNcompra_api.DTOS;
using AmigoNcompra_api.Models;
using AmigoNcompra_api.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace AmigoNcompra.Tests.Integration;

[TestFixture]
[NonParallelizable]
public sealed class OngEndpointsTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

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

    [TestCase("")]
    [TestCase("   ")]
    public async Task Search_EmptyOrWhitespaceCity_ReturnsBadRequest(string city)
    {
        using var client = _factory.CreateClientWithIp();

        var response = await client.GetAsync($"/api/ongs/search?city={Uri.EscapeDataString(city)}");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(body, Does.Contain("CITY_NAME_REQUIRED"));
        });
    }

    [Test]
    public async Task Search_MissingCityQueryParam_ReturnsBadRequest()
    {
        using var client = _factory.CreateClientWithIp();

        var response = await client.GetAsync("/api/ongs/search");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(body, Does.Contain("CITY_NAME_REQUIRED"));
        });
    }

    [Test]
    public async Task Search_InvalidCityNotInReferenceTable_ReturnsCityInvalid()
    {
        using var client = _factory.CreateClientWithIp();

        var response = await client.GetAsync("/api/ongs/search?city=CidadeInexistente");
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(json.GetProperty("code").GetString(), Is.EqualTo("CITY_INVALID"));
        });
    }

    [Test]
    public async Task Search_ValidCityWithOngs_NormalizesQueryAndReturnsMatches()
    {
        await SeedOngsAsync(
            CreateOng("ONG Patinhas SP", "São Paulo", "sp1@ong.org"),
            CreateOng("ONG Cão Feliz SP", "São Paulo", "sp2@ong.org"),
            CreateOng("ONG Rio", "Rio de Janeiro", "rj1@ong.org"));

        using var client = _factory.CreateClientWithIp();

        var response = await client.GetAsync("/api/ongs/search?city=sao%20%20%20paulo");
        var result = await response.Content.ReadFromJsonAsync<SearchResponse>(JsonOptions);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(result, Is.Not.Null);
            Assert.That(result!.Data, Has.Count.EqualTo(2));
            Assert.That(result.Data.Select(o => o.Name), Is.EquivalentTo(["ONG Patinhas SP", "ONG Cão Feliz SP"]));
            Assert.That(result.Suggestions, Is.Null);
            Assert.That(result.Code, Is.Null);
        });
    }

    [Test]
    public async Task Search_ValidCityWithZeroOngs_ReturnsUpToFourSuggestionsAndOngNotFoundCode()
    {
        await SeedOngsAsync(
            CreateOng("ONG 1", "São Paulo", "1@ong.org"),
            CreateOng("ONG 2", "São Paulo", "2@ong.org"),
            CreateOng("ONG 3", "São Paulo", "3@ong.org"),
            CreateOng("ONG 4", "Rio de Janeiro", "4@ong.org"),
            CreateOng("ONG 5", "Rio de Janeiro", "5@ong.org"),
            CreateOng("ONG 6", "Rio de Janeiro", "6@ong.org"));

        using var client = _factory.CreateClientWithIp();

        var response = await client.GetAsync("/api/ongs/search?city=Curitiba");
        var result = await response.Content.ReadFromJsonAsync<SearchResponse>(JsonOptions);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(result, Is.Not.Null);
            Assert.That(result!.Data, Is.Empty);
            Assert.That(result.Code, Is.EqualTo("ONG_NOT_FOUND"));
            Assert.That(result.Suggestions, Is.Not.Null);
            Assert.That(result.Suggestions!, Has.Count.EqualTo(4));
        });
    }

    [Test]
    public async Task GetOngPages_UnauthorizedOrNonAdmin_IsRejected()
    {
        using var anonClient = _factory.CreateClientWithIp();
        using var userClient = _factory.CreateClientWithRole("User");

        var anonResponse = await anonClient.GetAsync("/api/ongs/");
        var userResponse = await userClient.GetAsync("/api/ongs/");

        Assert.Multiple(() =>
        {
            Assert.That(anonResponse.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(userResponse.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    [Test]
    public async Task GetOngPages_EmptyDatabase_ReturnsEmptyPaginationMetadata()
    {
        using var adminClient = _factory.CreateAdminClient();

        var response = await adminClient.GetAsync("/api/ongs/");
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var pagination = json.GetProperty("pagination");

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(json.GetProperty("data").GetArrayLength(), Is.EqualTo(0));
            Assert.That(pagination.GetProperty("currentPage").GetInt32(), Is.EqualTo(1));
            Assert.That(pagination.GetProperty("pageSize").GetInt32(), Is.EqualTo(20));
            Assert.That(pagination.GetProperty("totalItems").GetInt32(), Is.EqualTo(0));
            Assert.That(pagination.GetProperty("totalPages").GetInt32(), Is.EqualTo(0));
            Assert.That(pagination.GetProperty("hasNextPage").GetBoolean(), Is.False);
            Assert.That(pagination.GetProperty("hasPreviousPage").GetBoolean(), Is.False);
        });
    }

    [Test]
    public async Task GetOngPages_MultiplePagesAndClamping_ReturnsSortedSlicesAndCorrectMetadata()
    {
        await SeedOngsAsync(
            CreateOng("Epsilon", "São Paulo", "e@ong.org"),
            CreateOng("Alpha", "São Paulo", "a@ong.org"),
            CreateOng("Delta", "São Paulo", "d@ong.org"),
            CreateOng("Beta", "São Paulo", "b@ong.org"),
            CreateOng("Gamma", "São Paulo", "g@ong.org"));

        using var adminClient = _factory.CreateAdminClient();

        var page1 = await (await adminClient.GetAsync("/api/ongs/?page=1&pageSize=2")).Content.ReadFromJsonAsync<JsonElement>();
        var page2 = await (await adminClient.GetAsync("/api/ongs/?page=2&pageSize=2")).Content.ReadFromJsonAsync<JsonElement>();
        var page3 = await (await adminClient.GetAsync("/api/ongs/?page=3&pageSize=2")).Content.ReadFromJsonAsync<JsonElement>();
        var clamped = await (await adminClient.GetAsync("/api/ongs/?page=-2&pageSize=51")).Content.ReadFromJsonAsync<JsonElement>();

        var page1Names = page1.GetProperty("data").EnumerateArray().Select(e => e.GetProperty("name").GetString()!).ToList();
        var page2Names = page2.GetProperty("data").EnumerateArray().Select(e => e.GetProperty("name").GetString()!).ToList();
        var page3Names = page3.GetProperty("data").EnumerateArray().Select(e => e.GetProperty("name").GetString()!).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(page1Names, Is.EqualTo(["Alpha", "Beta"]));
            Assert.That(page1.GetProperty("pagination").GetProperty("hasNextPage").GetBoolean(), Is.True);
            Assert.That(page1.GetProperty("pagination").GetProperty("hasPreviousPage").GetBoolean(), Is.False);

            Assert.That(page2Names, Is.EqualTo(["Delta", "Epsilon"]));
            Assert.That(page2.GetProperty("pagination").GetProperty("hasNextPage").GetBoolean(), Is.True);
            Assert.That(page2.GetProperty("pagination").GetProperty("hasPreviousPage").GetBoolean(), Is.True);

            Assert.That(page3Names, Is.EqualTo(["Gamma"]));
            Assert.That(page3.GetProperty("pagination").GetProperty("totalItems").GetInt32(), Is.EqualTo(5));
            Assert.That(page3.GetProperty("pagination").GetProperty("totalPages").GetInt32(), Is.EqualTo(3));
            Assert.That(page3.GetProperty("pagination").GetProperty("hasNextPage").GetBoolean(), Is.False);
            Assert.That(page3.GetProperty("pagination").GetProperty("hasPreviousPage").GetBoolean(), Is.True);

            Assert.That(clamped.GetProperty("pagination").GetProperty("currentPage").GetInt32(), Is.EqualTo(1));
            Assert.That(clamped.GetProperty("pagination").GetProperty("pageSize").GetInt32(), Is.EqualTo(20));
        });
    }

    [Test]
    public async Task AddOng_UnauthorizedOrNonAdmin_IsRejected()
    {
        var payload = new OngRequest("ONG", "São Paulo", null, "c@ong.org", ActivityType.Adocao, "Sobre", "");

        using var anonClient = _factory.CreateClientWithIp();
        using var userClient = _factory.CreateClientWithRole("User");

        var anonResponse = await anonClient.PostAsJsonAsync("/api/ongs/add", payload);
        var userResponse = await userClient.PostAsJsonAsync("/api/ongs/add", payload);

        Assert.Multiple(() =>
        {
            Assert.That(anonResponse.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(userResponse.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    [Test]
    public async Task AddOng_EmptyName_ReturnsBadRequest()
    {
        using var adminClient = _factory.CreateAdminClient();
        var payload = new OngRequest("   ", "São Paulo", null, "c@ong.org", ActivityType.Adocao, "Sobre", "");

        var response = await adminClient.PostAsJsonAsync("/api/ongs/add", payload);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(body, Does.Contain("CITY_NAME_REQUIRED"));
        });
    }

    [Test]
    public async Task AddOng_WithRemotePhoto_UploadsToCloudinaryAndPersistsOng()
    {
        using var adminClient = _factory.CreateAdminClient();
        var payload = new OngRequest(
            "ONG Nova Esperança",
            "São Paulo",
            "   ",
            "contato@novaesperanca.org",
            ActivityType.Adocao | ActivityType.Castracao,
            "Atua com adoção e castração.",
            "https://example.com/original-ong.jpg");

        var response = await adminClient.PostAsJsonAsync("/api/ongs/add", payload);
        var created = await response.Content.ReadFromJsonAsync<Ong>(JsonOptions);
        var persisted = await _factory.QueryDbAsync(db => db.Ongs.SingleAsync(o => o.Id == created!.Id));

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(response.Headers.Location?.ToString(), Is.EqualTo($"/ongs/{created!.Id}"));
            Assert.That(created.Photo, Is.EqualTo("https://res.cloudinary.com/test-cloud/image/upload/v1/mocked.jpg"));
            Assert.That(created.NormalizedCity, Is.EqualTo("SAOPAULO"));
            Assert.That(created.Website, Is.Null);
            Assert.That(persisted.Photo, Is.EqualTo("https://res.cloudinary.com/test-cloud/image/upload/v1/mocked.jpg"));
            Assert.That(_factory.CloudinaryHandler.Requests, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task AddOng_WhenCloudinaryReturnsError_FallsBackToOriginalPhotoUrl()
    {
        _factory.CloudinaryHandler.ReturnJson(
            HttpStatusCode.BadRequest,
            """{"error":{"message":"Simulated Cloudinary failure"}}""");

        using var adminClient = _factory.CreateAdminClient();
        const string originalPhoto = "https://example.com/fallback-ong.jpg";
        var payload = new OngRequest(
            "ONG Fallback",
            "Curitiba",
            "https://fallback.org",
            "contato@fallback.org",
            ActivityType.Resgate,
            "Sobre fallback",
            originalPhoto);

        var response = await adminClient.PostAsJsonAsync("/api/ongs/add", payload);
        var created = await response.Content.ReadFromJsonAsync<Ong>(JsonOptions);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(created!.Photo, Is.EqualTo(originalPhoto));
            Assert.That(_factory.CloudinaryHandler.Requests, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task AddOng_WithEmptyPhoto_SkipsCloudinaryUpload()
    {
        using var adminClient = _factory.CreateAdminClient();
        var payload = new OngRequest(
            "ONG Sem Foto",
            "Curitiba",
            null,
            "semfoto@ong.org",
            ActivityType.RecebeDoacao,
            "Sobre",
            "");

        var response = await adminClient.PostAsJsonAsync("/api/ongs/add", payload);
        var created = await response.Content.ReadFromJsonAsync<Ong>(JsonOptions);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(created!.Photo, Is.EqualTo(""));
            Assert.That(_factory.CloudinaryHandler.Requests, Is.Empty);
        });
    }

    [Test]
    public async Task AddOng_DuplicateUniqueFields_ReturnsConflict()
    {
        await SeedOngsAsync(CreateOng("ONG Duplicada", "São Paulo", "dup@ong.org", "https://dup.org"));
        using var adminClient = _factory.CreateAdminClient();

        var dupName = new OngRequest("ONG Duplicada", "Curitiba", "https://other1.org", "other1@ong.org", ActivityType.Adocao, "Sobre", "");
        var dupContact = new OngRequest("ONG Outro Nome", "Curitiba", "https://other2.org", "dup@ong.org", ActivityType.Adocao, "Sobre", "");
        var dupWebsite = new OngRequest("ONG Outro Nome 2", "Curitiba", "https://dup.org", "other2@ong.org", ActivityType.Adocao, "Sobre", "");

        var r1 = await adminClient.PostAsJsonAsync("/api/ongs/add", dupName);
        var r2 = await adminClient.PostAsJsonAsync("/api/ongs/add", dupContact);
        var r3 = await adminClient.PostAsJsonAsync("/api/ongs/add", dupWebsite);

        Assert.Multiple(() =>
        {
            Assert.That(r1.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(r2.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(r3.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        });
    }

    [Test]
    public async Task UpdateOng_FullAndPartialUpdates_UpdatesExpectedColumns()
    {
        var ong = CreateOng("ONG Original", "São Paulo", "orig@ong.org", "https://orig.org");
        await SeedOngsAsync(ong);

        using var adminClient = _factory.CreateAdminClient();

        var fullUpdate = new OngUpdateRequest(
            "ONG Atualizada",
            "Curitiba",
            "https://atualizada.org",
            "novo@ong.org",
            ActivityType.Castracao,
            "Nova descrição",
            "https://example.com/new-photo.jpg");

        var fullResponse = await adminClient.PutAsJsonAsync($"/api/ongs/update/{ong.Id}", fullUpdate);
        var fullJson = await fullResponse.Content.ReadFromJsonAsync<JsonElement>();
        var afterFull = await _factory.QueryDbAsync(db => db.Ongs.AsNoTracking().SingleAsync(o => o.Id == ong.Id));

        Assert.Multiple(() =>
        {
            Assert.That(fullResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(fullJson.GetProperty("photo").GetString(), Is.EqualTo("https://res.cloudinary.com/test-cloud/image/upload/v1/mocked.jpg"));
            Assert.That(afterFull.Name, Is.EqualTo("ONG Atualizada"));
            Assert.That(afterFull.City, Is.EqualTo("Curitiba"));
            Assert.That(afterFull.Website, Is.EqualTo("https://atualizada.org"));
            Assert.That(afterFull.Contact, Is.EqualTo("novo@ong.org"));
            Assert.That(afterFull.Activities, Is.EqualTo(ActivityType.Castracao));
            Assert.That(afterFull.About, Is.EqualTo("Nova descrição"));
            Assert.That(afterFull.Photo, Is.EqualTo("https://res.cloudinary.com/test-cloud/image/upload/v1/mocked.jpg"));
            Assert.That(_factory.CloudinaryHandler.Requests, Has.Count.EqualTo(1));
        });

        _factory.CloudinaryHandler.Reset();

        var partialUpdate = new OngUpdateRequest("ONG Parcial", null, null, null, null, "Descrição parcial", null);
        var partialResponse = await adminClient.PutAsJsonAsync($"/api/ongs/update/{ong.Id}", partialUpdate);
        var afterPartial = await _factory.QueryDbAsync(db => db.Ongs.AsNoTracking().SingleAsync(o => o.Id == ong.Id));

        Assert.Multiple(() =>
        {
            Assert.That(partialResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(afterPartial.Name, Is.EqualTo("ONG Parcial"));
            Assert.That(afterPartial.About, Is.EqualTo("Descrição parcial"));
            Assert.That(afterPartial.City, Is.EqualTo("Curitiba"));
            Assert.That(afterPartial.Contact, Is.EqualTo("novo@ong.org"));
            Assert.That(afterPartial.Photo, Is.EqualTo("https://res.cloudinary.com/test-cloud/image/upload/v1/mocked.jpg"));
            Assert.That(_factory.CloudinaryHandler.Requests, Is.Empty);
        });
    }

    [Test]
    public async Task UpdateOng_NonExistentOrUnauthorized_ReturnsExpectedStatus()
    {
        using var anonClient = _factory.CreateClientWithIp();
        using var adminClient = _factory.CreateAdminClient();
        var update = new OngUpdateRequest("Nome", null, null, null, null, null, null);

        var anonResponse = await anonClient.PutAsJsonAsync($"/api/ongs/update/{Guid.NewGuid()}", update);
        var notFoundResponse = await adminClient.PutAsJsonAsync($"/api/ongs/update/{Guid.NewGuid()}", update);
        var json = await notFoundResponse.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Multiple(() =>
        {
            Assert.That(anonResponse.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(notFoundResponse.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(json.GetProperty("code").GetString(), Is.EqualTo("ONG_NOT_FOUND"));
        });
    }

    [Test]
    public async Task DeleteOng_ExistingNotFoundAndUnauthorized_ReturnsExpectedStatus()
    {
        var ong = CreateOng("ONG Deletar", "São Paulo", "del@ong.org");
        await SeedOngsAsync(ong);

        using var anonClient = _factory.CreateClientWithIp();
        using var adminClient = _factory.CreateAdminClient();

        var anonResponse = await anonClient.DeleteAsync($"/api/ongs/delete/{ong.Id}");
        var deleteResponse = await adminClient.DeleteAsync($"/api/ongs/delete/{ong.Id}");
        var notFoundResponse = await adminClient.DeleteAsync($"/api/ongs/delete/{ong.Id}");
        var existsInDb = await _factory.QueryDbAsync(db => db.Ongs.AnyAsync(o => o.Id == ong.Id));

        Assert.Multiple(() =>
        {
            Assert.That(anonResponse.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(deleteResponse.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(notFoundResponse.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(existsInDb, Is.False);
        });
    }

    [Test]
    public async Task RegisterOng_MissingWebhookEnvVar_ReturnsProblem()
    {
        using var _ = new EnvironmentScope(("WEB_HOOK_REGISTER", null));
        using var client = _factory.CreateClientWithIp();
        var request = new OngRegisterRequest("ONG Teste", "São Paulo/SP", "@ongteste", null, "Adoção");

        var response = await client.PostAsJsonAsync("/api/ongs/register", request);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
            Assert.That(body, Does.Contain("WEBHOOK_NOT_FOUND"));
            Assert.That(_factory.WebhookHandler.Requests, Is.Empty);
        });
    }

    [Test]
    public async Task RegisterOng_ValidRequest_SendsDiscordEmbedAndReturnsOk()
    {
        using var client = _factory.CreateClientWithIp();
        var request = new OngRegisterRequest(
            "ONG Protetora",
            "Curitiba/PR",
            "https://instagram.com/protetora",
            null,
            "Resgate e Adoção");

        var response = await client.PostAsJsonAsync("/api/ongs/register", request);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var captured = _factory.WebhookHandler.Requests.Single();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(json.GetProperty("message").GetString(), Is.EqualTo("SUCCESS_REGISTER_SEND"));
            Assert.That(captured.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(captured.RequestUri?.ToString(), Is.EqualTo(AmigoApiFactory.TestWebhookUrl));
            Assert.That(captured.Body, Does.Contain("ONG Protetora"));
            Assert.That(captured.Body, Does.Contain("Curitiba/PR"));
            Assert.That(captured.Body, Does.Contain("N/A"));
            Assert.That(captured.Body, Does.Contain("Resgate e Ado\\u00E7\\u00E3o").Or.Contain("Resgate e Adoção"));
        });
    }

    [Test]
    public async Task RegisterOng_WhenWebhookFails_ReturnsProblem()
    {
        _factory.WebhookHandler.ReturnStatus(HttpStatusCode.InternalServerError);
        using var client = _factory.CreateClientWithIp();
        var request = new OngRegisterRequest("ONG Erro", "SP", "@erro", "https://erro.org", "Resgate");

        var response = await client.PostAsJsonAsync("/api/ongs/register", request);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
            Assert.That(body, Does.Contain("ERR_MESSAGE_NOT_DELIVERED"));
        });
    }

    [Test]
    public async Task CitiesList_CachesResultsAndRefreshesWhenCacheCleared()
    {
        using var client = _factory.CreateClientWithIp();

        var firstList = await client.GetFromJsonAsync<List<string>>("/api/cities/list");

        await _factory.ExecuteDbAsync(async db =>
        {
            db.Cities.Add(new CityReference { Id = 4314902, Name = "Porto Alegre", NormalizedName = "PORTOALEGRE" });
            await db.SaveChangesAsync();
        });

        var cachedList = await client.GetFromJsonAsync<List<string>>("/api/cities/list");

        _factory.ClearCitiesCache();
        var refreshedList = await client.GetFromJsonAsync<List<string>>("/api/cities/list");

        Assert.Multiple(() =>
        {
            Assert.That(firstList, Is.EquivalentTo(["São Paulo", "Rio de Janeiro", "Curitiba"]));
            Assert.That(cachedList, Is.EquivalentTo(["São Paulo", "Rio de Janeiro", "Curitiba"]));
            Assert.That(refreshedList, Is.EquivalentTo(["São Paulo", "Rio de Janeiro", "Curitiba", "Porto Alegre"]));
        });
    }

    private async Task SeedOngsAsync(params Ong[] ongs)
    {
        await _factory.ExecuteDbAsync(async db =>
        {
            db.Ongs.AddRange(ongs);
            await db.SaveChangesAsync();
        });
    }

    private static Ong CreateOng(string name, string city, string contact, string? website = null)
    {
        return new Ong
        {
            Id = Guid.NewGuid(),
            Name = name,
            City = city,
            NormalizedCity = AmigoNcompra_api.utils.NormalizeCity.SearchToken(city),
            Website = website,
            Contact = contact,
            Activities = ActivityType.Adocao,
            About = $"Sobre {name}",
            Photo = $"https://img.test/{Guid.NewGuid():N}.jpg"
        };
    }
}
