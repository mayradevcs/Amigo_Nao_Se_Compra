using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AmigoNcompra.Tests.Infrastructure;
using AmigoNcompra_api.DTOS;
using AmigoNcompra_api.Models;
using Microsoft.EntityFrameworkCore;

namespace AmigoNcompra.Tests.Integration;

[TestFixture]
[NonParallelizable]
public sealed class PetEndpointsTests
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
    public async Task Showcase_EmptyDb_ReturnsEmptyList()
    {
        using var client = _factory.CreateClientWithIp();

        var response = await client.GetAsync("/api/pets/showcase");
        var pets = await response.Content.ReadFromJsonAsync<List<Pet>>();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(pets, Is.Not.Null.And.Empty);
        });
    }

    [Test]
    public async Task Showcase_MoreThanTenPets_ReturnsExactlyTen()
    {
        await SeedPetsAsync(15);
        using var client = _factory.CreateClientWithIp();

        var pets = await client.GetFromJsonAsync<List<Pet>>("/api/pets/showcase");

        Assert.That(pets, Has.Count.EqualTo(10));
    }

    [Test]
    public async Task GetAllPets_AuthAndSuccess_BehavesAsExpected()
    {
        await SeedPetsAsync(12);
        using var anonClient = _factory.CreateClientWithIp();
        using var userClient = _factory.CreateClientWithRole("User");
        using var adminClient = _factory.CreateAdminClient();

        var anonResponse = await anonClient.GetAsync("/api/pets/");
        var userResponse = await userClient.GetAsync("/api/pets/");
        var adminResponse = await adminClient.GetAsync("/api/pets/");
        var pets = await adminResponse.Content.ReadFromJsonAsync<List<Pet>>();

        Assert.Multiple(() =>
        {
            Assert.That(anonResponse.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(userResponse.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(adminResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(pets, Has.Count.EqualTo(12));
        });
    }

    [Test]
    public async Task AddPet_UnauthorizedOrNonAdmin_IsRejected()
    {
        var payload = new PetRequest("Rex", "");
        using var anonClient = _factory.CreateClientWithIp();
        using var userClient = _factory.CreateClientWithRole("User");

        var anonResponse = await anonClient.PostAsJsonAsync("/api/pets/add", payload);
        var userResponse = await userClient.PostAsJsonAsync("/api/pets/add", payload);

        Assert.Multiple(() =>
        {
            Assert.That(anonResponse.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(userResponse.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    [Test]
    public async Task AddPet_EmptyName_ReturnsBadRequest()
    {
        using var adminClient = _factory.CreateAdminClient();
        var payload = new PetRequest("   ", "https://example.com/pet.jpg");

        var response = await adminClient.PostAsJsonAsync("/api/pets/add", payload);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(body, Does.Contain("PET_NAME_REQUIRED"));
        });
    }

    [Test]
    public async Task AddPet_WithRemotePhoto_UploadsToCloudinaryAndPersists()
    {
        using var adminClient = _factory.CreateAdminClient();
        var payload = new PetRequest("Thor", "https://example.com/thor.jpg");

        var response = await adminClient.PostAsJsonAsync("/api/pets/add", payload);
        var created = await response.Content.ReadFromJsonAsync<Pet>();
        var persisted = await _factory.QueryDbAsync(db => db.Pets.SingleAsync(p => p.Id == created!.Id));

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(response.Headers.Location?.ToString(), Is.EqualTo($"/pets/{created!.Id}"));
            Assert.That(created.Photo, Is.EqualTo("https://res.cloudinary.com/test-cloud/image/upload/v1/mocked.jpg"));
            Assert.That(persisted.Name, Is.EqualTo("Thor"));
            Assert.That(_factory.CloudinaryHandler.Requests, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task AddPet_WhenCloudinaryReturnsError_FallsBackToOriginalPhoto()
    {
        _factory.CloudinaryHandler.ReturnJson(
            HttpStatusCode.BadRequest,
            """{"error":{"message":"Simulated failure"}}""");

        using var adminClient = _factory.CreateAdminClient();
        const string originalPhoto = "https://example.com/luna.jpg";
        var response = await adminClient.PostAsJsonAsync("/api/pets/add", new PetRequest("Luna", originalPhoto));
        var created = await response.Content.ReadFromJsonAsync<Pet>();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(created!.Photo, Is.EqualTo(originalPhoto));
        });
    }

    [Test]
    public async Task AddPet_WithEmptyPhoto_SkipsCloudinaryAndConflictsOnDuplicatePhoto()
    {
        using var adminClient = _factory.CreateAdminClient();

        var first = await adminClient.PostAsJsonAsync("/api/pets/add", new PetRequest("Mel", ""));
        var second = await adminClient.PostAsJsonAsync("/api/pets/add", new PetRequest("Bob", ""));
        var conflictJson = await second.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Multiple(() =>
        {
            Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(_factory.CloudinaryHandler.Requests, Is.Empty);
            Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(conflictJson.GetProperty("code").GetString(), Is.EqualTo("INTERNAL_ERROR"));
        });
    }

    [Test]
    public async Task UpdatePet_FullPartialNotFoundAndUnauthorized_BehavesAsExpected()
    {
        var petId = Guid.NewGuid();
        await _factory.ExecuteDbAsync(async db =>
        {
            db.Pets.Add(new Pet { Id = petId, Name = "Antigo", Photo = "https://img.test/antigo.jpg" });
            await db.SaveChangesAsync();
        });

        using var anonClient = _factory.CreateClientWithIp();
        using var adminClient = _factory.CreateAdminClient();

        var anonResponse = await anonClient.PutAsJsonAsync($"/api/pets/update/{petId}", new PetUpdateRequest("X", null));
        Assert.That(anonResponse.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        var fullResponse = await adminClient.PutAsJsonAsync(
            $"/api/pets/update/{petId}",
            new PetUpdateRequest("Novo", "https://example.com/novo.jpg"));
        var afterFull = await _factory.QueryDbAsync(db => db.Pets.AsNoTracking().SingleAsync(p => p.Id == petId));

        Assert.Multiple(() =>
        {
            Assert.That(fullResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(afterFull.Name, Is.EqualTo("Novo"));
            Assert.That(afterFull.Photo, Is.EqualTo("https://res.cloudinary.com/test-cloud/image/upload/v1/mocked.jpg"));
            Assert.That(_factory.CloudinaryHandler.Requests, Has.Count.EqualTo(1));
        });

        _factory.CloudinaryHandler.Reset();

        var partialResponse = await adminClient.PutAsJsonAsync(
            $"/api/pets/update/{petId}",
            new PetUpdateRequest("Parcial", null));
        var afterPartial = await _factory.QueryDbAsync(db => db.Pets.AsNoTracking().SingleAsync(p => p.Id == petId));

        Assert.Multiple(() =>
        {
            Assert.That(partialResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(afterPartial.Name, Is.EqualTo("Parcial"));
            Assert.That(afterPartial.Photo, Is.EqualTo("https://res.cloudinary.com/test-cloud/image/upload/v1/mocked.jpg"));
            Assert.That(_factory.CloudinaryHandler.Requests, Is.Empty);
        });

        var notFoundResponse = await adminClient.PutAsJsonAsync(
            $"/api/pets/update/{Guid.NewGuid()}",
            new PetUpdateRequest("Inexistente", null));
        var notFoundJson = await notFoundResponse.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Multiple(() =>
        {
            Assert.That(notFoundResponse.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(notFoundJson.GetProperty("code").GetString(), Is.EqualTo("PET_NOT_FOUND"));
        });
    }

    [Test]
    public async Task DeletePet_ExistingNotFoundAndUnauthorized_ReturnsExpectedStatus()
    {
        var petId = Guid.NewGuid();
        await _factory.ExecuteDbAsync(async db =>
        {
            db.Pets.Add(new Pet { Id = petId, Name = "Toby", Photo = "https://img.test/toby.jpg" });
            await db.SaveChangesAsync();
        });

        using var anonClient = _factory.CreateClientWithIp();
        using var adminClient = _factory.CreateAdminClient();

        var anonResponse = await anonClient.DeleteAsync($"/api/pets/delete/{petId}");
        var deleteResponse = await adminClient.DeleteAsync($"/api/pets/delete/{petId}");
        var notFoundResponse = await adminClient.DeleteAsync($"/api/pets/delete/{petId}");
        var exists = await _factory.QueryDbAsync(db => db.Pets.AnyAsync(p => p.Id == petId));

        Assert.Multiple(() =>
        {
            Assert.That(anonResponse.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(deleteResponse.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(notFoundResponse.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(exists, Is.False);
        });
    }

    private async Task SeedPetsAsync(int count)
    {
        await _factory.ExecuteDbAsync(async db =>
        {
            for (var i = 1; i <= count; i++)
            {
                db.Pets.Add(new Pet
                {
                    Id = Guid.NewGuid(),
                    Name = $"Pet {i}",
                    Photo = $"https://img.test/pet-{i}.jpg"
                });
            }
            await db.SaveChangesAsync();
        });
    }
}
