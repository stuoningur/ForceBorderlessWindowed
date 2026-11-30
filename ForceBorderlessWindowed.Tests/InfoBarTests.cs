using System.Windows.Threading;

using ForceBorderlessWindowed.Controls;

namespace ForceBorderlessWindowed.Tests;

/// <summary>The screen reader announcement of an InfoBar: once per change, not once per property.</summary>
public class InfoBarTests
{
    private sealed class CountingInfoBar : InfoBar
    {
        public int Announcements { get; private set; }

        internal override void RaiseAnnouncement() => Announcements++;
    }

    /// <summary>Runs on a thread of its own with a dispatcher (WPF controls need one), and lets queued work finish.</summary>
    private static void OnWpfThread(Action<CountingInfoBar, Action> test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var bar = new CountingInfoBar();
                static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                test(bar, Pump);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                // The dispatcher of this thread would otherwise stay registered after the thread has ended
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
    public void Opening_WithTitleAndMessageSetTogether_AnnouncesOnce()
    {
        OnWpfThread((bar, pump) =>
        {
            bar.IsOpen = true;
            bar.Title = "Detection is paused";
            bar.Message = "Game windows keep their frame";
            pump();

            Assert.Equal(1, bar.Announcements);
        });
    }

    [Fact]
    public void ChangingTheTextWhileOpen_AnnouncesAgain()
    {
        OnWpfThread((bar, pump) =>
        {
            bar.IsOpen = true;
            bar.Message = "First";
            pump();

            bar.Title = "Second";
            bar.Message = "Second";
            pump();

            Assert.Equal(2, bar.Announcements);
        });
    }

    [Fact]
    public void ClosingBeforeTheAnnouncementIsDue_AnnouncesNothing()
    {
        OnWpfThread((bar, pump) =>
        {
            bar.IsOpen = true;
            bar.Message = "Gone again";
            bar.IsOpen = false;
            pump();

            Assert.Equal(0, bar.Announcements);
        });
    }
}
