using System.Globalization;
using System.Text;
using SinaHRM.Application.Identity.Interfaces;

namespace SinaHRM.Infrastracture.Identity;

/// <summary>
/// Deterministic character-based transliteration for generating ASCII usernames.
/// This is an identifier transliterator, not a linguistic pronunciation engine.
/// </summary>
public sealed class PersianUserNameGenerator : IPersianUserNameGenerator
{
    public string? Generate(string? firstName, string? lastName)
    {
        var firstPart = Transliterate(firstName);
        var lastPart = Transliterate(lastName);

        if (firstPart.Length == 0 || lastPart.Length == 0)
        {
            return null;
        }

        return $"{lastPart}.{firstPart[0]}";
    }

    private static string Transliterate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var normalized = value
            .Normalize(NormalizationForm.FormKC)
            .Replace('\u064A', '\u06CC')
            .Replace('\u0649', '\u06CC')
            .Replace('\u0643', '\u06A9');

        var result = new StringBuilder(normalized.Length * 2);

        foreach (var character in normalized)
        {
            if (char.GetUnicodeCategory(character) is
                UnicodeCategory.NonSpacingMark or
                UnicodeCategory.SpacingCombiningMark or
                UnicodeCategory.EnclosingMark)
            {
                continue;
            }

            if (character is >= 'A' and <= 'Z')
            {
                result.Append(char.ToLowerInvariant(character));
                continue;
            }

            if (character is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                result.Append(character);
                continue;
            }

            result.Append(character switch
            {
                'ا' or 'آ' or 'أ' or 'إ' or 'ٱ' => "a",
                'ب' => "b",
                'پ' => "p",
                'ت' or 'ط' => "t",
                'ث' or 'س' or 'ص' => "s",
                'ج' => "j",
                'چ' => "ch",
                'ح' or 'ه' or 'ة' => "h",
                'خ' => "kh",
                'د' => "d",
                'ذ' or 'ز' or 'ض' or 'ظ' => "z",
                'ر' => "r",
                'ژ' => "zh",
                'ش' => "sh",
                'ع' => "a",
                'غ' => "gh",
                'ف' => "f",
                'ق' => "gh",
                'ک' => "k",
                'گ' => "g",
                'ل' => "l",
                'م' => "m",
                'ن' => "n",
                'و' or 'ؤ' => "v",
                'ی' or 'ئ' => "y",
                'ء' => string.Empty,
                _ => string.Empty
            });
        }

        return result.ToString().ToLowerInvariant();
    }
}
