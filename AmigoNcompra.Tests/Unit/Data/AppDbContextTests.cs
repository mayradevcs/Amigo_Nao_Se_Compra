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
        var refreshTokenEntity = context.Model.FindEntityType(typeof(RefreshToken))!;

        var ongNameIndex = ongEntity.GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual(["Name"]));
        var ongWebsiteIndex = ongEntity.GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual(["Website"]));
        var ongContactIndex = ongEntity.GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual(["Contact"]));
        var ongNormalizedCityIndex = ongEntity.GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual(["NormalizedCity"]));
        var ongCityIndex = ongEntity.GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual(["City"]));

        var petPhotoIndex = petEntity.GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual(["Photo"]));
        var cityNormalizedIndex = cityEntity.GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual(["NormalizedName"]));
        var refreshHashIndex = refreshTokenEntity.GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual(["TokenHash"]));
        var refreshFamilyIndex = refreshTokenEntity.GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual(["FamilyId"]));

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

            Assert.That(refreshHashIndex.IsUnique, Is.True);
            Assert.That(refreshFamilyIndex.IsUnique, Is.False);
            Assert.That(refreshTokenEntity.FindProperty(nameof(RefreshToken.TokenHash))!.GetMaxLength(), Is.EqualTo(64));
            Assert.That(refreshTokenEntity.FindProperty(nameof(RefreshToken.Username))!.GetMaxLength(), Is.EqualTo(100));
            Assert.That(refreshTokenEntity.FindProperty(nameof(RefreshToken.Role))!.GetMaxLength(), Is.EqualTo(50));
            Assert.That(refreshTokenEntity.FindProperty(nameof(RefreshToken.ReplacedByTokenHash))!.GetMaxLength(), Is.EqualTo(64));
            Assert.That(context.Database.HasPendingModelChanges(), Is.False);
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

    [Test]
    public async Task RefreshToken_DuplicateTokenHash_ThrowsDbUpdateException()
    {
        await using var context = CreateMigratedContext();
        var duplicateHash = new string('a', 64);

        context.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.NewGuid(),
            TokenHash = duplicateHash,
            Username = "admin",
            Role = "Admin",
            FamilyId = Guid.NewGuid(),
            CreatedAtUtc = DateTime.UtcNow,
            ExpiresAtUtc = DateTime.UtcNow.AddHours(8)
        });
        await context.SaveChangesAsync();

        context.ChangeTracker.Clear();
        context.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.NewGuid(),
            TokenHash = duplicateHash,
            Username = "admin",
            Role = "Admin",
            FamilyId = Guid.NewGuid(),
            CreatedAtUtc = DateTime.UtcNow,
            ExpiresAtUtc = DateTime.UtcNow.AddHours(8)
        });

        await Assert.ThrowsAsync<DbUpdateException>(async () => await context.SaveChangesAsync());
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Migrate_PreExistingVpsDatabaseWithData_PreservesAllExistingRows(bool hasInitialMigrationHistory)
    {
        await using (var rawConn = new SqliteConnection($"Data Source={_dbPath}"))
        {
            await rawConn.OpenAsync();
            await using var cmd = rawConn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE "Cities" ("Id" INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, "Name" TEXT NOT NULL, "NormalizedName" TEXT NOT NULL);
                CREATE TABLE "Ongs" ("Id" TEXT NOT NULL PRIMARY KEY, "Name" TEXT NOT NULL, "City" TEXT NOT NULL, "NormalizedCity" TEXT NOT NULL, "Website" TEXT NULL, "Contact" TEXT NOT NULL, "Activities" INTEGER NOT NULL, "About" TEXT NOT NULL, "Photo" TEXT NOT NULL);
                CREATE TABLE "Pets" ("Id" TEXT NOT NULL PRIMARY KEY, "Name" TEXT NOT NULL, "Photo" TEXT NOT NULL);
                INSERT INTO "Cities" ("Id", "Name", "NormalizedName") VALUES (3550308, 'São Paulo', 'SAOPAULO');
                INSERT INTO "Ongs" ("Id", "Name", "City", "NormalizedCity", "Website", "Contact", "Activities", "About", "Photo") VALUES ('11111111-1111-1111-1111-111111111111', 'ONG Preservada', 'São Paulo', 'SAOPAULO', 'https://preservada.org', 'contato@preservada.org', 1, 'Dados reais da VPS', 'https://img.test/preservada.jpg');
                INSERT INTO "Pets" ("Id", "Name", "Photo") VALUES ('22222222-2222-2222-2222-222222222222', 'Caramelo', 'https://img.test/caramelo.jpg');
                """;
            await cmd.ExecuteNonQueryAsync();

            if (hasInitialMigrationHistory)
            {
                await using var historyCmd = rawConn.CreateCommand();
                historyCmd.CommandText = """
                    CREATE TABLE "__EFMigrationsHistory" ("MigrationId" TEXT NOT NULL PRIMARY KEY, "ProductVersion" TEXT NOT NULL);
                    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20260528232859_InitialCreate', '10.0.7');
                    """;
                await historyCmd.ExecuteNonQueryAsync();
            }
        }

        await using var context = CreateMigratedContext();

        var cityCount = await context.Cities.CountAsync();
        var ong = await context.Ongs.SingleAsync();
        var pet = await context.Pets.SingleAsync();
        var refreshCount = await context.RefreshTokens.CountAsync();

        Assert.Multiple(() =>
        {
            Assert.That(cityCount, Is.EqualTo(1));
            Assert.That(ong.Name, Is.EqualTo("ONG Preservada"));
            Assert.That(pet.Name, Is.EqualTo("Caramelo"));
            Assert.That(refreshCount, Is.EqualTo(0));
        });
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
