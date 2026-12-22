using System.Globalization;
using System.Text;
using SinaHRM.Application.Identity.Interfaces;

namespace SinaHRM.Infrastracture.Identity;

/// <summary>
/// Generates readable ASCII usernames from Persian or Latin names.
/// Persian short vowels are not written consistently, so vowel restoration
/// uses deterministic phonetic heuristics rather than claiming exact pronunciation.
/// </summary>
public sealed class PersianUserNameGenerator : IPersianUserNameGenerator
{
    private static readonly IReadOnlyDictionary<(string First, string Second), string> VowelHints =
        new Dictionary<(string First, string Second), string>
        {
            [("f", "sh")] = "a",
            [("sh", "m")] = "a",
            [("r", "z")] = "e",
            [("b", "r")] = "a",
            [("s", "m")] = "e",
            [("k", "r")] = "a",
            [("r", "m")] = "i",
            [("s", "d")] = "a",
            [("d", "gh")] = "e",
            [("j", "f")] = "a",
            [("k", "z")] = "a",
            [("z", "m")] = "e",
            [("m", "r")] = "o",
            [("r", "d")] = "a",
            [("r", "sh")] = "a",
            [("b", "h")] = "a",
            [("h", "r")] = "e",
            [("h", "s")] = "a",
            [("s", "n")] = "a",
            [("sh", "b")] = "a",
            [("n", "m")] = "a",
            [("p", "r")] = "u",
            [("r", "h")] = "a",
            [("n", "s")] = "a",
            [("s", "r")] = "e",
            [("z", "d")] = "a",
            [("d", "h")] = "e",
            [("n", "zh")] = "e",
            [("zh", "d")] = "a",
            [("n", "y")] = "i",
            [("y", "n")] = "a",
            [("n", "k")] = "i",
            [("kh", "sh")] = "o",
            [("g", "l")] = "o",
            [("s", "t")] = "e",
            [("t", "n")] = "a",
            [("b", "kh")] = "a",
            [("b", "z")] = "o",
            [("z", "r")] = "o",
            [("s", "l")] = "o",
            [("l", "t")] = "a",
            [("kh", "n")] = "a",
            [("f", "r")] = "a",
            [("n", "d")] = "e",
            [("r", "s")] = "o",
            [("t", "m")] = "a",
            [("n", "z")] = "e",
            [("sh", "r")] = "a",
            [("gh", "r")] = "o",
            [("gh", "f")] = "a",
            [("d", "kh")] = "o",
            [("t", "kh")] = "a",
            [("m", "kh")] = "o",
            [("gh", "n")] = "a",
            [("gh", "l")] = "o",
            [("l", "m")] = "a",
            [("s", "f")] = "a",
            [("f", "v")] = "a",
            [("gh", "s")] = "a",
            [("h", "d")] = "a",
            [("r", "t")] = "a",
            [("kh", "d")] = "a",
            [("m", "d")] = "a",
            [("m", "h")] = "o",
            [("h", "m")] = "a",
            [("k", "m")] = "a",
            [("m", "l")] = "a",
            [("n", "j")] = "a",
            [("m", "j")] = "a",
            [("j", "d")] = "i",
            [("t", "r")] = "o",
            [("r", "b")] = "a",
            [("m", "n")] = "a",
            [("l", "h")] = "e",
            [("p", "n")] = "a",
            [("h", "n")] = "a",
            [("n", "b")] = "a",
            [("d", "r")] = "a",
            [("m", "v")] = "o",
            [("s", "v")] = "a",
            [("v", "r")] = "a",
            [("v", "sh")] = "i",
            [("g", "r")] = "e",
            [("y", "r")] = "i",
            [("sh", "h")] = "a",
            [("b", "d")] = "a",
            [("n", "sh")] = "e",
            [("k", "y")] = "i",
            [("s", "z")] = "a",
            [("b", "n")] = "a",
            [("p", "z")] = "a",
            [("s", "y")] = "e",
            [("y", "d")] = "e",
            [("h", "j")] = "a",
            [("m", "gh")] = "o",
            [("gh", "d")] = "a",
            [("d", "m")] = "a",
            [("j", "l")] = "a",
            [("l", "l")] = "a",
            [("m", "k")] = "a",
            [("t", "b")] = "a",
            [("d", "v")] = "o",
            [("v", "s")] = "o",
            [("n", "h")] = "a",
            [("d", "g")] = "a",
            [("n", "g")] = "e",
            [("r", "g")] = "a",
            [("sh", "n")] = "e",
            [("kh", "h")] = "a",
            [("j", "m")] = "o",
        };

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

        var raw = new StringBuilder(normalized.Length * 2);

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
                raw.Append(char.ToLowerInvariant(character));
                continue;
            }

            if (character is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                raw.Append(character);
                continue;
            }

            raw.Append(character switch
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

        return RestoreShortVowels(raw.ToString());
    }

    private static string RestoreShortVowels(string value)
    {
        if (value.Length == 0)
        {
            return value;
        }

        // Persian family-name ending -ایی is commonly rendered as -aei.
        if (value.EndsWith("yy", StringComparison.Ordinal))
        {
            value = value[..^2] + "ei";
        }
        // A final Persian Yeh normally represents the vowel sound "i".
        else if (value.EndsWith('y'))
        {
            value = value[..^1] + "i";
        }

        var phonemes = Tokenize(value);
        var result = new StringBuilder(value.Length + 4);

        for (var index = 0; index < phonemes.Count; index++)
        {
            result.Append(phonemes[index]);

            if (index == phonemes.Count - 1 ||
                !IsConsonant(phonemes[index]) ||
                !IsConsonant(phonemes[index + 1]))
            {
                continue;
            }

            if (VowelHints.TryGetValue(
                    (phonemes[index], phonemes[index + 1]),
                    out var vowel))
            {
                result.Append(vowel);
            }
        }

        return result.ToString();
    }

    private static List<string> Tokenize(string value)
    {
        var result = new List<string>(value.Length);

        for (var index = 0; index < value.Length; index++)
        {
            if (index + 1 < value.Length &&
                value.AsSpan(index, 2).SequenceEqual("sh"))
            {
                result.Add("sh");
                index++;
                continue;
            }

            if (index + 1 < value.Length &&
                (value.AsSpan(index, 2).SequenceEqual("ch") ||
                 value.AsSpan(index, 2).SequenceEqual("kh") ||
                 value.AsSpan(index, 2).SequenceEqual("zh") ||
                 value.AsSpan(index, 2).SequenceEqual("gh")))
            {
                result.Add(value.Substring(index, 2));
                index++;
                continue;
            }

            result.Add(value[index].ToString());
        }

        return result;
    }

    private static bool IsConsonant(string phoneme) =>
        phoneme is not ("a" or "e" or "i" or "o" or "u" or "0" or "1" or "2" or
            "3" or "4" or "5" or "6" or "7" or "8" or "9");
}
