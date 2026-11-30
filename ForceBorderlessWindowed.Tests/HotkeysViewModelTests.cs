using System.Windows.Input;

using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Resources;
using ForceBorderlessWindowed.Services;
using ForceBorderlessWindowed.ViewModels;

namespace ForceBorderlessWindowed.Tests;

/// <summary>The Hotkeys tab: errors that block saving, warnings that don't, and the message about refused hotkeys.</summary>
public class HotkeysViewModelTests
{
    private static readonly Hotkey CtrlAltP = new(ModifierKeys.Control | ModifierKeys.Alt, Key.P);
    private static readonly Hotkey CtrlAltO = new(ModifierKeys.Control | ModifierKeys.Alt, Key.O);

    /// <summary>A hotkey service whose answers the test decides.</summary>
    private sealed class ControllableHotkeys : IHotkeyService
    {
        public HashSet<Hotkey> Taken { get; } = [];

        public HashSet<HotkeyAction> Failed { get; } = [];

        public int Retries { get; private set; }

        public IReadOnlySet<HotkeyAction> FailedHotkeys => Failed;

        public event EventHandler? FailedHotkeysChanged;

        public void RaiseFailedChanged() => FailedHotkeysChanged?.Invoke(this, EventArgs.Empty);

        public IDisposable Suspend() => new System.IO.MemoryStream();

        public bool IsAvailable(Hotkey hotkey) => !Taken.Contains(hotkey);

        public void RetryFailed() => Retries++;
    }

    private static HotkeyEditorViewModel Editor(HotkeysViewModel vm, HotkeyAction action) =>
        vm.Global.Concat(vm.WindowShortcuts).Single(e => e.Action == action);

    [Fact]
    public void Duplicate_OfAnotherRow_IsAnError_OnBothRows_AndBlocksSaving()
    {
        var vm = new HotkeysViewModel(new HotkeySettings { TogglePause = CtrlAltP }, new ControllableHotkeys());

        Editor(vm, HotkeyAction.ReapplyNow).Value = CtrlAltP;

        Assert.NotNull(Editor(vm, HotkeyAction.TogglePause).Error);
        Assert.NotNull(Editor(vm, HotkeyAction.ReapplyNow).Error);
        Assert.NotNull(vm.FindFirstInputError());
        Assert.Equal(HotkeyAction.TogglePause, vm.FindFirstInputError()!.Hotkey);
    }

    [Fact]
    public void Duplicate_IsGone_WhenOneRowIsCleared()
    {
        var vm = new HotkeysViewModel(new HotkeySettings { TogglePause = CtrlAltP }, new ControllableHotkeys());
        Editor(vm, HotkeyAction.ReapplyNow).Value = CtrlAltP;

        Editor(vm, HotkeyAction.ReapplyNow).ClearCommand.Execute(null);

        Assert.Null(Editor(vm, HotkeyAction.TogglePause).Error);
        Assert.Null(vm.FindFirstInputError());
    }

    [Fact]
    public void GlobalHotkey_WithoutModifier_IsAnError()
    {
        var vm = new HotkeysViewModel(new HotkeySettings(), new ControllableHotkeys());

        Editor(vm, HotkeyAction.TogglePause).Value = new Hotkey(ModifierKeys.None, Key.P);

        Assert.Equal(Strings.Hotkeys_Error_NeedsModifier, Editor(vm, HotkeyAction.TogglePause).Error);
    }

    [Fact]
    public void ChangedRow_RaisesChanged_OncePerEdit()
    {
        var vm = new HotkeysViewModel(new HotkeySettings(), new ControllableHotkeys());
        var raised = 0;
        vm.Changed += (_, _) => raised++;

        Editor(vm, HotkeyAction.TogglePause).Value = CtrlAltP;
        vm.PlaySounds = !vm.PlaySounds;
        vm.ShowMessages = !vm.ShowMessages;

        Assert.Equal(3, raised);
    }

    [Fact]
    public void ComboAnotherProgramHas_IsAWarning_NotAnError()
    {
        var service = new ControllableHotkeys();
        service.Taken.Add(CtrlAltP);
        var vm = new HotkeysViewModel(new HotkeySettings(), service);

        Editor(vm, HotkeyAction.TogglePause).Value = CtrlAltP;

        var editor = Editor(vm, HotkeyAction.TogglePause);
        Assert.Null(editor.Error);
        Assert.Equal(Strings.Hotkeys_Warning_InUse, editor.Warning);
        Assert.Null(vm.FindFirstInputError());
    }

    [Fact]
    public void SavedGlobalHotkey_IsNotWarnedAbout_BecauseItIsOursAlready()
    {
        var service = new ControllableHotkeys();
        service.Taken.Add(CtrlAltP);   // taken by us: that's what registered it
        var vm = new HotkeysViewModel(new HotkeySettings { TogglePause = CtrlAltP }, service);

        Assert.Null(Editor(vm, HotkeyAction.TogglePause).Warning);
    }

