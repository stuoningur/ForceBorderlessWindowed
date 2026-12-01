using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Services;
using ForceBorderlessWindowed.ViewModels;

namespace ForceBorderlessWindowed.Tests;

public class DiagnosticReportTests
{
    [Fact]
    public void Report_HasVersionDisplaysGamesAndRefusedHotkeys_ButNoPathsOrTitles()
    {
        var text = DiagnosticReport.Build(
            "1.2.3", "10.0.26300", elevated: false, language: "de", paused: true,
            [new DisplayInfo("id", "Dell", 1, new MonitorBounds(0, 0, 2560, 1440), IsPrimary: true)],
            [("game.exe", true, GameWindowStatus.Borderless), ("old.exe", false, null)],
            [HotkeyAction.TogglePause]);

        Assert.Contains("Force Borderless Windowed 1.2.3", text);
        Assert.Contains("Detection: paused", text);
        Assert.Contains("1: 2560x1440 at 0,0 (primary)", text);
        Assert.Contains("game.exe: on, Borderless", text);
        Assert.Contains("old.exe: off, not running", text);
        Assert.Contains("Hotkeys Windows refused: TogglePause", text);
        Assert.DoesNotContain("Dell", text);   // a monitor name is no help and may say more than needed
        Assert.DoesNotContain("\\", text);
    }

    [Fact]
    public void Report_WithoutRefusedHotkeys_SaysNone() =>
        Assert.Contains("refused: none", DiagnosticReport.Build("1", "10", false, null, false, [], [], []));
}
