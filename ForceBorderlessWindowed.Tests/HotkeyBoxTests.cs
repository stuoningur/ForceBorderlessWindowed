using System.Windows.Input;
using System.Windows.Threading;

using ForceBorderlessWindowed.Controls;
using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Resources;

namespace ForceBorderlessWindowed.Tests;

/// <summary>What a screen reader is told while a hotkey field records: it has no visible description of its own.</summary>
public class HotkeyBoxTests
{
    private sealed class RecordingBox : HotkeyBox
    {
        public List<string> Announcements { get; } = [];

        internal override void RaiseAnnouncement(string text) => Announcements.Add(text);
    }

    private static void OnWpfThread(Action<RecordingBox> test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                test(new RecordingBox());
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            throw new InvalidOperationException("The test failed on the WPF thread.", failure);
        }
    }

    [Fact]
    public void Recording_IsAnnouncedWhenItStarts_AndTheCombinationWhenItIsSet() => OnWpfThread(box =>
    {
        box.BeginRecording();
        Assert.Equal([Strings.Hotkeys_Box_Recording], box.Announcements);

        box.Record(new Hotkey(ModifierKeys.Control | ModifierKeys.Alt, Key.P));

        Assert.Equal(2, box.Announcements.Count);
        Assert.Equal(box.Text, box.Announcements[1]);   // "Ctrl + Alt + P", as the field shows it
    });
}
