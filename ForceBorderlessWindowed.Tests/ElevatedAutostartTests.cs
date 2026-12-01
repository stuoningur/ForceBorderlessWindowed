using System.IO;
using System.Xml.Linq;

using ForceBorderlessWindowed.Services;

namespace ForceBorderlessWindowed.Tests;

/// <summary>The checks of the elevated helper that don't need administrator rights or Task Scheduler.</summary>
public class ElevatedAutostartTests
{
    [Theory]
    [InlineData(@"ForceBorderlessWindowed.dll")]
    [InlineData(@"de\ForceBorderlessWindowed.resources.dll")]
    [InlineData("runtimes/win-x64/native/lib.dll")]
    public void CheckRelativePath_PathInsideTheFolder_IsAccepted(string path) =>
        ElevatedAutostart.CheckRelativePath(path);

    [Theory]
    [InlineData("")]
    [InlineData(@"C:\Windows\System32\kernel32.dll")]
    [InlineData(@"\Windows\x.dll")]
    [InlineData(@"..\outside.dll")]
    [InlineData(@"sub\..\..\outside.dll")]
    [InlineData("sub/../x.dll")]
    [InlineData("file.dll:stream")]
    [InlineData("trailingdot.")]
    [InlineData(@"folder.\x.dll")]
    [InlineData(@"folder \x.dll")]
    [InlineData(@"sub\\x.dll")]
    [InlineData(@".\x.dll")]
    public void CheckRelativePath_PathLeavingTheFolderOrSneaky_IsRefused(string path) =>
        Assert.Throws<IOException>(() => ElevatedAutostart.CheckRelativePath(path));

    [Theory]
    [InlineData("\"\\ForceBorderlessWindowed-S-1-5-21\",\"N/A\",\"Ready\"\r\n", true)]
    [InlineData("\"\\Other\",\"N/A\",\"Ready\"\r\n\"\\ForceBorderlessWindowed\",\"N/A\",\"Ready\"\r\n", true)]
    [InlineData("\"\\NotForceBorderlessWindowed\",\"N/A\",\"\\ForceBorderlessWindowed\"\r\n", false)]
    [InlineData("", false)]
    public void ListContainsTaskStartingWith_ComparesOnlyTheStartOfTheNameColumn(string list, bool expected) =>
        Assert.Equal(expected, ElevatedAutostart.ListContainsTaskStartingWith(list, "ForceBorderlessWindowed"));

    [Fact]
    public void BuildTaskXml_IsWellFormed_AndNamesTheUserAndTheExe()
    {
        var xml = ElevatedAutostart.BuildTaskXml("S-1-5-21-1-2-3-1001", @"C:\Program Files\ForceBorderlessWindowed\ForceBorderlessWindowed.exe");

        var document = XDocument.Parse(xml);
        var elements = document.Descendants().ToList();
        Assert.Equal("S-1-5-21-1-2-3-1001", elements.First(e => e.Name.LocalName == "UserId").Value);
        Assert.Equal("\"C:\\Program Files\\ForceBorderlessWindowed\\ForceBorderlessWindowed.exe\"",
            elements.First(e => e.Name.LocalName == "Command").Value);
        Assert.Contains(elements, e => e.Name.LocalName == "RunLevel" && e.Value == "HighestAvailable");
    }

    [Fact]
    public void BuildTaskXml_PathWithXmlCharacters_IsEscaped_NotInjected()
    {
        var xml = ElevatedAutostart.BuildTaskXml("S-1-5-21-1-2-3-1001", @"C:\A&B <x>\app.exe");

        var command = XDocument.Parse(xml).Descendants().First(e => e.Name.LocalName == "Command");
        Assert.Equal("\"C:\\A&B <x>\\app.exe\"", command.Value);
    }
}
