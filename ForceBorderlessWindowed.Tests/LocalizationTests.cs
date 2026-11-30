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
    [InlineData("Force Borderless Windowed\n1 game borderless")]
    [InlineData("Force Borderless Windowed (administrator)\n3 games borderless\n2 games without a frame\n1 game waiting\n4 games with a problem, see the settings")]
    public void ToolTip_NeverExceedsWhatWindowsShows(string text)
    {
        var fitted = TrayIconViewModel.FitToolTip(text);

        Assert.True(fitted.Length <= TrayIconViewModel.MaxToolTipLength);
        Assert.StartsWith(text.Split('\n')[0], fitted);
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
}
