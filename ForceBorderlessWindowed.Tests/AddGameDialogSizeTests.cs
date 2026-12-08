using ForceBorderlessWindowed.Views;

namespace ForceBorderlessWindowed.Tests;

/// <summary>How tall the program list of the "Add a game" dialog gets on a small work area.</summary>
public class AddGameDialogSizeTests
{
    [Theory]
    [InlineData(1000, 250, 320)]   // plenty of room: the normal height
    [InlineData(600, 250, 320)]    // 570 usable - 250 = exactly the normal height
    [InlineData(500, 250, 225)]    // the list gives way, the buttons stay on screen
    [InlineData(200, 250, 120)]    // never smaller than a few rows
    public void ListHeightFor_CutsTheListToWhatIsLeft_ButNotBelowAFewRows(double workAreaHeight, double restOfTheDialog, double expected) =>
        Assert.Equal(expected, AddGameDialog.ListHeightFor(workAreaHeight, restOfTheDialog), precision: 3);
}
