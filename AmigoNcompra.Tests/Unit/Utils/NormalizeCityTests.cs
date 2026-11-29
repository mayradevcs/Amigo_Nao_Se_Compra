using AmigoNcompra_api.utils;

namespace AmigoNcompra.Tests.Unit.Utils;

[TestFixture]
public sealed class NormalizeCityTests
{
    [TestCase(null, "")]
    [TestCase("", "")]
    [TestCase("   \t\r\n  ", "")]
    public void SearchToken_NullOrWhitespace_ReturnsEmptyString(string? input, string expected)
    {
        var result = input.SearchToken();

        Assert.That(result, Is.EqualTo(expected));
    }

    [TestCase("São Paulo", "SAOPAULO")]
    [TestCase("Florianópolis", "FLORIANOPOLIS")]
    [TestCase("Ribeirão Preto", "RIBEIRAOPRETO")]
    [TestCase("Goiânia", "GOIANIA")]
    [TestCase("Belém", "BELEM")]
    [TestCase("Açu", "ACU")]
    [TestCase("Maceió", "MACEIO")]
    [TestCase("Cuiabá", "CUIABA")]
    [TestCase("Vitória", "VITORIA")]
    [TestCase("São Luís", "SAOLUIS")]
    public void SearchToken_AccentsAndDiacritics_RemovesMarksAndUppercases(string input, string expected)
    {
        var result = input.SearchToken();

        Assert.That(result, Is.EqualTo(expected));
    }

    [TestCase("  rio   de\tjaneiro\n", "RIODEJANEIRO")]
    [TestCase("Xique-Xique", "XIQUE-XIQUE")]
    [TestCase("SAOPAULO", "SAOPAULO")]
    public void SearchToken_MixedCaseWhitespaceAndHyphens_NormalizesCorrectly(string input, string expected)
    {
        var result = input.SearchToken();

        Assert.That(result, Is.EqualTo(expected));
    }

    [Test]
    public void SearchToken_CalledTwice_IsIdempotent()
    {
        var first = "São José dos Campos".SearchToken();
        var second = first.SearchToken();

        Assert.That(second, Is.EqualTo(first));
    }
}
