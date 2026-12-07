// SPDX-License-Identifier: GPL-2.0-or-later

namespace Weims.Core;

/// <summary>The languages of Manager's interface and of the texts Core gives it.</summary>
public enum Language { English, Chinese, Japanese }

public static class Text
{
    /// <summary>The language texts are given in. English unless Manager chose another.</summary>
    public static Language Current { get; set; } = Language.English;
    /// <summary>Whether the language is Chinese; setting it chooses Chinese, or English.</summary>
    public static bool Chinese { get => Current == Language.Chinese; set => Current = value ? Language.Chinese : Language.English; }
    /// <summary>The text in the current language. Every text is given in all three, so none falls back unseen.</summary>
    public static string Get(string chinese, string english, string japanese) => Current switch
    {
        Language.Chinese => chinese,
        Language.Japanese => japanese,
        _ => english,
    };
    /// <summary>The language a settings value names: "zh-CN", "ja", or anything else for English.</summary>
    public static Language Parse(string? code) => code?.Trim() switch
    {
        "zh-CN" => Language.Chinese,
        "ja" => Language.Japanese,
        _ => Language.English,
    };
    /// <summary>The settings value of <paramref name="language"/>, as language.txt keeps it.</summary>
    public static string Code(Language language) => language switch
    {
        Language.Chinese => "zh-CN",
        Language.Japanese => "ja",
        _ => "en",
    };
}
