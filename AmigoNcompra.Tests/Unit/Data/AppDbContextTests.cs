using System.Data;
using AmigoNcompra_api.Data;
using AmigoNcompra_api.Models;
using AmigoNcompra_api.Models.Enums;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AmigoNcompra.Tests.Unit.Data;

[TestFixture]
public sealed class AppDbContextTests
{
    private string _dbPath = null!;

    [SetUp]
    public void SetUp()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"appdb_test_{Guid.NewGuid():N}.db");
    }

    [TearDown]
    public void TearDown()
    {
        SqliteConnection.ClearAllPools();
        TryDeleteFile(_dbPath);
        TryDeleteFile($"{_dbPath}-wal");
        TryDeleteFile($"{_dbPath}-shm");
    }

    private AppDbContext CreateMigratedContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_dbPath}")
            .Options;

        var context = new AppDbContext(options);
        context.Database.Migrate();
        return context;
    }

    [Test]
    public void Constructor_OpensConnectionAndEnablesWalJournalMode()
    {
        using var context = CreateMigratedContext();
        var connection = context.Database.GetDbConnection();

        Assert.That(connection.State, Is.EqualTo(ConnectionState.Open));

        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode;";
        var mode = command.ExecuteScalar()?.ToString();

        Assert.That(mode, Is.EqualTo("wal").IgnoreCase);
    }

    [Test]
    public void ModelMetadata_ConfiguresExpectedIndexesAndMaxLengths()
    {
        using var context = CreateMigratedContext();
        var ongEntity = context.Model.FindEntityType(typeof(Ong))!;
        var petEntity = context.Model.FindEntityType(typeof(Pet))!;
        var cityEntity = context.Model.FindEntityType(typeof(CityReference))!;

        var ongNameIndex = ongEntity.GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual(["Name"]));
        var ongWebsiteIndex = ongEntity.GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual(["Website"]));
        var ongContactIndex = ongEntity.GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual(["Contact"]));
        var ongNormalizedCityIndex = ongEntity.GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual(["NormalizedCity"]));
        var ongCityIndex = ongEntity.GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual(["City"]));

        var petPhotoIndex = petEntity.GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual(["Photo"]));
        var cityNormalizedIndex = cityEntity.GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual(["NormalizedName"]));

        Assert.Multiple(() =>
        {
            Assert.That(ongNameIndex.IsUnique, Is.True);
            Assert.That(ongWebsiteIndex.IsUnique, Is.True);
            Assert.That(ongContactIndex.IsUnique, Is.True);
            Assert.That(ongNormalizedCityIndex.IsUnique, Is.False);
            Assert.That(ongCityIndex.IsUnique, Is.False);

            Assert.That(ongEntity.FindProperty(nameof(Ong.City))!.GetMaxLength(), Is.EqualTo(100));
            Assert.That(ongEntity.FindProperty(nameof(Ong.NormalizedCity))!.GetMaxLength(), Is.EqualTo(100));
            Assert.That(ongEntity.FindProperty(nameof(Ong.Photo))!.GetMaxLength(), Is.EqualTo(500));

            Assert.That(petPhotoIndex.IsUnique, Is.True);
            Assert.That(petEntity.FindProperty(nameof(Pet.Name))!.GetMaxLength(), Is.EqualTo(50));
            Assert.That(petEntity.FindProperty(nameof(Pet.Photo))!.GetMaxLength(), Is.EqualTo(500));

            Assert.That(cityNormalizedIndex.IsUnique, Is.False);
            Assert.That(cityEntity.FindPrimaryKey()!.Properties.Single().Name, Is.EqualTo(nameof(CityReference.Id)));
        });
    }

    [Test]
    public async Task CrudPersistence_OngPetAndCityReference_SavesAndReadsBack()
    {
        await using var context = CreateMigratedContext();

        var ong = new Ong
        {
            Id = Guid.NewGuid(),
            Name = "ONG Amigos",
            City = "São Paulo",
            NormalizedCity = "SAOPAULO",
            Website = "https://amigos.org",
            Contact = "https://wa.me/5511999999999",
            Activities = ActivityType.Adocao | ActivityType.Resgate,
            About = "Resgate e adoção responsável.",
            Photo = "https://res.cloudinary.com/demo/ong.jpg"
        };

        var pet = new Pet
        {
            Id = Guid.NewGuid(),
            Name = "Pipoca",
            Photo = "https://res.cloudinary.com/demo/pipoca.jpg"
        };

        var city = new CityReference
        {
            Id = 3550308,
            Name = "São Paulo",
            NormalizedName = "SAOPAULO"
        };

        context.Ongs.Add(ong);
        context.Pets.Add(pet);
        context.Cities.Add(city);
        await context.SaveChangesAsync();

        var loadedOng = await context.Ongs.SingleAsync(o => o.Id == ong.Id);
        var loadedPet = await context.Pets.SingleAsync(p => p.Id == pet.Id);
        var loadedCity = await context.Cities.SingleAsync(c => c.Id == city.Id);

        Assert.Multiple(() =>
        {
            Assert.That(loadedOng.Name, Is.EqualTo("ONG Amigos"));
            Assert.That(loadedOng.Activities, Is.EqualTo(ActivityType.Adocao | ActivityType.Resgate));
            Assert.That(loadedPet.Name, Is.EqualTo("Pipoca"));
            Assert.That(loadedCity.NormalizedName, Is.EqualTo("SAOPAULO"));
        });
    }

    [Test]
    public async Task UniqueConstraints_DuplicateOngNameContactWebsiteOrPetPhoto_ThrowsDbUpdateException()
    {
        await using var context = CreateMigratedContext();

        context.Ongs.Add(new Ong
        {
            Id = Guid.NewGuid(),
            Name = "ONG Alpha",
            City = "São Paulo",
            NormalizedCity = "SAOPAULO",
            Website = "https://alpha.org",
            Contact = "contato@alpha.org",
            Activities = ActivityType.Adocao,
            About = "Sobre Alpha",
            Photo = "https://img.test/alpha.jpg"
        });
        context.Pets.Add(new Pet
        {
            Id = Guid.NewGuid(),
            Name = "Rex",
            Photo = "https://img.test/rex.jpg"
        });
        await context.SaveChangesAsync();

        context.ChangeTracker.Clear();
        context.Ongs.Add(new Ong
        {
            Id = Guid.NewGuid(),
            Name = "ONG Alpha",
            City = "Curitiba",
            NormalizedCity = "CURITIBA",
            Website = "https://other.org",
            Contact = "other@other.org",
            Activities = ActivityType.Resgate,
            About = "Sobre",
            Photo = "https://img.test/other.jpg"
        });
        await Assert.ThrowsAsync<DbUpdateException>(async () => await context.SaveChangesAsync());

        context.ChangeTracker.Clear();
        context.Ongs.Add(new Ong
        {
            Id = Guid.NewGuid(),
            Name = "ONG Beta",
            City = "Curitiba",
            NormalizedCity = "CURITIBA",
            Website = "https://alpha.org",
            Contact = "beta@beta.org",
            Activities = ActivityType.Resgate,
            About = "Sobre",
            Photo = "https://img.test/beta.jpg"
        });
        await Assert.ThrowsAsync<DbUpdateException>(async () => await context.SaveChangesAsync());

        context.ChangeTracker.Clear();
        context.Ongs.Add(new Ong
        {
            Id = Guid.NewGuid(),
            Name = "ONG Gama",
            City = "Curitiba",
            NormalizedCity = "CURITIBA",
            Website = "https://gama.org",
            Contact = "contato@alpha.org",
            Activities = ActivityType.Castracao,
            About = "Sobre",
            Photo = "https://img.test/gama.jpg"
        });
        await Assert.ThrowsAsync<DbUpdateException>(async () => await context.SaveChangesAsync());

        context.ChangeTracker.Clear();
        context.Pets.Add(new Pet
        {
            Id = Guid.NewGuid(),
            Name = "Bolt",
            Photo = "https://img.test/rex.jpg"
        });
        await Assert.ThrowsAsync<DbUpdateException>(async () => await context.SaveChangesAsync());
    }

    [Test]
    public async Task UniqueConstraint_MultipleOngsWithNullWebsite_AreAllowed()
    {
        await using var context = CreateMigratedContext();

        context.Ongs.AddRange(
            new Ong
            {
                Id = Guid.NewGuid(),
                Name = "ONG Sem Site 1",
                City = "São Paulo",
                NormalizedCity = "SAOPAULO",
                Website = null,
                Contact = "contato1@sem.org",
                Activities = ActivityType.Adocao,
                About = "Sobre 1",
                Photo = "https://img.test/1.jpg"
            },
            new Ong
            {
                Id = Guid.NewGuid(),
                Name = "ONG Sem Site 2",
                City = "Curitiba",
                NormalizedCity = "CURITIBA",
                Website = null,
                Contact = "contato2@sem.org",
                Activities = ActivityType.RecebeDoacao,
                About = "Sobre 2",
                Photo = "https://img.test/2.jpg"
            });

        await context.SaveChangesAsync();

        var count = await context.Ongs.CountAsync();
        Assert.That(count, Is.EqualTo(2));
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
            // Best-effort cleanup.
        }
    }
}
