namespace ForceBorderlessWindowed.Tests;

public class PortableModeTests
{
    private const string ExeFolder = @"D:\Tools\FBW";

    [Fact]
    public void NoFlagAndNoArgument_IsNotPortable() =>
        Assert.Null(AppInfo.ResolvePortableFolder([], ExeFolder, _ => false));

    [Fact]
    public void FlagFileNextToTheExe_UsesTheDataFolderNextToIt() =>
        Assert.Equal(@"D:\Tools\FBW\data",
            AppInfo.ResolvePortableFolder([], ExeFolder, path => path == @"D:\Tools\FBW\portable.flag"));

    [Fact]
    public void DataDirArgument_UsesThatFolder_AndWinsOverTheFlag() =>
        Assert.Equal(@"E:\Games\fbw-data",
            AppInfo.ResolvePortableFolder(["--autostart", "--data-dir", @"E:\Games\fbw-data"], ExeFolder, _ => true));

    [Fact]
    public void RestartArguments_KeepADataDirFolder_AndNothingElse() =>
        Assert.Equal(["--data-dir", @"E:\Data"],
            AppInfo.ArgumentsForPortableFolder(["--autostart", "--data-dir", @"E:\Data"]));

    [Theory]
    [InlineData]
    [InlineData("--autostart")]
    [InlineData("--data-dir")]
    public void RestartArguments_WithoutADataDirFolder_AreEmpty(params string[] args) =>
        Assert.Empty(AppInfo.ArgumentsForPortableFolder(args));

    [Theory]
    [InlineData("--data-dir")]
    [InlineData("--DATA-DIR", "")]
    public void DataDirWithoutAFolder_IsIgnored(params string[] args) =>
        Assert.Null(AppInfo.ResolvePortableFolder(args, ExeFolder, _ => false));
}