    [Fact]
    public void CommonShortcut_AsGlobalHotkey_IsAWarning_ButNotForAWindowShortcut()
    {
        var ctrlC = new Hotkey(ModifierKeys.Control, Key.C);   // the same combination on two rows would be an error instead
        var global = new HotkeysViewModel(new HotkeySettings(), new ControllableHotkeys());
        var window = new HotkeysViewModel(new HotkeySettings(), new ControllableHotkeys());

        Editor(global, HotkeyAction.TogglePause).Value = ctrlC;
        Editor(window, HotkeyAction.Save).Value = ctrlC;

        Assert.Equal(Strings.Hotkeys_Warning_CommonShortcut, Editor(global, HotkeyAction.TogglePause).Warning);
        Assert.Null(Editor(window, HotkeyAction.Save).Warning);
    }

    [Fact]
    public void RegistrationProblem_NamesTheRefusedSavedHotkeys_AndIgnoresEditedRows()
    {
        var service = new ControllableHotkeys();
        var vm = new HotkeysViewModel(new HotkeySettings { TogglePause = CtrlAltP, ReapplyNow = CtrlAltO }, service);
        Assert.Null(vm.RegistrationProblem);
        Assert.False(vm.HasRegistrationProblem);

        service.Failed.Add(HotkeyAction.TogglePause);
        service.Failed.Add(HotkeyAction.ReapplyNow);
        service.RaiseFailedChanged();

        Assert.True(vm.HasRegistrationProblem);
        Assert.Contains(HotkeyRules.Format(CtrlAltP), vm.RegistrationProblem);
        Assert.Contains(HotkeyRules.Format(CtrlAltO), vm.RegistrationProblem);

        // The row was changed since: the message is about the saved combination, which is not shown there anymore
        Editor(vm, HotkeyAction.TogglePause).Value = new Hotkey(ModifierKeys.Control | ModifierKeys.Alt, Key.L);
        Assert.DoesNotContain(HotkeyRules.Format(CtrlAltP), vm.RegistrationProblem);
    }

    [Fact]
    public void Recheck_TriesRefusedHotkeysAgain_AndRefreshesWarnings()
    {
        var service = new ControllableHotkeys();
        var vm = new HotkeysViewModel(new HotkeySettings(), service);
        service.Taken.Add(CtrlAltP);
        Editor(vm, HotkeyAction.TogglePause).Value = CtrlAltP;
        Assert.NotNull(Editor(vm, HotkeyAction.TogglePause).Warning);

        service.Taken.Clear();   // the other program is gone
        vm.Recheck();

        Assert.Equal(1, service.Retries);
        Assert.Null(Editor(vm, HotkeyAction.TogglePause).Warning);
    }

    [Fact]
    public void Detach_StopsListeningToTheService()
    {
        var service = new ControllableHotkeys();
        var vm = new HotkeysViewModel(new HotkeySettings { TogglePause = CtrlAltP }, service);
        vm.Detach();
        var notified = false;
        vm.PropertyChanged += (_, _) => notified = true;

        service.Failed.Add(HotkeyAction.TogglePause);
        service.RaiseFailedChanged();

        Assert.False(notified);
    }

    [Fact]
    public void ClearAndReset_FollowTheKindOfShortcut()
    {
        var vm = new HotkeysViewModel(new HotkeySettings { TogglePause = CtrlAltP }, new ControllableHotkeys());
        var global = Editor(vm, HotkeyAction.TogglePause);
        var window = Editor(vm, HotkeyAction.Save);

        Assert.True(global.ClearCommand.CanExecute(null));
        Assert.False(global.ResetCommand.CanExecute(null));
        Assert.False(window.ClearCommand.CanExecute(null));
        Assert.False(window.ResetCommand.CanExecute(null));   // still the default

        window.Value = new Hotkey(ModifierKeys.Control, Key.D);
        Assert.True(window.ResetCommand.CanExecute(null));
        window.ResetCommand.Execute(null);
        Assert.Equal(HotkeySettings.DefaultSave, window.Value);

        global.ClearCommand.Execute(null);
        Assert.Null(global.Value);
    }

    [Fact]
    public void ResetToDefaults_PutsEveryRowAndTheTogglesBack()
    {
        var vm = new HotkeysViewModel(
            new HotkeySettings { TogglePause = CtrlAltP, PlaySounds = false, ShowMessages = false }, new ControllableHotkeys());

        vm.ResetToDefaults();

        var settings = vm.ToSettings();
        Assert.Null(settings.TogglePause);
        Assert.True(settings.PlaySounds);
        Assert.True(settings.ShowMessages);
        Assert.Equal(HotkeySettings.DefaultSave, settings.Save);
    }
}
