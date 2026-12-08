using System.Collections;
using System.Globalization;
using System.Text.RegularExpressions;

using ForceBorderlessWindowed.Resources;
using ForceBorderlessWindowed.ViewModels;

namespace ForceBorderlessWindowed.Tests;

/// <summary>Both languages stay in step: same keys, same placeholders; and the limits the texts must respect.</summary>
public partial class LocalizationTests
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de");

    [GeneratedRegex(@"\{\d+(?:[:,][^}]*)?\}")]
    private static partial Regex Placeholder();

    private static Dictionary<string, string> Load(CultureInfo culture)
    {
        // tryParents: false = only what the culture's own file holds (null culture = the English neutral file)
        var set = Strings.ResourceManager.GetResourceSet(culture, createIfNotExists: true, tryParents: false)
            ?? throw new InvalidOperationException($"No resources for {culture}");
        return set.Cast<DictionaryEntry>()
            .Where(e => e.Value is string)
            .ToDictionary(e => (string)e.Key, e => (string)e.Value!);
    }

    private static Dictionary<string, string> English() => Load(CultureInfo.InvariantCulture);

    [Fact]
    public void German_HasExactlyTheKeysOfEnglish()
    {
        var english = English().Keys.ToHashSet();
        var german = Load(German).Keys.ToHashSet();

        Assert.Empty(english.Except(german));
        Assert.Empty(german.Except(english));
    }

    [Fact]
    public void German_UsesTheSamePlaceholdersAsEnglish()
    {
        var german = Load(German);
        var mismatches = new List<string>();

        foreach (var (key, value) in English())
        {
            if (!german.TryGetValue(key, out var translated))
            {
                continue;
            }

            var expected = Placeholder().Matches(value).Select(m => m.Value).Order().ToList();
            var actual = Placeholder().Matches(translated).Select(m => m.Value).Order().ToList();
            if (!expected.SequenceEqual(actual))
            {
                mismatches.Add(key);
            }
        }

        Assert.Empty(mismatches);
    }

    [Fact]
    public void German_SaysRandlos_NotRahmenlos()
    {
        var offenders = Load(German).Where(e => e.Value.Contains("rahmenlos", StringComparison.OrdinalIgnoreCase)).Select(e => e.Key);

        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData("mittig")]
    [InlineData("UAC-Abfrage")]
    public void German_UsesTheStandardTerm_NotTheLooseOne(string loose)
    {
        var offenders = Load(German).Where(e => e.Value.Contains(loose, StringComparison.OrdinalIgnoreCase)).Select(e => e.Key);

        Assert.Empty(offenders);
    }

    [Fact]
    public void English_UsesTypographicApostrophesAndQuotes()
    {
        var offenders = English().Where(e => e.Value.Contains('\'') || e.Value.Contains('"')).Select(e => e.Key);

        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData("Force Borderless Windowed\n1 game borderless")]
    [InlineData("Force Borderless Windowed (administrator)\n3 games borderless\n2 games without a frame\n1 game waiting\n4 games with a problem, see the settings")]
    public void ToolTip_NeverExceedsWhatWindowsShows(string text)
    {
        var fitted = TrayIconViewModel.FitToolTip(text);

        Assert.True(fitted.Length <= TrayIconViewModel.MaxToolTipLength);
        Assert.StartsWith(text.Split('\n')[0], fitted);
    }

    [Fact]
    public void German_UsesTypographicQuotes()
    {
        var offenders = Load(German).Where(e => e.Value.Contains('\'') || e.Value.Contains('"')).Select(e => e.Key);

        Assert.Empty(offenders);
    }

    [Fact]
    public void Texts_WithBraces_ParseAsFormatStrings_InBothLanguages()
    {
        // A stray brace or a broken placeholder would throw when the text is formatted, in front of the user
        var broken = new List<string>();
        foreach (var (language, texts) in new[] { ("en", English()), ("de", Load(German)) })
        {
            foreach (var (key, value) in texts.Where(e => e.Value.Contains('{') || e.Value.Contains('}')))
            {
                try
                {
                    _ = System.Text.CompositeFormat.Parse(value);
                }
                catch (FormatException)
                {
                    broken.Add($"{language}:{key}");
                }
            }
        }

        Assert.Empty(broken);
    }

    [Fact]
    public void German_HasAnAccessKey_ExactlyWhereEnglishHasOne()
    {
        var german = Load(German);
        var offenders = English()
            .Where(e => german.TryGetValue(e.Key, out var translated) && AccessKey().IsMatch(e.Value) != AccessKey().IsMatch(translated))
            .Select(e => e.Key);

        Assert.Empty(offenders);
    }

    [Fact]
    public void AccessKeyGroups_NameOnlyKeysThatExist()
    {
        var english = English();
        var missing = AccessKeyGroups.SelectMany(row => row.Data.Item2).Where(key => !english.ContainsKey(key)).Distinct().ToList();

        Assert.Empty(missing);
    }

    [Fact]
    public void ToolTip_DropsTheFirstStatusLinesFirst_AndKeepsTheLastOnes()
    {
        var text = "Force Borderless Windowed (administrator)\n"
            + new string('a', 40) + "\n" + new string('b', 40) + "\n" + new string('c', 30);

        var fitted = TrayIconViewModel.FitToolTip(text);

        Assert.DoesNotContain("aaa", fitted);
        Assert.EndsWith(new string('c', 30), fitted);
    }

    // Texts that are on screen together, so their access keys (_X) must differ. The General and Games tabs include the
    // placement editor and the footer; the dialogs and tray menu levels are checked on their own.
    private static readonly string[] PlacementKeys =
        ["Placement_Width", "Placement_Height", "Placement_OffsetX", "Placement_OffsetY", "Placement_Display_Label", "Placement_AspectRatio_Label"];
    private static readonly string[] FooterKeys = ["Settings_SaveAndApply"];

    private static readonly string[] GeneralOwnKeys =
        ["Settings_Language_Label", "Settings_Theme_Label", "Settings_StartWithWindows", "Settings_StartAsAdmin"];

    private static readonly string[] GamesOwnKeys =
    [
        "Games_AddMenu", "Games_Remove", "Games_DisplayName", "Games_ExecutableName", "Games_Browse",
        "Games_MatchExecutablePath", "Games_WindowTitleContains", "Games_UseCurrentTitle", "Games_UseCurrentClass",
        "Games_WindowClass",
    ];

    public static TheoryData<string, string[]> AccessKeyGroups => new()
    {
        { "General tab", [.. GeneralOwnKeys, .. PlacementKeys, .. FooterKeys] },
        { "Games tab", [.. GamesOwnKeys, .. PlacementKeys, .. FooterKeys] },
        { "Hotkeys tab", [.. FooterKeys] },
        { "Add game dialog", ["Games_Add_Search", "Games_Add_Confirm", "Games_AddFromFile", "Games_AddManually", "Common_Cancel"] },
        { "Unsaved changes dialog", ["Common_Save", "Common_DontSave", "Common_Cancel"] },
        { "Reset dialog", ["Settings_Reset_Confirm_Primary", "Common_Cancel"] },
        { "Remove all dialog", ["Games_RemoveAll_Confirm_Primary", "Common_Cancel"] },
        { "Tray menu", ["Tray_Settings", "Tray_Games", "Tray_PauseDetection", "Tray_ReapplyNow", "Tray_GameSettings", "Tray_ShowDetails", "Tray_Troubleshooting", "Tray_Exit"] },
        { "Tray troubleshooting menu", ["Tray_OpenLogFolder", "Tray_OpenSettingsFolder"] },
    };

    [GeneratedRegex("(?<!_)_(?!_)(\\S)")]
    private static partial Regex AccessKey();

    [Fact]
    public void AccessKeys_EveryTextWithOne_IsInAGroupAbove()
    {
        // A new mnemonic that nobody put into a group would otherwise never be checked for collisions
        var grouped = AccessKeyGroups.SelectMany(row => row.Data.Item2).ToHashSet();
        var missing = new[] { English(), Load(German) }
            .SelectMany(texts => texts.Where(e => AccessKey().IsMatch(e.Value)).Select(e => e.Key))
            .Where(key => !grouped.Contains(key))
            .Distinct()
            .Order()
            .ToList();

        Assert.True(missing.Count == 0, $"Texts with an access key that no group checks: {string.Join(", ", missing)}");
    }

    [Theory]
    [MemberData(nameof(AccessKeyGroups))]
    public void AccessKeys_OnScreenTogether_AreUnique_InBothLanguages(string group, string[] keys)
    {
        foreach (var texts in new[] { English(), Load(German) })
        {
            var used = keys
                .Where(texts.ContainsKey)
                .Select(key => (Key: key, Letter: AccessKey().Match(texts[key]) is { Success: true } m ? char.ToUpperInvariant(m.Groups[1].Value[0]) : (char?)null))
                .Where(item => item.Letter is not null)
                .GroupBy(item => item.Letter)
                .Where(g => g.Count() > 1)
                .Select(g => $"{g.Key}: {string.Join(", ", g.Select(item => item.Key))}")
                .ToList();

            Assert.True(used.Count == 0, $"{group} has access keys used twice: {string.Join("; ", used)}");
        }
    }
}
