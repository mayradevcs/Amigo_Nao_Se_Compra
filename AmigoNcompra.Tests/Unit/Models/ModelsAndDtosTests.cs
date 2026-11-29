using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using AmigoNcompra_api.DTOS;
using AmigoNcompra_api.Extensions;
using AmigoNcompra_api.Models;
using AmigoNcompra_api.Models.Enums;

namespace AmigoNcompra.Tests.Unit.Models;

[TestFixture]
public sealed class ModelsAndDtosTests
{
    [Test]
    public void ActivityType_FlagsAndValues_WorkAndSerializeAsStrings()
    {
        var combined = ActivityType.Adocao | ActivityType.Resgate;
        var options = new JsonSerializerOptions();
        options.Converters.Add(new JsonStringEnumConverter());

        var json = JsonSerializer.Serialize(combined, options);
        var deserialized = JsonSerializer.Deserialize<ActivityType>(json, options);

        Assert.Multiple(() =>
        {
            Assert.That((int)ActivityType.Adocao, Is.EqualTo(1));
            Assert.That((int)ActivityType.RecebeDoacao, Is.EqualTo(2));
            Assert.That((int)ActivityType.Resgate, Is.EqualTo(4));
            Assert.That((int)ActivityType.Castracao, Is.EqualTo(8));
            Assert.That(typeof(ActivityType).IsDefined(typeof(FlagsAttribute), false), Is.True);
            Assert.That(combined.HasFlag(ActivityType.Adocao), Is.True);
            Assert.That(combined.HasFlag(ActivityType.Resgate), Is.True);
            Assert.That(combined.HasFlag(ActivityType.Castracao), Is.False);
            Assert.That(json, Is.EqualTo("\"Adocao, Resgate\""));
            Assert.That(deserialized, Is.EqualTo(combined));
        });
    }

    [Test]
    public void OngSubmission_DefaultsAndProperties_AreInitializedCorrectly()
    {
        var before = DateTime.UtcNow;
        var submission = new OngSubmission
        {
            Id = 42,
            Name = "Protetores Unidos",
            City = "Curitiba/PR",
            Contact = "@protetores",
            Website = "https://protetores.org",
            Activities = "Adoção e Resgate"
        };
        var after = DateTime.UtcNow;

        Assert.Multiple(() =>
        {
            Assert.That(submission.Id, Is.EqualTo(42));
            Assert.That(submission.Name, Is.EqualTo("Protetores Unidos"));
            Assert.That(submission.City, Is.EqualTo("Curitiba/PR"));
            Assert.That(submission.Contact, Is.EqualTo("@protetores"));
            Assert.That(submission.Website, Is.EqualTo("https://protetores.org"));
            Assert.That(submission.Activities, Is.EqualTo("Adoção e Resgate"));
            Assert.That(submission.Status, Is.EqualTo("PENDING_CURATION"));
            Assert.That(submission.RequestDate, Is.InRange(before.AddSeconds(-1), after.AddSeconds(1)));
        });
    }

    [Test]
    public void Records_SearchResponseLoginRequestAndIbgeCity_BehaveAsExpected()
    {
        var ongs = new List<Ong>();
        var defaultResponse = new SearchResponse(ongs);
        var fullResponse = new SearchResponse(ongs, ongs, "ONG_NOT_FOUND");
        var login = new LoginRequest("admin", "secret");
        var city = new IBGECity(3550308, "São Paulo");

        Assert.Multiple(() =>
        {
            Assert.That(defaultResponse.Data, Is.SameAs(ongs));
            Assert.That(defaultResponse.Suggestions, Is.Null);
            Assert.That(defaultResponse.Code, Is.Null);
            Assert.That(fullResponse.Code, Is.EqualTo("ONG_NOT_FOUND"));
            Assert.That(login.Username, Is.EqualTo("admin"));
            Assert.That(login.Password, Is.EqualTo("secret"));
            Assert.That(city.id, Is.EqualTo(3550308));
            Assert.That(city.nome, Is.EqualTo("São Paulo"));
        });
    }

    [Test]
    public void DataAnnotations_ValidModelsAndDtos_PassValidation()
    {
        var validObjects = new object[]
        {
            new Ong
            {
                Id = Guid.NewGuid(),
                Name = "ONG Valida",
                City = "São Paulo",
                NormalizedCity = "SAOPAULO",
                Contact = "contato@valida.org",
                Activities = ActivityType.Adocao,
                About = "Descrição",
                Photo = "https://img.test/ong.jpg"
            },
            new Pet
            {
                Id = Guid.NewGuid(),
                Name = "Bidu",
                Photo = "https://img.test/bidu.jpg"
            },
            new OngRequest("ONG", "Curitiba", null, "contato", ActivityType.Resgate, "Sobre", "https://img.test/a.jpg"),
            new OngUpdateRequest("ONG", "Curitiba", null, null, null, null, null),
            new OngRegisterRequest("ONG", "Curitiba/PR", "@ong", null, "Resgate"),
            new PetRequest("Bidu", "https://img.test/bidu.jpg"),
            new PetUpdateRequest("Bidu", null)
        };

        foreach (var obj in validObjects)
        {
            var results = Validate(obj);
            Assert.That(results, Is.Empty, $"Expected {obj.GetType().Name} to be valid.");
        }
    }

    [Test]
    public void DataAnnotations_MaxLengthAndRequiredViolations_ReturnValidationErrors()
    {
        var invalidOng = new Ong
        {
            Id = Guid.NewGuid(),
            Name = new string('a', 101),
            City = new string('b', 51),
            NormalizedCity = "CITY",
            Website = new string('c', 201),
            Contact = new string('d', 101),
            Activities = ActivityType.Adocao,
            About = new string('e', 301),
            Photo = new string('f', 501)
        };

        var invalidPet = new Pet
        {
            Id = Guid.NewGuid(),
            Name = "",
            Photo = new string('p', 501)
        };

        var ongErrors = Validate(invalidOng);
        var petErrors = Validate(invalidPet);

        var ongRequestParams = typeof(OngRequest).GetConstructors()[0].GetParameters();
        var petRequestParams = typeof(PetRequest).GetConstructors()[0].GetParameters();
        var ongUpdateParams = typeof(OngUpdateRequest).GetConstructors()[0].GetParameters();
        var ongRegisterParams = typeof(OngRegisterRequest).GetConstructors()[0].GetParameters();
        var petUpdateParams = typeof(PetUpdateRequest).GetConstructors()[0].GetParameters();

        Assert.Multiple(() =>
        {
            Assert.That(ongErrors, Has.Count.EqualTo(6));
            Assert.That(petErrors, Has.Count.EqualTo(2));
            Assert.That(ongRequestParams.Count(p => p.IsDefined(typeof(RequiredAttribute), false)), Is.EqualTo(6));
            Assert.That(petRequestParams.Count(p => p.IsDefined(typeof(RequiredAttribute), false)), Is.EqualTo(2));
            Assert.That(ongRegisterParams.Count(p => p.IsDefined(typeof(RequiredAttribute), false)), Is.EqualTo(4));
            Assert.That(ongUpdateParams.Count(p => p.IsDefined(typeof(MaxLengthAttribute), false)), Is.EqualTo(6));
            Assert.That(petUpdateParams.Count(p => p.IsDefined(typeof(MaxLengthAttribute), false)), Is.EqualTo(2));
        });
    }

    private static List<ValidationResult> Validate(object instance)
    {
        var results = new List<ValidationResult>();
        var context = new ValidationContext(instance);
        Validator.TryValidateObject(instance, context, results, validateAllProperties: true);
        return results;
    }
}
