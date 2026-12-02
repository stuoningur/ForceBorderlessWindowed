using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

using ForceBorderlessWindowed.Views;

namespace ForceBorderlessWindowed.Tests;

/// <summary>The helpers that keep a window and a submenu inside the screen.</summary>
public class WindowSizingTests
{
    [Fact]
    public void Fit_CutsAWindowThatIsWiderThanTheMonitor_AndLeavesASmallOneAlone()
    {
        Assert.Equal(1216, OwnerWorkArea.Fit(1300, 1280));   // 1920 px at 150 %: the inspector's default width
        Assert.Equal(1000, OwnerWorkArea.Fit(1000, 1280));
    }

    [Fact]
    public void ScaleConverter_MultipliesByTheParameter_WithAPointInAnyCulture()
    {
        var german = CultureInfo.GetCultureInfo("de-DE");

        Assert.Equal(750.0, ScaleConverter.Instance.Convert(1000.0, typeof(double), "0.75", german));
        Assert.Equal(Binding.DoNothing, ScaleConverter.Instance.Convert("x", typeof(double), "0.75", german));
        Assert.Equal(Binding.DoNothing, ScaleConverter.Instance.Convert(1000.0, typeof(double), null, german));
    }

    [Fact]
    public void IsLightBackground_ContrastTheme_FollowsTheWindowColor()
    {
        Assert.True(TitleBarIcon.IsLightBackground(ShownTheme.HighContrast, Colors.White));
        Assert.False(TitleBarIcon.IsLightBackground(ShownTheme.HighContrast, Colors.Black));
        Assert.True(TitleBarIcon.IsLightBackground(ShownTheme.Light, Colors.Black));
        Assert.False(TitleBarIcon.IsLightBackground(ShownTheme.Dark, Colors.White));
    }
}
