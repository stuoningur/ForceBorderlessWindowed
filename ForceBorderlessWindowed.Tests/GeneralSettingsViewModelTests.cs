using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Resources;
using ForceBorderlessWindowed.Services;
using ForceBorderlessWindowed.ViewModels;

namespace ForceBorderlessWindowed.Tests;

/// <summary>The autostart rows of the General tab.</summary>
public class GeneralSettingsViewModelTests
{
    private static GeneralSettingsViewModel General(AutostartMode mode, bool canStartElevated = true, bool isPortable = false) =>
        new(new AppSettings(), mode, canStartElevated, isPortable);

    [Fact]
    public void StartAsAdmin_InNormalMode_CanBeTurnedOn()
    {
        var general = General(AutostartMode.Normal);

        Assert.True(general.CanEditStartAsAdmin);
        Assert.Equal(Strings.Settings_StartAsAdmin_Hint, general.StartAsAdminDescription);
    }

    [Fact]
    public void StartAsAdmin_InPortableMode_CannotBeTurnedOn_AndSaysWhy()
    {
        var general = General(AutostartMode.Normal, isPortable: true);

        Assert.False(general.CanEditStartAsAdmin);
        Assert.Equal(Strings.Settings_StartAsAdmin_Portable, general.StartAsAdminDescription);
    }

    [Fact]
    public void StartAsAdmin_InPortableMode_ThatIsOnAlready_CanBeTurnedOff()
    {
        var general = General(AutostartMode.Elevated, isPortable: true);

        Assert.True(general.CanEditStartAsAdmin);
        Assert.Equal(Strings.Settings_StartAsAdmin_Hint, general.StartAsAdminDescription);

        general.StartAsAdmin = false;

        Assert.False(general.CanEditStartAsAdmin);   // off now: no way back on
        Assert.Equal(Strings.Settings_StartAsAdmin_Portable, general.StartAsAdminDescription);
    }

    [Fact]
    public void StartAsAdmin_WithoutAnAdministratorAccount_SaysThatFirst()
    {
        var general = General(AutostartMode.Normal, canStartElevated: false, isPortable: true);

        Assert.Equal(Strings.Settings_StartAsAdmin_NotAdmin, general.StartAsAdminDescription);
    }
}
