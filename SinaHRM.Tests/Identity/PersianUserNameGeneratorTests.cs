using Xunit;
using SinaHRM.Infrastracture.Identity;

namespace SinaHRM.Tests.Identity;

public sealed class PersianUserNameGeneratorTests
{
    private readonly PersianUserNameGenerator _sut = new();

    [Theory]
    [InlineData("یاسر", "فشامی", "fshamy.y")]
    [InlineData("محمد", "رضایی", "rzyy.m")]
    [InlineData("علی", "اکبری", "akbry.a")]
    [InlineData("مهدی", "قاسمی", "ghasmy.m")]
    public void Generate_PersianNames_ReturnsExpectedAsciiUserName(
        string firstName,
        string lastName,
        string expected)
    {
        var result = _sut.Generate(firstName, lastName);

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("ياسر", "فشامي", "fshamy.y")]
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
        var result = _sut.Generate("Yaser", "فشامی");

        Assert.Equal("fshamy.y", result);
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

        Assert.Equal("rzyy.m", result);
    }

    [Theory]
    [InlineData(null, "فشامی")]
    [InlineData("", "فشامی")]
    [InlineData("   ", "فشامی")]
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
    [InlineData("۱۲۳", "فشامی")]
    [InlineData("یاسر", "۱۲۳")]
    [InlineData("🙂", "فشامی")]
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
        var first = _sut.Generate("یاسر", "فشامی");
        var second = _sut.Generate("یاسر", "فشامی");

        Assert.Equal(first, second);
    }
}
