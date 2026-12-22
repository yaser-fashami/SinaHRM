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
    [InlineData("كريم", "مكي", "mki.k")]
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

    // Covers the Persian surname examples associated with the approved VowelHints.
    [Theory]
    [InlineData("فشمی", "fashami.a")]
    [InlineData("فشمی", "fashami.a")]
    [InlineData("رضایی", "rezaei.a")]
    [InlineData("ابراهیمی", "abarahymi.a")]
    [InlineData("قاسمی", "ghasemi.a")]
    [InlineData("کریمی", "karymi.a")]
    [InlineData("کریمی", "karymi.a")]
    [InlineData("صادقی", "sadeghi.a")]
    [InlineData("صادقی", "sadeghi.a")]
    [InlineData("جعفری", "jafari.a")]
    [InlineData("کاظمی", "kazemi.a")]
    [InlineData("کاظمی", "kazemi.a")]
    [InlineData("مرادی", "moradi.a")]
    [InlineData("مرادی", "moradi.a")]
    [InlineData("آرش", "arash.a")]
    [InlineData("بهار", "bahar.a")]
    [InlineData("مهران", "moheran.a")]
    [InlineData("حسن", "hasan.a")]
    [InlineData("حسن", "hasan.a")]
    [InlineData("شبنم", "shabanam.a")]
    [InlineData("شبنم", "shabanam.a")]
    [InlineData("پرهام", "puraham.a")]
    [InlineData("رحمان", "rahaman.a")]
    [InlineData("ناصری", "naseri.a")]
    [InlineData("ناصری", "naseri.a")]
    [InlineData("زاده", "zadeh.a")]
    [InlineData("زاده", "zadeh.a")]
    [InlineData("پور", "pvar.a")]
    [InlineData("نژاد", "nezhad.a")]
    [InlineData("نژاد", "nezhad.a")]
    [InlineData("نیا", "niya.a")]
    [InlineData("یان", "yan.a")]
    [InlineData("نیک", "niyk.a")]
    [InlineData("خوش", "khvish.a")]
    [InlineData("گل", "gol.a")]
    [InlineData("گلستانی", "golsetani.a")]
    [InlineData("گلستانی", "golsetani.a")]
    [InlineData("علی‌بخش", "alybakhosh.a")]
    [InlineData("بزرگ‌زاده", "bozoragzadeh.a")]
    [InlineData("بزرگ‌زاده", "bozoragzadeh.a")]
    [InlineData("سلطانی", "solatani.a")]
    [InlineData("سلطانی", "solatani.a")]
    [InlineData("خانی", "khani.a")]
    [InlineData("نیک‌فر", "niykfar.a")]
    [InlineData("فرهمند", "farahamaned.a")]
    [InlineData("رستمی", "rosetami.a")]
    [InlineData("رستمی", "rosetami.a")]
    [InlineData("نظامی", "nezami.a")]
    [InlineData("شریفی", "sharyfi.a")]
    [InlineData("قربانی", "ghorabani.a")]
    [InlineData("غفاری", "ghafari.a")]
    [InlineData("مهدخت", "mohadokht.a")]
    [InlineData("تختی", "takhti.a")]
    [InlineData("مختاری", "mokhtari.a")]
    [InlineData("مهران", "moheran.a")]
    [InlineData("قنبری", "ghanabari.a")]
    [InlineData("غلامی", "gholami.a")]
    [InlineData("غلامی", "gholami.a")]
    [InlineData("صفوی", "safavi.a")]
    [InlineData("صفوی", "safavi.a")]
    [InlineData("قاسمی", "ghasemi.a")]
    [InlineData("فرهادی", "farahadi.a")]
    [InlineData("براتی", "barati.a")]
    [InlineData("خادمی", "khadami.a")]
    [InlineData("همدانی", "hamadani.a")]
    [InlineData("محمدی", "mohamadi.a")]
    [InlineData("محمدی", "mohamadi.a")]
    [InlineData("کمالی", "kamali.a")]
    [InlineData("کمالی", "kamali.a")]
    [InlineData("نجفی", "najafi.a")]
    [InlineData("مجیدی", "majyedi.a")]
    [InlineData("مجیدی", "majyedi.a")]
    [InlineData("ترابی", "torabi.a")]
    [InlineData("ترابی", "torabi.a")]
    [InlineData("رحمانی", "rahamani.a")]
    [InlineData("صالحی", "salehi.a")]
    [InlineData("پناهی", "panahi.a")]
    [InlineData("فراهانی", "farahani.a")]
    [InlineData("عنبری", "anabari.a")]
    [InlineData("درویشی", "darvyshi.a")]
    [InlineData("موسوی", "movosavi.a")]
    [InlineData("موسوی", "movosavi.a")]
    [InlineData("انوری", "anvari.a")]
    [InlineData("درویشی", "darvyshi.a")]
    [InlineData("آهنگر", "ahaneger.a")]
    [InlineData("نامدار", "namadar.a")]
    [InlineData("میرحسینی", "myirahaseyani.a")]
    [InlineData("شاه‌حسینی", "shahhaseyani.a")]
    [InlineData("عبداللهی", "abadalalehi.a")]
    [InlineData("دانش‌منش", "daneshamanesh.a")]
    [InlineData("نیک‌کیا", "niykkiya.a")]
    [InlineData("آهنگساز", "ahanegsaz.a")]
    [InlineData("نگهبان", "nghban.a")]
    [InlineData("پذیر", "pazyir.a")]
    [InlineData("سید", "seyed.a")]
    [InlineData("سید", "seyed.a")]
    [InlineData("حاجی", "haji.a")]
    [InlineData("مقدم", "moghadam.a")]
    [InlineData("مقدم", "moghadam.a")]
    [InlineData("مقدم", "moghadam.a")]
    [InlineData("جلالی", "jalali.a")]
    [InlineData("جلالی", "jalali.a")]
    [InlineData("مکتبی", "maktabi.a")]
    [InlineData("مکتبی", "maktabi.a")]
    [InlineData("خدادوست", "khadadovoset.a")]
    [InlineData("دوست‌دار", "dovosetdar.a")]
    [InlineData("پناه", "panah.a")]
    [InlineData("آبادی", "abadi.a")]
    [InlineData("دادگر", "dadager.a")]
    [InlineData("نگار", "negar.a")]
    [InlineData("مهرگان", "moheragan.a")]
    [InlineData("خوش‌نویس", "khvishenvys.a")]
    [InlineData("دادخواه", "dadokhvah.a")]
    [InlineData("ارجمند", "arjomaned.a")]
    public void Generate_ApprovedVowelHintExamples_ReturnsExpectedCurrentOutput(
        string lastName,
        string expected)
    {
        var result = _sut.Generate("علی", lastName);

        Assert.Equal(expected, result);
    }

    // Isolates every dictionary key so the test proves that each hint is actually applied.
    [Theory]
    [InlineData("f", "sh", "a")]
    [InlineData("sh", "m", "a")]
    [InlineData("r", "z", "e")]
    [InlineData("b", "r", "a")]
    [InlineData("s", "m", "e")]
    [InlineData("k", "r", "a")]
    [InlineData("r", "m", "i")]
    [InlineData("s", "d", "a")]
    [InlineData("d", "gh", "e")]
    [InlineData("j", "f", "a")]
    [InlineData("k", "z", "a")]
    [InlineData("z", "m", "e")]
    [InlineData("m", "r", "o")]
    [InlineData("r", "d", "a")]
    [InlineData("r", "sh", "a")]
    [InlineData("b", "h", "a")]
    [InlineData("h", "r", "e")]
    [InlineData("h", "s", "a")]
    [InlineData("s", "n", "a")]
    [InlineData("sh", "b", "a")]
    [InlineData("n", "m", "a")]
    [InlineData("p", "r", "u")]
    [InlineData("r", "h", "a")]
    [InlineData("n", "s", "a")]
    [InlineData("s", "r", "e")]
    [InlineData("z", "d", "a")]
    [InlineData("d", "h", "e")]
    [InlineData("n", "zh", "e")]
    [InlineData("zh", "d", "a")]
    [InlineData("n", "y", "i")]
    [InlineData("y", "n", "a")]
    [InlineData("n", "k", "i")]
    [InlineData("kh", "sh", "o")]
    [InlineData("g", "l", "o")]
    [InlineData("s", "t", "e")]
    [InlineData("t", "n", "a")]
    [InlineData("b", "kh", "a")]
    [InlineData("b", "z", "o")]
    [InlineData("z", "r", "o")]
    [InlineData("s", "l", "o")]
    [InlineData("l", "t", "a")]
    [InlineData("kh", "n", "a")]
    [InlineData("f", "r", "a")]
    [InlineData("n", "d", "e")]
    [InlineData("r", "s", "o")]
    [InlineData("t", "m", "a")]
    [InlineData("n", "z", "e")]
    [InlineData("sh", "r", "a")]
    [InlineData("gh", "r", "o")]
    [InlineData("gh", "f", "a")]
    [InlineData("d", "kh", "o")]
    [InlineData("t", "kh", "a")]
    [InlineData("m", "kh", "o")]
    [InlineData("gh", "n", "a")]
    [InlineData("gh", "l", "o")]
    [InlineData("l", "m", "a")]
    [InlineData("s", "f", "a")]
    [InlineData("f", "v", "a")]
    [InlineData("gh", "s", "a")]
    [InlineData("h", "d", "a")]
    [InlineData("r", "t", "a")]
    [InlineData("kh", "d", "a")]
    [InlineData("m", "d", "a")]
    [InlineData("m", "h", "o")]
    [InlineData("h", "m", "a")]
    [InlineData("k", "m", "a")]
    [InlineData("m", "l", "a")]
    [InlineData("n", "j", "a")]
    [InlineData("m", "j", "a")]
    [InlineData("j", "d", "i")]
    [InlineData("t", "r", "o")]
    [InlineData("r", "b", "a")]
    [InlineData("m", "n", "a")]
    [InlineData("l", "h", "e")]
    [InlineData("p", "n", "a")]
    [InlineData("h", "n", "a")]
    [InlineData("n", "b", "a")]
    [InlineData("d", "r", "a")]
    [InlineData("m", "v", "o")]
    [InlineData("s", "v", "a")]
    [InlineData("v", "r", "a")]
    [InlineData("v", "sh", "i")]
    [InlineData("g", "r", "e")]
    [InlineData("y", "r", "i")]
    [InlineData("sh", "h", "a")]
    [InlineData("b", "d", "a")]
    [InlineData("n", "sh", "e")]
    [InlineData("k", "y", "i")]
    [InlineData("s", "z", "a")]
    [InlineData("b", "n", "a")]
    [InlineData("p", "z", "a")]
    [InlineData("s", "y", "e")]
    [InlineData("y", "d", "e")]
    [InlineData("h", "j", "a")]
    [InlineData("m", "gh", "o")]
    [InlineData("gh", "d", "a")]
    [InlineData("d", "m", "a")]
    [InlineData("j", "l", "a")]
    [InlineData("l", "l", "a")]
    [InlineData("m", "k", "a")]
    [InlineData("t", "b", "a")]
    [InlineData("d", "v", "o")]
    [InlineData("v", "s", "o")]
    [InlineData("n", "h", "a")]
    [InlineData("d", "g", "a")]
    [InlineData("n", "g", "e")]
    [InlineData("r", "g", "a")]
    [InlineData("sh", "n", "e")]
    [InlineData("kh", "h", "a")]
    [InlineData("j", "m", "o")]
    public void Generate_EachVowelHint_InsertsItsConfiguredVowel(
        string firstConsonant,
        string secondConsonant,
        string expectedVowel)
    {
        var lastName = $"{firstConsonant}{secondConsonant}a";
        var result = _sut.Generate("علی", lastName);

        Assert.Equal($"{firstConsonant}{expectedVowel}{secondConsonant}a.a", result);
    }

}
