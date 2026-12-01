namespace ForceBorderlessWindowed.Tests;

public class CliCommandsTests
{
    [Theory]
    [InlineData("--pause", CliCommand.Pause)]
    [InlineData("--resume", CliCommand.Resume)]
    [InlineData("--toggle-pause", CliCommand.TogglePause)]
    [InlineData("--reapply", CliCommand.Reapply)]
    [InlineData("--open-settings", CliCommand.OpenSettings)]
    [InlineData("--exit", CliCommand.Exit)]
    [InlineData("--PAUSE", CliCommand.Pause)]
    public void Parse_KnownOption_GivesItsCommand(string arg, CliCommand expected) =>
        Assert.Equal(expected, CliCommands.Parse([arg]));

    [Fact]
    public void Parse_NoCommand_IsNull_AlsoForTheAutostartArgument()
    {
        Assert.Null(CliCommands.Parse([]));
        Assert.Null(CliCommands.Parse(["--autostart", "something"]));
    }

    [Fact]
    public void Parse_FindsTheCommandAmongOtherArguments() =>
        Assert.Equal(CliCommand.Reapply, CliCommands.Parse(["--autostart", "--reapply"]));
}
