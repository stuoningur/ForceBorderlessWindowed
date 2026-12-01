using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.ViewModels;

namespace ForceBorderlessWindowed.Tests;

/// <summary>The pure parts of the placement editor: typed numbers, fit errors, summary texts and the display list.</summary>
public class PlacementHelpersTests
{
    private static readonly MonitorBounds FullHd = new(0, 0, 1920, 1080);

    // ---- PlacementInput ----

    [Fact]
    public void Parse_ValidNumber_IsHandedOver_WithoutAnError()
    {
        var number = 0;

        var error = PlacementInput.Parse("1920", minimum: 1, v => number = v);

        Assert.Null(error);
        Assert.Equal(1920, number);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("12.5")]
    [InlineData("0")]                 // below the minimum of 1
    [InlineData("-5")]
    [InlineData("99999999999999")]    // a number, but too big: not "not a number"
    public void Parse_InvalidText_GivesAnError_AndKeepsTheOldNumber(string text)
    {
        var number = 42;

        var error = PlacementInput.Parse(text, minimum: 1, v => number = v);

        Assert.NotNull(error);
        Assert.Equal(42, number);
    }

    [Fact]
    public void Parse_Zero_IsFineWhereZeroIsAllowed()
    {
        var number = -1;

        Assert.Null(PlacementInput.Parse("0", minimum: 0, v => number = v));
        Assert.Equal(0, number);
    }

    [Theory]
    [InlineData(" 1920", 1920, " 1920")]   // already means this number: as typed
    [InlineData("1920", 1280, "1280")]     // another number: formatted
    [InlineData("abc", 7, "7")]
    public void Sync_KeepsWhatWasTypedWhileItMeansTheNumber(string text, int value, string expected)
    {
        Assert.Equal(expected, PlacementInput.Sync(text, value));
    }

    // ---- PlacementFit ----

    [Fact]
    public void Fit_ValuesThatFit_HaveNoErrors()
    {
        var errors = PlacementFit.Errors(1280, 720, 100, usesOffset: true, true, true, true, FullHd);

        Assert.Equal((null, null, null, null), errors);
        Assert.False(PlacementFit.DoesNotFit(1280, 720, 100, usesOffset: true, FullHd));
    }

    [Fact]
    public void Fit_TooWide_ErrorsOnTheWidth_NotOnTheOffset()
    {
        var errors = PlacementFit.Errors(2000, 720, 100, usesOffset: true, true, true, true, FullHd);

        Assert.NotNull(errors.Width);
        Assert.Null(errors.Height);
        Assert.Null(errors.OffsetX);   // no offset would help: only the width is reported
    }

    [Fact]
    public void Fit_TooFarRight_ErrorsOnTheOffset_OnlyWithAnExactOffset()
    {
        var withOffset = PlacementFit.Errors(1280, 720, 800, usesOffset: true, true, true, true, FullHd);
        var withAnchor = PlacementFit.Errors(1280, 720, 800, usesOffset: false, true, true, true, FullHd);

        Assert.NotNull(withOffset.OffsetX);
        Assert.Null(withAnchor.OffsetX);
        Assert.True(PlacementFit.DoesNotFit(1280, 720, 800, usesOffset: true, FullHd));
        Assert.False(PlacementFit.DoesNotFit(1280, 720, 800, usesOffset: false, FullHd));
    }

    [Fact]
    public void Fit_AFieldWithATypingError_IsNotAlsoAFitError()
    {
        // The width text isn't a number: its number is stale, so it must not be reported as too large as well
        var errors = PlacementFit.Errors(5000, 5000, 0, usesOffset: true, widthIsNumber: false, heightIsNumber: false, offsetIsNumber: true, FullHd);

        Assert.Equal((null, null, null, null), errors);
    }

    // ---- PlacementSummary ----

    private static readonly AspectRatioOption Wide = new(AspectRatio.Widescreen16x9, "16:9 (Widescreen)", "16:9");

    [Fact]
    public void Summary_UseDefault_HasNoTextOfItsOwn()
    {
        Assert.Null(PlacementSummary.Describe(PlacementChoice.UseDefault, Wide, null, 0, 0, 0, HorizontalAnchor.Center, VerticalAnchor.Center));
    }

