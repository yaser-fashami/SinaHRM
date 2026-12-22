using Xunit;
using SinaHRM.Infrastracture.Identity;

namespace SinaHRM.Tests.Identity;

public sealed class PersianUserNameGeneratorTests
{
    private readonly PersianUserNameGenerator _sut = new();

    [Theory]
    [InlineData("یاسر", "فشمی", "fashami.y")]
    [InlineData("محمد", "رضایی", "rezaei.m")]
    [InlineData("علی", "اکبری", "akbari.a")]
    [InlineData("مهدی", "قاسمی", "ghasemi.m")]
    public void Generate_PersianNames_ReturnsReadableAsciiUserName(
        string firstName,
        string lastName,
        string expected)
    {
        var result = _sut.Generate(firstName, lastName);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("ياسر", "فشمي", "fashami.y")]
    [InlineData("كريم", "مكي", "mky.k")]
    public void Generate_ArabicVariants_ReturnsSameNormalizedTransliteration(
        string firstName,
        string lastName,
        string expected)
    {
        var result = _sut.Generate(firstName, lastName);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void Generate_LatinNames_ReturnsLowercaseLastNameAndFirstInitial()
    {
        var result = _sut.Generate("Yaser", "Fashami");

        Assert.Equal("fashami.y", result);
    }

    [Fact]
    public void Generate_MixedPersianAndLatinNames_TransliteratesBothParts()
    {
        var result = _sut.Generate("Yaser", "فشمی");

        Assert.Equal("fashami.y", result);
    }

    [Fact]
    public void Generate_NamesWithWhitespaceAndZeroWidthNonJoiner_IgnoresSeparators()
    {
        var result = _sut.Generate("علی‌رضا", "  گل‌محمدی  ");

        Assert.Equal("glmhmdy.a", result);
    }

    [Fact]
    public void Generate_NameWithDiacritics_IgnoresCombiningMarks()
    {
        var result = _sut.Generate("مُحَمَّد", "رِضایی");

        Assert.Equal("rezaei.m", result);
    }

    [Theory]
    [InlineData(null, "فشمی")]
    [InlineData("", "فشمی")]
    [InlineData("   ", "فشمی")]
    [InlineData("یاسر", null)]
    [InlineData("یاسر", "")]
    [InlineData("یاسر", "   ")]
    public void Generate_WhenEitherNameIsMissing_ReturnsNull(
        string? firstName,
        string? lastName)
    {
        var result = _sut.Generate(firstName, lastName);

        Assert.Null(result);
    }

    [Theory]
    [InlineData("۱۲۳", "فشمی")]
    [InlineData("یاسر", "۱۲۳")]
    [InlineData("🙂", "فشمی")]
    [InlineData("یاسر", "🙂")]
    public void Generate_WhenNameHasNoTransliterableLetters_ReturnsNull(
        string firstName,
        string lastName)
    {
        var result = _sut.Generate(firstName, lastName);

        Assert.Null(result);
    }

    [Fact]
    public void Generate_RepeatedCallsWithSameInput_ReturnsSameValue()
    {
        var first = _sut.Generate("یاسر", "فشمی");
        var second = _sut.Generate("یاسر", "فشمی");

        Assert.Equal(first, second);
    }
}
