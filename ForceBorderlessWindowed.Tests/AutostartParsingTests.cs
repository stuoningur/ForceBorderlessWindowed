using ForceBorderlessWindowed.Services;

namespace ForceBorderlessWindowed.Tests;

/// <summary>Reading the Run key entry and Task Manager's "disabled" flag (see AutostartService).</summary>
public class AutostartParsingTests
{
    [Theory]
    [InlineData(@"""C:\Program Files\App\app.exe"" --autostart", @"C:\Program Files\App\app.exe")]
    [InlineData(@"""C:\Program Files\App\app.exe""", @"C:\Program Files\App\app.exe")]
    [InlineData(@"  ""C:\Apps\app.exe"" --autostart  ", @"C:\Apps\app.exe")]
    [InlineData(@"C:\Apps\app.exe --autostart", @"C:\Apps\app.exe")]
    [InlineData(@"C:\Apps\app.exe", @"C:\Apps\app.exe")]
    [InlineData(@"""C:\Apps\unclosed.exe", @"C:\Apps\unclosed.exe")]   // hand-edited: the quote is never closed
    public void GetCommandPath_TakesTheQuotedPart_OrUpToTheFirstSpace(string command, string expected) =>
        Assert.Equal(expected, AutostartService.GetCommandPath(command));

    [Fact]
    public void BuildRunKeyCommand_NormalMode_QuotesTheExe_AndAddsTheSignInArgument() =>
        Assert.Equal(@"""C:\Apps\app.exe"" --autostart", AutostartService.BuildRunKeyCommand(@"C:\Apps\app.exe", []));

    [Fact]
    public void BuildRunKeyCommand_PortableFolderFromTheCommandLine_IsKeptForTheNextSignIn()
    {
        var command = AutostartService.BuildRunKeyCommand(@"C:\Apps\app.exe", ["--data-dir", @"E:\My Data"]);

        Assert.Equal(@"""C:\Apps\app.exe"" --autostart --data-dir ""E:\My Data""", command);
        Assert.Equal(@"C:\Apps\app.exe", AutostartService.GetCommandPath(command));   // still found as this app's entry
    }

    [Fact]
    public void BuildRunKeyCommand_PortableDriveRoot_EscapesTheBackslashBeforeTheClosingQuote()
    {
        var command = AutostartService.BuildRunKeyCommand(@"C:\Apps\app.exe", ["--data-dir", @"D:\"]);

        // Windows reads two backslashes and a quote as one backslash and a closing quote; one backslash and a quote would be a quote character in the folder
        Assert.Equal(@"""C:\Apps\app.exe"" --autostart --data-dir ""D:\\""", command);
    }

    [Fact]
    public void NeedsRunKeyUpgrade_WhenTheEntryHasAnotherPortableFolder_IsTrue() =>
        Assert.True(AutostartService.NeedsRunKeyUpgrade(@"""C:\Apps\app.exe"" --autostart --data-dir ""E:\Old""", ["--data-dir", @"E:\Data"]));

    [Fact]
    public void NeedsRunKeyUpgrade_WhenTheEntryHasThePortableFolderInOtherCase_IsFalse() =>
        Assert.False(AutostartService.NeedsRunKeyUpgrade(@"""C:\Apps\app.exe"" --autostart --data-dir ""e:\data""", ["--data-dir", @"E:\Data"]));

    [Theory]
    [InlineData(@"""C:\Apps\app.exe"" --autostart", false, false)]
    [InlineData(@"""C:\Apps\app.exe""", false, true)]   // an older version's entry
    [InlineData(@"""C:\Apps\app.exe"" --autostart", true, true)]   // portable folder asked for, the entry doesn't carry it
    [InlineData(@"""C:\Apps\app.exe"" --autostart --data-dir ""E:\Data""", true, false)]
    [InlineData(@"""C:\Apps\app.exe"" --autostart --data-dir ""E:\Data""", false, false)]   // hand-edited: left alone
    public void NeedsRunKeyUpgrade_OnlyWhenTheSignInArgumentOrThePortableFolderIsMissing(string command, bool portableFolder, bool expected)
    {
        IReadOnlyList<string> portable = portableFolder ? ["--data-dir", @"E:\Data"] : [];

        Assert.Equal(expected, AutostartService.NeedsRunKeyUpgrade(command, portable));
    }

    [Theory]
    [InlineData(new byte[] { 0x02, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 0x06, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 0x03, 0, 0, 0 }, true)]
    [InlineData(new byte[] { 0x07, 0, 0, 0 }, true)]
    [InlineData(new byte[0], false)]
    public void IsDisabledFlag_ReadsTheFirstByte(byte[] value, bool disabled) =>
        Assert.Equal(disabled, AutostartService.IsDisabledFlag(value));

    [Fact]
    public void IsDisabledFlag_MissingOrNotBinary_IsNotDisabled()
    {
        Assert.False(AutostartService.IsDisabledFlag(null));
        Assert.False(AutostartService.IsDisabledFlag("3"));
        Assert.False(AutostartService.IsDisabledFlag(3));
    }
}