    [Fact]
    public void Summary_Automatic_NamesTheRatioAndTheSize_AndIsEmptyUntilTheSizeIsKnown()
    {
        var known = PlacementSummary.Describe(PlacementChoice.Automatic, Wide, new WindowPlacement(2560, 1440, 0), 0, 0, 0,
            HorizontalAnchor.Left, VerticalAnchor.Center);
        var unknown = PlacementSummary.Describe(PlacementChoice.Automatic, Wide, null, 0, 0, 0, HorizontalAnchor.Left, VerticalAnchor.Center);

        Assert.Contains("16:9", known);
        Assert.Contains("2560", known);
        Assert.Contains("1440", known);
        Assert.Equal("", unknown);
    }

    [Fact]
    public void Summary_Custom_NamesTheTypedSize()
    {
        var text = PlacementSummary.Describe(PlacementChoice.Custom, Wide, null, 1280, 720, 100, HorizontalAnchor.Offset, VerticalAnchor.Center);

        Assert.Contains("1280", text);
        Assert.Contains("720", text);
        Assert.Contains("100", text);   // the exact offset
    }

    [Fact]
    public void Position_CenteredVertically_IsOnlyTheHorizontalPart_OtherwiseAList()
    {
        var centered = PlacementSummary.PositionText(HorizontalAnchor.Left, VerticalAnchor.Center, 0);
        var top = PlacementSummary.PositionText(HorizontalAnchor.Left, VerticalAnchor.Top, 0);

        Assert.DoesNotContain(",", centered);
        Assert.StartsWith(centered + ", ", top);
        Assert.NotEqual(PlacementSummary.PositionText(HorizontalAnchor.Left, VerticalAnchor.Center, 0),
            PlacementSummary.PositionText(HorizontalAnchor.Right, VerticalAnchor.Center, 0));
    }

    [Fact]
    public void WithDisplay_AddsTheDisplay_OrLeavesThePlacement()
    {
        var display = new DisplayOption(DisplayTarget.Specific, "a", "Dell", "Display 1: Dell", "Dell");

        Assert.Contains("Dell", PlacementSummary.WithDisplay("centered", display));
        Assert.Contains("centered", PlacementSummary.WithDisplay("centered", display));
        Assert.Equal("centered", PlacementSummary.WithDisplay("centered", null));
    }

    // ---- PlacementDisplayOptions ----

    private static readonly DisplayInfo First = new("id-1", "Monitor 1", 1, new MonitorBounds(0, 0, 3440, 1440), IsPrimary: true);
    private static readonly DisplayInfo Second = new("id-2", "Monitor 2", 2, new MonitorBounds(3440, 0, 1920, 1080), IsPrimary: false);

    [Fact]
    public void Options_ArePrimary_Current_ThenEveryDisplay()
    {
        var options = PlacementDisplayOptions.Build([First, Second], (DisplayTarget.Primary, null, null));

        Assert.Equal(
            [DisplayTarget.Primary, DisplayTarget.Current, DisplayTarget.Specific, DisplayTarget.Specific],
            options.Select(o => o.Target));
        Assert.Equal(["id-1", "id-2"], options.Where(o => o.Target == DisplayTarget.Specific).Select(o => o.Id));
    }

    [Fact]
    public void Options_ASavedDisplayThatIsNotConnected_StaysSelectable()
    {
        var options = PlacementDisplayOptions.Build([First], (DisplayTarget.Specific, "id-9", "Old monitor"));

        var kept = Assert.Single(options, o => o.Id == "id-9");
        Assert.Equal(DisplayTarget.Specific, kept.Target);
        Assert.Contains("Old monitor", kept.Label);
    }

    [Fact]
    public void Options_ASavedDisplayThatIsConnected_IsNotAddedTwice()
    {
        var options = PlacementDisplayOptions.Build([First, Second], (DisplayTarget.Specific, "ID-2", "Monitor 2"));   // other case

        Assert.Single(options, o => o.Id is "id-2" or "ID-2");
    }

    [Fact]
    public void Largest_IsTheWidestAndTheTallestCombined_OrTheFallback()
    {
        Assert.Equal(new MonitorBounds(0, 0, 3440, 1440), PlacementDisplayOptions.Largest([First, Second], FullHd));
        Assert.Equal(FullHd, PlacementDisplayOptions.Largest([], FullHd));
    }
}
